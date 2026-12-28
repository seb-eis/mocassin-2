// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Packages.Build;
using Mocassin.Results.Packages;

namespace Mocassin.App.ViewModels.Editors.Build.Execution;

/// <summary>The terminal UI/session outcome of one build attempt.</summary>
internal enum BuildCoordinatorOutcome
{
    /// <summary>The package built and verified (or verification was skipped for a preview).</summary>
    Succeeded,

    /// <summary>The build failed before publication.</summary>
    Failed,

    /// <summary>The build was cancelled before or after publication.</summary>
    Cancelled,

    /// <summary>The package was published but verification failed or errored.</summary>
    VerificationFailed,
}

/// <summary>The verification result retained for history.</summary>
internal enum BuildCoordinatorVerification
{
    /// <summary>Verification passed.</summary>
    Passed,

    /// <summary>Verification ran and reported an invalid package.</summary>
    Failed,

    /// <summary>Verification never completed.</summary>
    Skipped,
}

/// <summary>
/// The authoritative coordinator result of one run, including the caller-composed verification projection.
/// </summary>
/// <param name="Build">The pipeline result.</param>
/// <param name="Verification">The verification report, if verification completed.</param>
/// <param name="VerificationError">The plain verification error, if verification threw.</param>
/// <param name="Outcome">The terminal UI outcome.</param>
/// <param name="VerificationOutcome">The history verification status.</param>
/// <param name="VerificationStarted">Whether verification started.</param>
/// <param name="VerificationCancelled">Whether a started verification was cancelled.</param>
internal sealed record BuildCoordinatorResult(
    BuildResult Build,
    PackageVerificationReport? Verification,
    string? VerificationError,
    BuildCoordinatorOutcome Outcome,
    BuildCoordinatorVerification VerificationOutcome,
    bool VerificationStarted,
    bool VerificationCancelled = false);

/// <summary>
/// Runs the shared in-memory build pipeline, composes post-publication verification, projects the ordered logger
/// and six-stage state machine, and owns cancellation for one project workspace.
/// </summary>
internal sealed class ProjectBuildCoordinator : IDisposable
{
    private readonly IBuildWorkspaceSource source;
    private readonly IUiDispatcher dispatcher;
    private readonly TimeProvider clock;
    private readonly object sync = new();
    private CancellationTokenSource? current;
    private bool disposed;

    /// <summary>
    /// Initializes the coordinator.
    /// </summary>
    /// <param name="source">The shared build/deploy source seam.</param>
    /// <param name="dispatcher">The UI dispatcher.</param>
    /// <param name="clock">The injected clock.</param>
    public ProjectBuildCoordinator(
        IBuildWorkspaceSource source,
        IUiDispatcher dispatcher,
        TimeProvider clock)
    {
        this.source = source ?? throw new ArgumentNullException(nameof(source));
        this.dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
        Run = new BuildRunViewModel();
    }

    /// <summary>Gets the observable run state.</summary>
    public BuildRunViewModel Run { get; }

    /// <summary>Gets a value indicating whether a build is active.</summary>
    public bool IsRunning { get; private set; }

    /// <summary>
    /// Starts one build; a second concurrent start is rejected with <see langword="null"/>.
    /// </summary>
    /// <param name="project">The immutable captured project snapshot.</param>
    /// <param name="request">The full build request.</param>
    /// <param name="projectName">The project display name.</param>
    /// <param name="projectPath">The project path.</param>
    /// <param name="templateName">The effective build-template name, or null.</param>
    /// <param name="resolvedTargetPath">The panel-resolved target path, or null.</param>
    /// <param name="capturedModelHash">The captured model hash.</param>
    /// <param name="cancellationToken">An optional additional cancellation token.</param>
    /// <returns>The coordinator result, or <see langword="null"/> when a build was already active.</returns>
    public async Task<BuildCoordinatorResult?> RunAsync(
        Mocassin.Core.Project.Project project,
        BuildRequest request,
        string projectName,
        string projectPath,
        string? templateName,
        string? resolvedTargetPath,
        string capturedModelHash,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(request);
        if (disposed)
        {
            return null;
        }

        CancellationTokenSource? linked = null;
        lock (sync)
        {
            if (IsRunning)
            {
                return null;
            }

            IsRunning = true;
            current = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            linked = current;
        }

        var token = linked.Token;
        var started = clock.GetUtcNow();
        await DispatchAsync(() =>
        {
            Run.Begin(started);
            var options = string.Create(
                CultureInfo.InvariantCulture,
                $"jobs={request.JobSelection}; overwrite={request.Overwrite}; compact={request.Compact}; parallel={request.MaxDegreeOfParallelism}; preview={request.Preview}");
            Run.AddLog(started, "info", $"Build started for project '{projectName}' ({projectPath}) with {templateName ?? "project defaults"}; options {options}; model hash {capturedModelHash}.");
        }, CancellationToken.None).ConfigureAwait(false);

        BuildResult? result = null;
        var finishedObserved = false;
        try
        {
            await foreach (var buildEvent in source.BuildAsync(project, request, token).ConfigureAwait(false))
            {
                await DispatchAsync(() => ObserveEvent(buildEvent), CancellationToken.None).ConfigureAwait(false);
                if (buildEvent is BuildFinished finished)
                {
                    result = finished.Result;
                    finishedObserved = true;
                }
            }
        }
        catch (OperationCanceledException)
        {
            result ??= Synthetic(BuildStatus.Cancelled, BuildFailureKind.None, project);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException)
        {
            await DispatchAsync(
                () => Run.AddLog(clock.GetUtcNow(), "error", $"Build failed before the event stream started: {exception.Message}"),
                CancellationToken.None).ConfigureAwait(false);
            result ??= Synthetic(BuildStatus.Failed, BuildFailureKind.Internal, project);
        }

        if (result is null)
        {
            await DispatchAsync(
                () => Run.AddLog(clock.GetUtcNow(), "error", "The build event stream ended without a terminal result."),
                CancellationToken.None).ConfigureAwait(false);
            result = Synthetic(BuildStatus.Failed, BuildFailureKind.Internal, project);
        }

        if (!finishedObserved)
        {
            var missingTerminalResult = result;
            await DispatchAsync(
                () => Run.ApplyBuildFinished(missingTerminalResult),
                CancellationToken.None).ConfigureAwait(false);
        }

        var outcome = BuildCoordinatorOutcome.Failed;
        var verificationOutcome = BuildCoordinatorVerification.Skipped;
        PackageVerificationReport? verification = null;
        string? verificationError = null;
        var verificationStarted = false;
        var verificationCancelled = false;
        if (result.Status == BuildStatus.Succeeded && result.Package is not null && !token.IsCancellationRequested)
        {
            verificationStarted = true;
            await DispatchAsync(() =>
            {
                Run.BeginVerification();
                Run.AddLog(clock.GetUtcNow(), "info", $"Verification started for {result.Package.Path}.");
            }, CancellationToken.None).ConfigureAwait(false);
            try
            {
                verification = await source.VerifyAsync(result.Package.Path, token).ConfigureAwait(false);
                if (verification.IsValid)
                {
                    verificationOutcome = BuildCoordinatorVerification.Passed;
                    outcome = BuildCoordinatorOutcome.Succeeded;
                    await DispatchAsync(() =>
                    {
                        Run.CompleteVerification(true);
                        Run.AddLog(clock.GetUtcNow(), "info", "Verification passed.");
                    }, CancellationToken.None).ConfigureAwait(false);
                }
                else
                {
                    verificationOutcome = BuildCoordinatorVerification.Failed;
                    outcome = BuildCoordinatorOutcome.VerificationFailed;
                    await DispatchAsync(() =>
                    {
                        Run.CompleteVerification(false);
                        Run.AddLog(clock.GetUtcNow(), "error", "Verification failed.");
                        foreach (var diagnostic in verification.Diagnostics)
                        {
                            LogDiagnostic(diagnostic);
                        }
                    }, CancellationToken.None).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                verificationCancelled = true;
                verificationOutcome = BuildCoordinatorVerification.Skipped;
                outcome = BuildCoordinatorOutcome.Cancelled;
                await DispatchAsync(() =>
                {
                    Run.CancelVerification();
                    Run.AddLog(clock.GetUtcNow(), "warning", "Verification was cancelled; the published package was kept.");
                }, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException)
            {
                verificationStarted = false;
                verificationError = exception.Message;
                verificationOutcome = BuildCoordinatorVerification.Skipped;
                outcome = BuildCoordinatorOutcome.VerificationFailed;
                await DispatchAsync(() =>
                {
                    Run.FailVerification();
                    Run.AddLog(clock.GetUtcNow(), "error", $"Verification failed with an error: {exception.Message}");
                }, CancellationToken.None).ConfigureAwait(false);
            }
        }
        else if (result.Status == BuildStatus.Succeeded && result.Package is not null)
        {
            outcome = BuildCoordinatorOutcome.Cancelled;
            await DispatchAsync(() =>
            {
                Run.SkipVerification();
                Run.AddLog(clock.GetUtcNow(), "warning", "Cancellation after publication; verification was skipped and the package was kept.");
            }, CancellationToken.None).ConfigureAwait(false);
        }
        else if (result.Status == BuildStatus.Cancelled && result.Package is not null)
        {
            outcome = BuildCoordinatorOutcome.Cancelled;
            await DispatchAsync(() =>
            {
                Run.SkipVerification();
                Run.AddLog(clock.GetUtcNow(), "warning", "Cancellation after publication; verification was skipped and the package was kept.");
            }, CancellationToken.None).ConfigureAwait(false);
        }
        else if (result.Status == BuildStatus.Cancelled)
        {
            outcome = BuildCoordinatorOutcome.Cancelled;
        }
        else if (result.Status == BuildStatus.Succeeded)
        {
            outcome = BuildCoordinatorOutcome.Succeeded;
        }

        await DispatchAsync(() =>
        {
            var finalText = outcome switch
            {
                BuildCoordinatorOutcome.Succeeded => "Succeeded.",
                BuildCoordinatorOutcome.VerificationFailed => "Verification failed.",
                BuildCoordinatorOutcome.Cancelled => result.Package is not null ? "Cancelled after publication." : "Cancelled.",
                _ => "Failed.",
            };
            Run.AddLog(clock.GetUtcNow(), outcome == BuildCoordinatorOutcome.Succeeded ? "info" : "warning", $"Build finished: {finalText}");
            Run.EndRunning(finalText);
        }, CancellationToken.None).ConfigureAwait(false);

        lock (sync)
        {
            IsRunning = false;
            if (ReferenceEquals(current, linked))
            {
                current = null;
            }
        }

        linked.Dispose();
        return new BuildCoordinatorResult(
            result,
            verification,
            verificationError,
            outcome,
            verificationOutcome,
            verificationStarted,
            verificationCancelled);
    }

    /// <summary>
    /// Cancels the active build, if any.
    /// </summary>
    public void Cancel()
    {
        lock (sync)
        {
            current?.Cancel();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        Cancel();
    }

    private void ObserveEvent(BuildEvent buildEvent)
    {
        Run.ApplyEvent(buildEvent);
        switch (buildEvent)
        {
            case BuildStageStarted started:
                var (_, _, startLabel) = BuildRunViewModel.MapPhase(started.Stage);
                Run.AddLog(clock.GetUtcNow(), "info", $"Phase start: {startLabel}.");
                break;
            case BuildStageCompleted completed:
                var (_, _, endLabel) = BuildRunViewModel.MapPhase(completed.Stage);
                Run.AddLog(
                    clock.GetUtcNow(),
                    "info",
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"Phase end: {endLabel} elapsed {completed.Elapsed.TotalMilliseconds:0.###} ms."));
                break;
            case BuildStarted started:
                Run.AddLog(clock.GetUtcNow(), "info", $"Jobs expanded: {started.ExpandedJobCount}; selected: {started.SelectedJobCount}.");
                break;
            case BuildProgress progress:
                Run.AddLog(
                    clock.GetUtcNow(),
                    "info",
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"Progress: {progress.Completed}/{progress.Total}; current {progress.Current ?? "—"}; elapsed {progress.Elapsed.TotalSeconds:0.###} s."));
                break;
            case BuildDiagnostic diagnostic:
                LogDiagnostic(diagnostic.Diagnostic);
                break;
            case BuildLog log:
                Run.AddLog(clock.GetUtcNow(), log.Level, log.Message);
                break;
            case BuildFinished finished:
                Run.AddLog(
                    clock.GetUtcNow(),
                    finished.Result.Status == BuildStatus.Failed ? "error" : "info",
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"Pipeline finished: {finished.Result.Status} ({finished.Result.Failure}); elapsed {finished.Result.Elapsed.TotalSeconds:0.###} s."));
                break;
        }
    }

    private void LogDiagnostic(Diagnostic diagnostic)
    {
        var level = diagnostic.Severity switch
        {
            DiagnosticSeverity.Error => "error",
            DiagnosticSeverity.Warning => "warning",
            _ => "info",
        };
        var path = diagnostic.Path is null ? string.Empty : $" ({diagnostic.Path})";
        Run.AddLog(clock.GetUtcNow(), level, $"{diagnostic.Code} {diagnostic.Severity}: {diagnostic.Message}{path}");
    }

    private Task DispatchAsync(Action action, CancellationToken cancellationToken) =>
        dispatcher.IsOnUiThread
            ? InvokeInline(action, cancellationToken)
            : dispatcher.InvokeAsync(action, cancellationToken);

    private static Task InvokeInline(Action action, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        action();
        return Task.CompletedTask;
    }

    private static BuildResult Synthetic(
        BuildStatus status,
        BuildFailureKind failure,
        Mocassin.Core.Project.Project project) =>
        new(
            status,
            failure,
            new BuildIdentity(project.Metadata.ProjectId, null, null, null, null),
            ImmutableArray<Diagnostic>.Empty,
            Selection: null,
            JobSelection: null,
            Preview: null,
            Package: null,
            Timings: [],
            Elapsed: TimeSpan.Zero);
}
