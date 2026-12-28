// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Packages.Build;
using Mocassin.Results.Packages;
using Mocassin.App.ViewModels.Projects;

namespace Mocassin.App.ViewModels.Editors.Build.Execution;

/// <summary>One diagnostic row shown on the result card.</summary>
/// <param name="Diagnostic">The immutable diagnostic.</param>
/// <param name="IsVerification">Whether the diagnostic came from verification.</param>
internal sealed record BuildDiagnosticRow(Diagnostic Diagnostic, bool IsVerification)
{
    public string Code => Diagnostic.Code;
    public string Severity => Diagnostic.Severity.ToString();
    public string Message => Diagnostic.Message;
    public string PathText => Diagnostic.Path?.ToString() ?? string.Empty;
    public bool IsNavigable => Diagnostic.Path is not null;
    public string Text => Diagnostic.Path is null
        ? $"{Diagnostic.Code} {Diagnostic.Severity}: {Diagnostic.Message}"
        : $"{Diagnostic.Code} {Diagnostic.Severity}: {Diagnostic.Message} ({Diagnostic.Path})";
}

/// <summary>One ordered verification-check row.</summary>
/// <param name="Code">The check code.</param>
/// <param name="Passed">Whether the check passed.</param>
/// <param name="Message">The check message.</param>
internal sealed record BuildVerificationCheckRow(string Code, bool Passed, string Message)
{
    public string StatusText => Passed ? "Passed" : "Failed";
}

/// <summary>
/// The result card of a published or failed build plus inspect/verify/copy/open-folder actions and plain errors.
/// </summary>
internal sealed class BuildResultViewModel : ObservableObject, IDisposable
{
    private readonly IBuildWorkspaceSource source;
    private readonly IShellLauncher launcher;
    private readonly IClipboardService clipboard;
    private readonly IProjectFileProbe probe;
    private readonly IUiDispatcher dispatcher;
    private readonly Action<Diagnostic>? activateDiagnostic;
    private BuildResult? buildResult;
    private PackageVerificationReport? verification;
    private PackageInspection? inspection;
    private string? verificationError;
    private string? inspectError;
    private string? actionError;
    private string? actionMessage;
    private string verificationStateText = "—";
    private string outcomeText = string.Empty;
    private string? externalPackagePath;
    private string? externalSummary;
    private bool isInspecting;
    private bool isVerifying;
    private bool disposed;
    private CancellationTokenSource? actionCts;
    private ImmutableArray<Diagnostic> diagnostics = [];
    private ImmutableArray<BuildVerificationCheckRow> checks = [];

    /// <summary>
    /// Initializes the result view model.
    /// </summary>
    public BuildResultViewModel(
        IBuildWorkspaceSource source,
        IShellLauncher launcher,
        IClipboardService clipboard,
        IProjectFileProbe probe,
        IUiDispatcher dispatcher,
        Action<Diagnostic>? activateDiagnostic = null)
    {
        this.source = source ?? throw new ArgumentNullException(nameof(source));
        this.launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        this.clipboard = clipboard ?? throw new ArgumentNullException(nameof(clipboard));
        this.probe = probe ?? throw new ArgumentNullException(nameof(probe));
        this.dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        this.activateDiagnostic = activateDiagnostic;
        OpenFolderCommand = new AsyncRelayCommand(OpenFolderAsync, () => CanOpenFolder && !IsBusy);
        InspectCommand = new AsyncRelayCommand(InspectAsync, () => CanInspect && !IsBusy);
        VerifyCommand = new AsyncRelayCommand(VerifyAsync, () => CanVerify && !IsBusy);
        CopySummaryCommand = new AsyncRelayCommand(CopySummaryAsync, () => CanCopySummary && !IsBusy);
        CancelActionCommand = new RelayCommand(CancelAction, () => IsBusy);
        ActivateDiagnosticCommand = new RelayCommand<BuildDiagnosticRow>(
            row =>
            {
                if (row is { IsNavigable: true })
                {
                    activateDiagnostic?.Invoke(row.Diagnostic);
                }
            },
            row => row is { IsNavigable: true });
    }

    public BuildResult? BuildResult
    {
        get => buildResult;
        private set
        {
            if (SetProperty(ref buildResult, value))
            {
                NotifyDerived();
            }
        }
    }

    public PackageVerificationReport? Verification
    {
        get => verification;
        private set
        {
            if (SetProperty(ref verification, value))
            {
                checks = value is null
                    ? []
                    : [.. value.Checks.Select(static check => new BuildVerificationCheckRow(check.Code, check.Passed, check.Message))];
                OnPropertyChanged(nameof(Checks));
                NotifyDerived();
            }
        }
    }

    public PackageInspection? Inspection
    {
        get => inspection;
        private set
        {
            if (SetProperty(ref inspection, value))
            {
                NotifyDerived();
            }
        }
    }

    public string? VerificationError
    {
        get => verificationError;
        private set
        {
            if (SetProperty(ref verificationError, value))
            {
                OnPropertyChanged(nameof(HasVerificationError));
                NotifyDerived();
            }
        }
    }

    public bool HasVerificationError => !string.IsNullOrWhiteSpace(VerificationError);

    public string? InspectError
    {
        get => inspectError;
        private set
        {
            if (SetProperty(ref inspectError, value))
            {
                OnPropertyChanged(nameof(HasInspectError));
            }
        }
    }

    public bool HasInspectError => !string.IsNullOrWhiteSpace(InspectError);

    public string? ActionError
    {
        get => actionError;
        private set
        {
            if (SetProperty(ref actionError, value))
            {
                OnPropertyChanged(nameof(HasActionError));
            }
        }
    }

    public bool HasActionError => !string.IsNullOrWhiteSpace(ActionError);

    public string? ActionMessage
    {
        get => actionMessage;
        private set
        {
            if (SetProperty(ref actionMessage, value))
            {
                OnPropertyChanged(nameof(HasActionMessage));
            }
        }
    }

    public bool HasActionMessage => !string.IsNullOrWhiteSpace(ActionMessage);

    public string VerificationStateText
    {
        get => verificationStateText;
        private set => SetProperty(ref verificationStateText, value);
    }

    public string OutcomeText
    {
        get => outcomeText;
        private set
        {
            if (SetProperty(ref outcomeText, value))
            {
                OnPropertyChanged(nameof(StatusText));
            }
        }
    }

    public string StatusText => string.IsNullOrWhiteSpace(OutcomeText) ? "No build yet." : OutcomeText;

    public string? PackagePath => externalPackagePath ?? BuildResult?.Package?.Path;

    public bool HasResult => BuildResult is not null || externalPackagePath is not null;

    public bool HasPackage => !string.IsNullOrWhiteSpace(PackagePath);

    public string PackagePathText => PackagePath ?? "—";

    public string SizeText => BuildResult?.Package is { } package
        ? string.Create(CultureInfo.InvariantCulture, $"{package.SizeBytes} bytes")
        : externalPackagePath is not null
            ? "—"
            : "—";

    public string JobCountText => BuildResult?.Package?.JobCount.ToString(CultureInfo.InvariantCulture)
        ?? BuildResult?.JobSelection?.SelectedCount.ToString(CultureInfo.InvariantCulture)
        ?? BuildResult?.Preview?.TotalJobs.ToString(CultureInfo.InvariantCulture)
        ?? "—";

    public string DurationText => BuildResult is { } result
        ? string.Create(CultureInfo.InvariantCulture, $"{result.Elapsed.TotalSeconds:0.###} s")
        : "—";

    public string SelectionSummary => BuildSummaryFormatter.FormatSelection(BuildResult?.Selection);

    public string PackageSummary
    {
        get
        {
            if (BuildResult?.Package is { } package)
            {
                return string.Create(
                    CultureInfo.InvariantCulture,
                    $"Size {package.SizeBytes} bytes; jobs {package.JobCount}; models {package.ModelCount}; lattices {package.LatticeCount}; reuse {package.LatticeReuseFactor.ToString("0.###", CultureInfo.InvariantCulture)}");
            }

            return externalPackagePath is not null ? $"Package {externalPackagePath}" : "—";
        }
    }

    public string VerificationSummary => Verification is { } report
        ? $"{(report.IsValid ? "Passed" : "Failed")}; {report.Checks.Length} check(s)"
        : VerificationError is { Length: > 0 } error
            ? $"Error: {error}"
            : VerificationStateText;

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Bound view property.")]
    public string ResultsLiveInMsrNote =>
        "Collected results live in the `.msr` store, not in this package.";

    public ImmutableArray<BuildDiagnosticRow> DiagnosticRows
    {
        get
        {
            var builder = ImmutableArray.CreateBuilder<BuildDiagnosticRow>();
            if (BuildResult is { Diagnostics.IsDefault: false } result)
            {
                builder.AddRange(result.Diagnostics.Select(static diagnostic => new BuildDiagnosticRow(diagnostic, false)));
            }

            if (Verification is { Diagnostics.IsDefault: false } report)
            {
                builder.AddRange(report.Diagnostics.Select(static diagnostic => new BuildDiagnosticRow(diagnostic, true)));
            }

            return builder.ToImmutable();
        }
    }

    public bool HasDiagnostics => !DiagnosticRows.IsEmpty;

    public ImmutableArray<Diagnostic> Diagnostics
    {
        get => diagnostics;
        private set => SetProperty(ref diagnostics, value);
    }

    public ImmutableArray<BuildVerificationCheckRow> Checks
    {
        get => checks;
        private set => SetProperty(ref checks, value);
    }

    public bool HasChecks => !Checks.IsEmpty;

    public bool IsInspecting
    {
        get => isInspecting;
        private set
        {
            if (SetProperty(ref isInspecting, value))
            {
                NotifyCommandState();
            }
        }
    }

    public bool IsVerifying
    {
        get => isVerifying;
        private set
        {
            if (SetProperty(ref isVerifying, value))
            {
                NotifyCommandState();
            }
        }
    }

    public bool IsBusy => IsInspecting || IsVerifying;
    public bool CanOpenFolder => HasPackage;
    public bool CanInspect => HasPackage;
    public bool CanVerify => HasPackage;
    public bool CanCopySummary => BuildResult is not null || externalSummary is not null;

    public IAsyncRelayCommand OpenFolderCommand { get; }
    public IAsyncRelayCommand InspectCommand { get; }
    public IAsyncRelayCommand VerifyCommand { get; }
    public IAsyncRelayCommand CopySummaryCommand { get; }
    public IRelayCommand CancelActionCommand { get; }
    public IRelayCommand<BuildDiagnosticRow> ActivateDiagnosticCommand { get; }

    /// <summary>
    /// Applies the completed build and verification outcome.
    /// </summary>
    /// <param name="result">The pipeline result.</param>
    /// <param name="coordinator">The coordinator result.</param>
    internal void Apply(BuildResult result, BuildCoordinatorResult coordinator)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(coordinator);
        CancelAction();
        externalPackagePath = null;
        externalSummary = null;
        Inspection = null;
        InspectError = null;
        VerificationError = coordinator.VerificationError;
        ActionError = null;
        ActionMessage = null;
        Verification = coordinator.Verification;
        Inspection = coordinator.Verification?.Inspection;
        BuildResult = result;
        OutcomeText = coordinator.Outcome switch
        {
            BuildCoordinatorOutcome.Succeeded => "Succeeded",
            BuildCoordinatorOutcome.Failed => "Failed",
            BuildCoordinatorOutcome.Cancelled => result.Package is not null ? "Cancelled (published)" : "Cancelled",
            BuildCoordinatorOutcome.VerificationFailed => "Verification failed",
            _ => result.Status.ToString(),
        };
        VerificationStateText = coordinator.Verification switch
        {
            { IsValid: true } => "Passed",
            { IsValid: false } => "Failed",
            _ when coordinator.VerificationError is { Length: > 0 } => "Error",
            _ when coordinator.VerificationCancelled => "Cancelled",
            _ when coordinator.Build.Status == BuildStatus.Failed
                || (coordinator.Build.Status == BuildStatus.Cancelled && coordinator.Build.Package is null) => "Pending",
            _ when coordinator.Outcome == BuildCoordinatorOutcome.Cancelled && coordinator.Build.Package is not null => "Skipped",
            _ => result.Package is not null ? "Skipped" : "Pending",
        };
        RefreshDiagnostics();
        NotifyDerived();
    }

    /// <summary>
    /// Shows a history package as the action source when no current build is displayed or the user selects one.
    /// </summary>
    /// <param name="packagePath">The package path, or null.</param>
    /// <param name="outcomeText">The history outcome text.</param>
    /// <param name="verificationText">The history verification text.</param>
    /// <param name="summaryText">An optional copy-summary fallback.</param>
    internal void ApplyHistoryPackage(
        string? packagePath,
        string outcomeText,
        string verificationText,
        string summaryText)
    {
        CancelAction();
        externalPackagePath = packagePath;
        externalSummary = summaryText;
        BuildResult = null;
        Verification = null;
        Inspection = null;
        InspectError = null;
        VerificationError = null;
        ActionError = null;
        ActionMessage = null;
        OutcomeText = outcomeText;
        VerificationStateText = verificationText;
        RefreshDiagnostics();
        NotifyDerived();
    }

    /// <summary>
    /// Clears all result state.
    /// </summary>
    internal void Clear()
    {
        CancelAction();
        externalPackagePath = null;
        externalSummary = null;
        BuildResult = null;
        Verification = null;
        Inspection = null;
        VerificationError = null;
        InspectError = null;
        ActionError = null;
        ActionMessage = null;
        OutcomeText = string.Empty;
        VerificationStateText = "—";
        Diagnostics = [];
        Checks = [];
        NotifyDerived();
    }

    private async Task OpenFolderAsync()
    {
        ActionError = null;
        ActionMessage = null;
        if (PackagePath is not { Length: > 0 } path)
        {
            return;
        }

        var directory = probe.GetDirectoryName(path);
        if (string.IsNullOrWhiteSpace(directory))
        {
            ActionError = "The package directory is not known.";
            return;
        }

        try
        {
            await launcher.OpenFolderAsync(directory).ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ActionError = $"The folder could not be opened: {exception.Message}";
        }
    }

    private async Task InspectAsync()
    {
        if (PackagePath is not { Length: > 0 } path)
        {
            return;
        }

        InspectError = null;
        ActionError = null;
        ActionMessage = null;
        var token = BeginAction();
        IsInspecting = true;
        try
        {
            var report = await Task.Run(() => source.InspectAsync(path, token), token).ConfigureAwait(true);
            if (token.IsCancellationRequested)
            {
                return;
            }

            Inspection = report;
        }
        catch (OperationCanceledException)
        {
            ActionMessage = "Inspect cancelled.";
        }
        catch (Exception exception) when (exception is InvalidDataException
                                              or IOException
                                              or UnauthorizedAccessException
                                              or ArgumentException
                                              or InvalidOperationException)
        {
            InspectError = exception.Message;
        }
        finally
        {
            IsInspecting = false;
        }
    }

    private async Task VerifyAsync()
    {
        if (PackagePath is not { Length: > 0 } path)
        {
            return;
        }

        VerificationError = null;
        ActionError = null;
        ActionMessage = null;
        var token = BeginAction();
        IsVerifying = true;
        try
        {
            var report = await Task.Run(() => source.VerifyAsync(path, token), token).ConfigureAwait(true);
            if (token.IsCancellationRequested)
            {
                return;
            }

            Verification = report;
            VerificationStateText = report.IsValid ? "Passed" : "Failed";
            RefreshDiagnostics();
            OnPropertyChanged(nameof(VerificationSummary));
        }
        catch (OperationCanceledException)
        {
            ActionMessage = "Verify cancelled.";
        }
        catch (Exception exception) when (exception is InvalidDataException
                                              or IOException
                                              or UnauthorizedAccessException
                                              or ArgumentException
                                              or InvalidOperationException)
        {
            VerificationError = exception.Message;
            VerificationStateText = "Error";
        }
        finally
        {
            IsVerifying = false;
        }
    }

    private async Task CopySummaryAsync()
    {
        ActionError = null;
        ActionMessage = null;
        string text;
        if (BuildResult is { } result)
        {
            var inspection = Inspection ?? Verification?.Inspection;
            text = BuildSummaryFormatter.FormatSummary(result, inspection, VerificationSummary);
        }
        else
        {
            text = externalSummary ?? string.Join(
                "\n",
                $"Package: {PackagePath ?? "(none)"}",
                $"Outcome: {OutcomeText}",
                $"Verification: {VerificationStateText}");
        }

        try
        {
            await clipboard.SetTextAsync(text).ConfigureAwait(true);
            ActionMessage = "Copied build summary.";
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            ActionError = $"The summary could not be copied: {exception.Message}";
        }
    }

    /// <summary>
    /// Cancels any running inspect or verify action.
    /// </summary>
    internal void CancelAction()
    {
        actionCts?.Cancel();
        actionCts?.Dispose();
        actionCts = null;
        IsInspecting = false;
        IsVerifying = false;
    }

    private CancellationToken BeginAction()
    {
        actionCts?.Cancel();
        actionCts?.Dispose();
        actionCts = new CancellationTokenSource();
        return actionCts.Token;
    }

    private void RefreshDiagnostics()
    {
        var builder = ImmutableArray.CreateBuilder<Diagnostic>();
        if (BuildResult is not null)
        {
            builder.AddRange(BuildResult.Diagnostics);
        }

        if (Verification is not null)
        {
            builder.AddRange(Verification.Diagnostics);
        }

        Diagnostics = builder.ToImmutable();
        OnPropertyChanged(nameof(DiagnosticRows));
        OnPropertyChanged(nameof(HasDiagnostics));
    }

    private void NotifyDerived()
    {
        OnPropertyChanged(nameof(PackagePath));
        OnPropertyChanged(nameof(HasResult));
        OnPropertyChanged(nameof(HasPackage));
        OnPropertyChanged(nameof(PackagePathText));
        OnPropertyChanged(nameof(SizeText));
        OnPropertyChanged(nameof(JobCountText));
        OnPropertyChanged(nameof(DurationText));
        OnPropertyChanged(nameof(SelectionSummary));
        OnPropertyChanged(nameof(PackageSummary));
        OnPropertyChanged(nameof(VerificationSummary));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(DiagnosticRows));
        OnPropertyChanged(nameof(HasDiagnostics));
        OnPropertyChanged(nameof(CanOpenFolder));
        OnPropertyChanged(nameof(CanInspect));
        OnPropertyChanged(nameof(CanVerify));
        OnPropertyChanged(nameof(CanCopySummary));
        NotifyCommandState();
    }

    private void NotifyCommandState()
    {
        OpenFolderCommand.NotifyCanExecuteChanged();
        InspectCommand.NotifyCanExecuteChanged();
        VerifyCommand.NotifyCanExecuteChanged();
        CopySummaryCommand.NotifyCanExecuteChanged();
        CancelActionCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(IsBusy));
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        CancelAction();
    }
}
