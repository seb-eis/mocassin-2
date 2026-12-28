// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Editors.Build.Execution;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Packages.Build;

namespace Mocassin.App.ViewModels.Editors.Build.Preflight;

/// <summary>A captured immutable preflight input, version-guarded against late results.</summary>
/// <param name="Project">The captured project snapshot.</param>
/// <param name="Request">The preview build request with <c>TargetPath = null</c>.</param>
/// <param name="BuildTemplateName">The selected build-template display name, or null.</param>
internal sealed record BuildPreflightContext(
    Mocassin.Core.Project.Project Project,
    BuildRequest Request,
    string? BuildTemplateName);

/// <summary>
/// The shared-pipeline preview card: model signature, effective selection, counts, owner-approved advisory
/// estimate, diagnostics, cancellation, and staleness.
/// </summary>
internal sealed class BuildPreflightViewModel : ObservableObject, IDisposable
{
    /// <summary>
    /// The exact owner-approved GUI-advisory estimate label from 26B.
    /// </summary>
    public const string AdvisoryEstimateLabel =
        "Advisory estimate of variable job/lattice package data (uncompressed, no lattice reuse; excludes shared model payload); measured exactly after a build.";

    private readonly BuildWorkspaceEditorViewModel editor;
    private readonly IBuildWorkspaceSource source;
    private readonly IUiDispatcher dispatcher;
    private readonly TimeProvider clock;
    private readonly TimeSpan debounce;
    private ITimer? timer;
    private CancellationTokenSource? runCts;
    private long version;
    private bool disposed;
    private bool isRunning;
    private bool isStale;
    private string statusText = "Preflight has not run.";
    private string message = string.Empty;
    private BuildResult? result;
    private ImmutableArray<Diagnostic> diagnostics = [];
    private string modelSignatureText = "—";
    private string selectionSummary = "—";
    private string jobCountsText = "—";
    private string jobSelectionText = "Not resolved";
    private long? estimatedPackageBytes;
    private ImmutableArray<string> collectionSummaries = [];
    private Task currentRun = Task.CompletedTask;
    private string targetPathText = "—";
    private string targetErrorText = string.Empty;

    /// <summary>Raised after a completed preflight applies its latest diagnostic set.</summary>
    public event EventHandler<ImmutableArray<Diagnostic>>? Completed;

    /// <summary>
    /// Initializes the preflight card.
    /// </summary>
    public BuildPreflightViewModel(
        BuildWorkspaceEditorViewModel editor,
        IBuildWorkspaceSource source,
        IUiDispatcher dispatcher,
        TimeProvider clock,
        TimeSpan? debounce = null)
    {
        this.editor = editor ?? throw new ArgumentNullException(nameof(editor));
        this.source = source ?? throw new ArgumentNullException(nameof(source));
        this.dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
        this.debounce = debounce ?? TimeSpan.FromMilliseconds(250);
        RefreshCommand = new AsyncRelayCommand(() => RefreshAsync(), () => !IsRunning);
        CancelCommand = new RelayCommand(Cancel, () => IsRunning);
        ActivateDiagnosticCommand = new RelayCommand<BuildDiagnosticRow>(
            row =>
            {
                if (row is { IsNavigable: true })
                {
                    editor.NavigateToDiagnostic(row.Diagnostic.Path);
                }
            },
            row => row is { IsNavigable: true });
    }

    public bool IsRunning
    {
        get => isRunning;
        private set
        {
            if (SetProperty(ref isRunning, value))
            {
                RefreshCommand.NotifyCanExecuteChanged();
                CancelCommand.NotifyCanExecuteChanged();
                OnPropertyChanged(nameof(CanCancel));
            }
        }
    }

    public bool CanCancel => IsRunning;

    public bool IsStale
    {
        get => isStale;
        private set => SetProperty(ref isStale, value);
    }

    public bool HasResult => result is not null;
    public bool HasPreview => result?.Preview is not null;

    public BuildResult? Result
    {
        get => result;
        private set
        {
            if (SetProperty(ref result, value))
            {
                OnPropertyChanged(nameof(HasResult));
                OnPropertyChanged(nameof(HasPreview));
            }
        }
    }

    public ImmutableArray<Diagnostic> Diagnostics
    {
        get => diagnostics;
        private set
        {
            diagnostics = value.IsDefault ? [] : value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DiagnosticRows));
            OnPropertyChanged(nameof(HasDiagnostics));
        }
    }

    public IReadOnlyList<BuildDiagnosticRow> DiagnosticRows =>
        [.. Diagnostics.Select(static diagnostic => new BuildDiagnosticRow(diagnostic, false))];

    public bool HasDiagnostics => !Diagnostics.IsDefaultOrEmpty;

    public string StatusText
    {
        get => statusText;
        private set => SetProperty(ref statusText, value);
    }

    public string Message
    {
        get => message;
        private set
        {
            if (SetProperty(ref message, value))
            {
                OnPropertyChanged(nameof(HasMessage));
            }
        }
    }

    public bool HasMessage => !string.IsNullOrWhiteSpace(Message);

    public string ModelSignatureText
    {
        get => modelSignatureText;
        private set => SetProperty(ref modelSignatureText, value);
    }

    public string SelectionSummary
    {
        get => selectionSummary;
        private set => SetProperty(ref selectionSummary, value);
    }

    public string JobCountsText
    {
        get => jobCountsText;
        private set => SetProperty(ref jobCountsText, value);
    }

    public string JobSelectionText
    {
        get => jobSelectionText;
        private set => SetProperty(ref jobSelectionText, value);
    }

    public long? EstimatedPackageBytes
    {
        get => estimatedPackageBytes;
        private set
        {
            if (SetProperty(ref estimatedPackageBytes, value))
            {
                OnPropertyChanged(nameof(EstimateBytesText));
                OnPropertyChanged(nameof(EstimateText));
            }
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Bound view property.")]
    public string EstimateLabel => AdvisoryEstimateLabel;

    public string EstimateBytesText => EstimatedPackageBytes is { } bytes
        ? string.Create(CultureInfo.InvariantCulture, $"{bytes} bytes")
        : "—";

    public string EstimateText => EstimatedPackageBytes is { } bytes
        ? string.Create(CultureInfo.InvariantCulture, $"{bytes} bytes — {AdvisoryEstimateLabel}")
        : AdvisoryEstimateLabel;

    public ImmutableArray<string> CollectionSummaries
    {
        get => collectionSummaries;
        private set
        {
            collectionSummaries = value.IsDefault ? [] : value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasCollectionSummaries));
        }
    }

    public bool HasCollectionSummaries => !CollectionSummaries.IsDefaultOrEmpty;

    public string TargetPathText
    {
        get => targetPathText;
        private set => SetProperty(ref targetPathText, value);
    }

    public string TargetErrorText
    {
        get => targetErrorText;
        private set
        {
            if (SetProperty(ref targetErrorText, value))
            {
                OnPropertyChanged(nameof(HasTargetError));
                OnPropertyChanged(nameof(TargetMessage));
            }
        }
    }

    public bool HasTargetError => !string.IsNullOrWhiteSpace(TargetErrorText);

    public string TargetMessage => HasTargetError ? TargetErrorText : $"Target for build: {TargetPathText}";

    public IAsyncRelayCommand RefreshCommand { get; }
    public IRelayCommand CancelCommand { get; }
    public IRelayCommand<BuildDiagnosticRow> ActivateDiagnosticCommand { get; }

    /// <summary>Gets the current run task for tests.</summary>
    internal Task CurrentRun => currentRun;

    /// <summary>
    /// Schedules a debounced preflight for the current workspace snapshot.
    /// </summary>
    internal void ScheduleAutoRun()
    {
        if (disposed)
        {
            return;
        }

        InvalidateInFlight();
        var scheduledVersion = Interlocked.Increment(ref version);
        timer?.Dispose();
        if (debounce <= TimeSpan.Zero)
        {
            Start(scheduledVersion, editor.CapturePreflightContext());
            return;
        }

        var context = editor.CapturePreflightContext();
        timer = clock.CreateTimer(
            _ => Start(scheduledVersion, context),
            null,
            debounce,
            Timeout.InfiniteTimeSpan);
    }

    /// <summary>
    /// Runs a preflight immediately, cancelling the pending timer and any prior run.
    /// </summary>
    internal async Task RefreshAsync()
    {
        if (disposed)
        {
            return;
        }

        timer?.Dispose();
        timer = null;
        InvalidateInFlight();
        var currentVersion = Interlocked.Increment(ref version);
        var context = editor.CapturePreflightContext();
        Start(currentVersion, context);
        await currentRun.ConfigureAwait(true);
    }

    /// <summary>
    /// Cancels a pending or running preflight; a late result is discarded.
    /// </summary>
    internal void Cancel()
    {
        timer?.Dispose();
        timer = null;
        InvalidateInFlight();
        Interlocked.Increment(ref version);
        IsRunning = false;
        StatusText = "Preflight cancelled.";
    }

    /// <summary>
    /// Clears timers/runs and sets a blocking message (recovery mode).
    /// </summary>
    /// <param name="blockedMessage">The blocking message.</param>
    internal void SetBlocked(string blockedMessage)
    {
        timer?.Dispose();
        timer = null;
        InvalidateInFlight();
        Interlocked.Increment(ref version);
        Result = null;
        Diagnostics = [];
        ModelSignatureText = "—";
        SelectionSummary = "—";
        JobCountsText = "—";
        JobSelectionText = "Not resolved";
        EstimatedPackageBytes = null;
        CollectionSummaries = [];
        Message = blockedMessage;
        StatusText = blockedMessage;
        IsStale = false;
    }

    /// <summary>
    /// Marks the preflight stale after a project edit without auto-recompiling.
    /// </summary>
    internal void MarkStale()
    {
        timer?.Dispose();
        timer = null;
        InvalidateInFlight();
        Interlocked.Increment(ref version);
        IsStale = true;
        IsRunning = false;
        Result = null;
        Diagnostics = [];
        ModelSignatureText = "—";
        SelectionSummary = "—";
        JobCountsText = "—";
        JobSelectionText = "Not resolved";
        EstimatedPackageBytes = null;
        CollectionSummaries = [];
        Message = string.Empty;
        StatusText = "The project changed — refresh preflight.";
    }

    /// <summary>
    /// Marks the preflight current after a save without recompiling.
    /// </summary>
    internal void MarkSaved()
    {
        if (!IsRunning)
        {
            OnPropertyChanged(nameof(StatusText));
        }
    }

    /// <summary>
    /// Clears all state and cancels timer/run (used on project replacement/close).
    /// </summary>
    internal void Reset()
    {
        timer?.Dispose();
        timer = null;
        InvalidateInFlight();
        Interlocked.Increment(ref version);
        IsRunning = false;
        IsStale = false;
        Result = null;
        Diagnostics = [];
        Message = string.Empty;
        ModelSignatureText = "—";
        SelectionSummary = "—";
        JobCountsText = "—";
        JobSelectionText = "Not resolved";
        EstimatedPackageBytes = null;
        CollectionSummaries = [];
        StatusText = "Preflight has not run.";
    }

    internal void NotifyTargetChanged()
    {
        TargetPathText = editor.EffectiveTargetPathText;
        TargetErrorText = editor.EffectiveTargetErrorText;
    }

    private void Start(long runVersion, BuildPreflightContext context)
    {
        runCts?.Cancel();
        runCts?.Dispose();
        runCts = new CancellationTokenSource();
        var token = runCts.Token;
        currentRun = Task.Run(() => RunAsync(runVersion, context, token), token);
    }

    private async Task RunAsync(long runVersion, BuildPreflightContext context, CancellationToken token)
    {
        await DispatchAsync(() =>
        {
            if (runVersion != Volatile.Read(ref version))
            {
                return;
            }

            IsRunning = true;
            IsStale = false;
            StatusText = "Running preflight…";
            Message = string.Empty;
        }).ConfigureAwait(false);

        BuildResult? completed = null;
        string? transportError = null;
        try
        {
            await foreach (var buildEvent in source.BuildAsync(context.Project, context.Request, token).ConfigureAwait(false))
            {
                if (token.IsCancellationRequested)
                {
                    return;
                }

                if (buildEvent is BuildFinished finished)
                {
                    completed = finished.Result;
                }
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException)
        {
            transportError = exception.Message;
        }

        if (token.IsCancellationRequested || runVersion != Volatile.Read(ref version))
        {
            return;
        }

        var resultToApply = completed;
        var failureMessage = transportError;
        await DispatchAsync(() =>
        {
            if (token.IsCancellationRequested || runVersion != Volatile.Read(ref version) || disposed)
            {
                return;
            }

            IsRunning = false;
            if (resultToApply is null)
            {
                ClearSummary();
                Diagnostics = [];
                Message = failureMessage ?? "Preflight failed before returning a result.";
                StatusText = "Preflight failed.";
                Completed?.Invoke(this, Diagnostics);
                return;
            }

            ApplyResult(resultToApply, context);
        }).ConfigureAwait(false);
    }

    private void ApplyResult(BuildResult applied, BuildPreflightContext context)
    {
        Diagnostics = applied.Diagnostics;
        if (applied.Status == BuildStatus.Succeeded && applied.Preview is not null && applied.Selection is not null)
        {
            Result = applied;
            var preview = applied.Preview;
            ModelSignatureText = applied.Identity.ModelSignature ?? "—";
            SelectionSummary = BuildSummaryFormatter.FormatSelection(applied.Selection);
            if (applied.JobSelection is { } jobs)
            {
                JobSelectionText = jobs.Expression;
                JobCountsText = string.Create(
                    CultureInfo.InvariantCulture,
                    $"Expanded {jobs.ExpandedCount}; selected {jobs.SelectedCount}; expression {jobs.Expression}");
            }
            else
            {
                JobSelectionText = "—";
                JobCountsText = string.Create(CultureInfo.InvariantCulture, $"Selected {preview.TotalJobs}");
            }

            EstimatedPackageBytes = source.EstimatePackageBytes(preview);
            CollectionSummaries =
            [
                .. preview.Collections.Select(static collection => string.Create(
                    CultureInfo.InvariantCulture,
                    $"{collection.Name} ({collection.Kind}): {collection.JobCount} job(s), {collection.ConfigCount} config(s)")),
            ];
            Message = applied.Diagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                ? "Preflight failed validation."
                : string.Empty;
            StatusText = applied.Diagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Warning)
                ? "Preflight ready with warnings."
                : "Preflight ready.";
            Completed?.Invoke(this, Diagnostics);
            return;
        }

        ClearSummary();
        Diagnostics = applied.Diagnostics;
        Message = BuildFailureMessage(applied);
        StatusText = "Preflight failed.";
        Completed?.Invoke(this, Diagnostics);
    }

    private static string BuildFailureMessage(BuildResult result)
    {
        if (result.Status == BuildStatus.Cancelled)
        {
            return "Preflight was cancelled.";
        }

        if (result.Failure == BuildFailureKind.TemplateSelection && result.Diagnostics.IsDefaultOrEmpty)
        {
            return "The build selection could not be resolved. Select a build template, or ensure the project resolves one job template and one parameterization.";
        }

        if (result.Failure == BuildFailureKind.JobSelection)
        {
            return result.JobSelection?.Error is { Length: > 0 } error
                ? error
                : "The job selection is invalid.";
        }

        var first = result.Diagnostics.FirstOrDefault(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            ?? result.Diagnostics.FirstOrDefault();
        return first is not null
            ? $"{first.Code}: {first.Message}"
            : $"Preflight failed ({result.Failure}).";
    }

    private void ClearSummary()
    {
        Result = null;
        ModelSignatureText = "—";
        SelectionSummary = "—";
        JobCountsText = "—";
        JobSelectionText = "Not resolved";
        EstimatedPackageBytes = null;
        CollectionSummaries = [];
    }

    private void InvalidateInFlight()
    {
        runCts?.Cancel();
        runCts?.Dispose();
        runCts = null;
        IsRunning = false;
    }

    private Task DispatchAsync(Action action) =>
        dispatcher.IsOnUiThread ? Inline(action) : dispatcher.InvokeAsync(action);

    private static Task Inline(Action action)
    {
        action();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        timer?.Dispose();
        timer = null;
        InvalidateInFlight();
        Interlocked.Increment(ref version);
    }
}
