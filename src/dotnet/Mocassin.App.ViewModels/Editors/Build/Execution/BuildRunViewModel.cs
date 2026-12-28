// SPDX-License-Identifier: MIT

using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Mocassin.Packages.Build;

namespace Mocassin.App.ViewModels.Editors.Build.Execution;

/// <summary>
/// The event-faithful six-stage projection, bounded log, monotonic progress, and display-only ETA of one run.
/// </summary>
/// <remarks>
/// Stage completion is deferred: a <see cref="BuildStageCompleted"/> event records phase detail/elapsed only; a
/// stage completes when the next distinct stage starts or <see cref="BuildFinished"/> succeeds. Verification is
/// composed after a successful full build and never transitions Pending for failed or pre-publication-cancelled
/// runs.
/// </remarks>
internal sealed class BuildRunViewModel : ObservableObject
{
    /// <summary>The maximum retained log entries.</summary>
    public const int MaxLogEntries = 5000;

    private const int ValidateIndex = 0;
    private const int CompileIndex = 1;
    private const int ParameterizeIndex = 2;
    private const int ExpandIndex = 3;
    private const int WriteIndex = 4;
    private const int VerifyIndex = 5;

    private readonly BuildEtaEstimator eta = new();
    private readonly BuildStageViewModel[] stages =
    [
        new("Validate"),
        new("Compile"),
        new("Parameterize"),
        new("Expand"),
        new("Write"),
        new("Verify"),
    ];

    private int currentStageIndex = -1;
    private BuildStage? lastPhase;
    private bool anyStageStarted;
    private bool verificationStarted;
    private bool isRunning;
    private string statusText = "Idle.";
    private int progressCompleted;
    private int progressTotal;
    private string currentJob = string.Empty;
    private string etaText = string.Empty;
    private TimeSpan progressElapsed;
    private int expandedJobCount;
    private int selectedJobCount;
    private DateTimeOffset startedUtc;
    private bool logTrimmed;

    /// <summary>Gets the six ordered UI stages.</summary>
    public IReadOnlyList<BuildStageViewModel> Stages => stages;

    /// <summary>Gets the retained bounded log entries.</summary>
    public ObservableCollection<BuildLogEntryViewModel> LogEntries { get; } = [];

    /// <summary>Gets a value indicating whether older log entries were trimmed.</summary>
    public bool LogTrimmed
    {
        get => logTrimmed;
        private set => SetProperty(ref logTrimmed, value);
    }

    /// <summary>Gets a value indicating whether a build is running.</summary>
    public bool IsRunning
    {
        get => isRunning;
        internal set => SetProperty(ref isRunning, value);
    }

    /// <summary>Gets the current status text.</summary>
    public string StatusText
    {
        get => statusText;
        internal set => SetProperty(ref statusText, value);
    }

    /// <summary>Gets the monotonic completed job count.</summary>
    public int ProgressCompleted
    {
        get => progressCompleted;
        private set
        {
            if (SetProperty(ref progressCompleted, value))
            {
                OnPropertyChanged(nameof(ProgressText));
                OnPropertyChanged(nameof(ProgressFraction));
            }
        }
    }

    /// <summary>Gets the selected total job count.</summary>
    public int ProgressTotal
    {
        get => progressTotal;
        private set
        {
            if (SetProperty(ref progressTotal, value))
            {
                OnPropertyChanged(nameof(ProgressText));
                OnPropertyChanged(nameof(ProgressFraction));
            }
        }
    }

    /// <summary>Gets the progress text.</summary>
    public string ProgressText => ProgressTotal == 0
        ? "0/0"
        : string.Create(CultureInfo.InvariantCulture, $"{ProgressCompleted}/{ProgressTotal}");

    /// <summary>Gets the progress fraction in 0..1.</summary>
    public double ProgressFraction => ProgressTotal <= 0
        ? 0
        : Math.Clamp((double)ProgressCompleted / ProgressTotal, 0, 1);

    /// <summary>Gets the current job label.</summary>
    public string CurrentJob
    {
        get => currentJob;
        private set => SetProperty(ref currentJob, value ?? string.Empty);
    }

    /// <summary>Gets the display-only ETA text.</summary>
    public string EtaText
    {
        get => etaText;
        private set => SetProperty(ref etaText, value ?? string.Empty);
    }

    /// <summary>Gets the progress elapsed time.</summary>
    public TimeSpan ProgressElapsed
    {
        get => progressElapsed;
        private set => SetProperty(ref progressElapsed, value);
    }

    /// <summary>Gets the expanded job count from <see cref="BuildStarted"/>.</summary>
    public int ExpandedJobCount
    {
        get => expandedJobCount;
        private set => SetProperty(ref expandedJobCount, value);
    }

    /// <summary>Gets the selected job count from <see cref="BuildStarted"/>.</summary>
    public int SelectedJobCount
    {
        get => selectedJobCount;
        private set => SetProperty(ref selectedJobCount, value);
    }

    /// <summary>Gets the UTC start time of the run.</summary>
    public DateTimeOffset StartedUtc
    {
        get => startedUtc;
        private set => SetProperty(ref startedUtc, value);
    }

    /// <summary>Gets the last started underlying phase, if any.</summary>
    public BuildStage? LastPhase => lastPhase;

    /// <summary>Gets the currently running UI stage index, or -1.</summary>
    public int CurrentStageIndex => currentStageIndex;

    internal bool VerificationStarted => verificationStarted;

    /// <summary>
    /// Resets all state for a new run.
    /// </summary>
    /// <param name="startedUtc">The UTC start time.</param>
    internal void Begin(DateTimeOffset startedUtc)
    {
        foreach (var stage in stages)
        {
            stage.Reset();
        }

        currentStageIndex = -1;
        lastPhase = null;
        anyStageStarted = false;
        verificationStarted = false;
        IsRunning = true;
        StatusText = "Running.";
        ProgressCompleted = 0;
        ProgressTotal = 0;
        CurrentJob = string.Empty;
        EtaText = string.Empty;
        ProgressElapsed = TimeSpan.Zero;
        ExpandedJobCount = 0;
        SelectedJobCount = 0;
        StartedUtc = startedUtc;
        eta.Reset();
        LogEntries.Clear();
        LogTrimmed = false;
    }

    /// <summary>
    /// Clears all run state back to idle.
    /// </summary>
    internal void Clear()
    {
        foreach (var stage in stages)
        {
            stage.Reset();
        }

        currentStageIndex = -1;
        lastPhase = null;
        anyStageStarted = false;
        verificationStarted = false;
        IsRunning = false;
        StatusText = "Idle.";
        ProgressCompleted = 0;
        ProgressTotal = 0;
        CurrentJob = string.Empty;
        EtaText = string.Empty;
        ProgressElapsed = TimeSpan.Zero;
        ExpandedJobCount = 0;
        SelectedJobCount = 0;
        StartedUtc = default;
        eta.Reset();
        LogEntries.Clear();
        LogTrimmed = false;
    }

    /// <summary>
    /// Ends the run state.
    /// </summary>
    /// <param name="statusText">The final status text.</param>
    internal void EndRunning(string statusText)
    {
        IsRunning = false;
        StatusText = statusText;
    }

    /// <summary>
    /// Adds one log line, trimming the oldest entries beyond the bound.
    /// </summary>
    /// <param name="timestampUtc">The UTC timestamp.</param>
    /// <param name="level">The level name.</param>
    /// <param name="text">The text.</param>
    internal void AddLog(DateTimeOffset timestampUtc, string level, string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        LogEntries.Add(new BuildLogEntryViewModel(timestampUtc, level, text));
        while (LogEntries.Count > MaxLogEntries)
        {
            LogEntries.RemoveAt(0);
            LogTrimmed = true;
        }
    }

    /// <summary>
    /// Applies one non-terminal stream event.
    /// </summary>
    /// <param name="buildEvent">The event.</param>
    internal void ApplyEvent(BuildEvent buildEvent)
    {
        switch (buildEvent)
        {
            case BuildStageStarted started:
                ApplyStageStarted(started.Stage);
                break;
            case BuildStageCompleted completed:
                ApplyStageCompleted(completed);
                break;
            case BuildStarted started:
                ExpandedJobCount = started.ExpandedJobCount;
                SelectedJobCount = started.SelectedJobCount;
                ProgressTotal = started.SelectedJobCount;
                if (ProgressCompleted > ProgressTotal)
                {
                    ProgressCompleted = ProgressTotal;
                }

                break;
            case BuildProgress progress:
                ApplyProgress(progress);
                break;
            case BuildFinished finished:
                ApplyBuildFinished(finished.Result);
                break;
        }
    }

    private void ApplyStageStarted(BuildStage phase)
    {
        lastPhase = phase;
        anyStageStarted = true;
        var (index, detail, _) = MapPhase(phase);
        if (currentStageIndex >= 0 && currentStageIndex != index)
        {
            stages[currentStageIndex].Complete();
        }

        if (index > currentStageIndex)
        {
            currentStageIndex = index;
            stages[index].Start(detail);
        }
        else if (index == currentStageIndex)
        {
            stages[index].UpdateDetail(detail);
        }
        else if (stages[index].Status is BuildStageStatus.Pending or BuildStageStatus.Running)
        {
            stages[index].Start(detail);
            currentStageIndex = index;
        }
    }

    private void ApplyStageCompleted(BuildStageCompleted completed)
    {
        var (index, detail, _) = MapPhase(completed.Stage);
        stages[index].AddElapsed(completed.Elapsed);
        if (stages[index].Status == BuildStageStatus.Running)
        {
            stages[index].UpdateDetail(detail);
        }
    }

    private void ApplyProgress(BuildProgress progress)
    {
        if (progress.Total > 0)
        {
            ProgressTotal = progress.Total;
        }

        var next = Math.Max(ProgressCompleted, Math.Max(0, progress.Completed));
        if (ProgressTotal > 0)
        {
            next = Math.Min(next, ProgressTotal);
        }

        ProgressCompleted = next;
        CurrentJob = progress.Current ?? string.Empty;
        ProgressElapsed = progress.Elapsed;
        var estimate = eta.Observe(progress.Elapsed, next, ProgressTotal);
        EtaText = estimate is null
            ? string.Empty
            : string.Create(CultureInfo.InvariantCulture, $"ETA {estimate.Value:0.#} s");
    }

    /// <summary>
    /// Applies the single terminal <see cref="BuildFinished"/> result to the bare six-stage list.
    /// </summary>
    /// <param name="result">The authoritative build result.</param>
    internal void ApplyBuildFinished(BuildResult result)
    {
        switch (result.Status)
        {
            case BuildStatus.Succeeded:
                if (currentStageIndex >= 0)
                {
                    stages[currentStageIndex].Complete();
                }

                StatusText = result.Package is null && result.Preview is not null
                    ? "Preview ready."
                    : "Succeeded.";
                break;
            case BuildStatus.Cancelled when result.Package is not null:
                if (stages[WriteIndex].Status == BuildStageStatus.Running
                    || stages[WriteIndex].Status == BuildStageStatus.Pending)
                {
                    stages[WriteIndex].UpdateDetail("Publish");
                    stages[WriteIndex].Start("Publish");
                    stages[WriteIndex].Complete();
                }

                currentStageIndex = -1;
                StatusText = "Cancelled after publication.";
                break;
            case BuildStatus.Cancelled:
                if (currentStageIndex >= 0)
                {
                    stages[currentStageIndex].Cancel();
                }
                else
                {
                    stages[ValidateIndex].Cancel("Pre-run");
                    currentStageIndex = ValidateIndex;
                }

                StatusText = "Cancelled.";
                break;
            case BuildStatus.Failed:
                ApplyFailure(result);
                StatusText = "Failed.";
                break;
        }
    }

    private void ApplyFailure(BuildResult result)
    {
        if (!anyStageStarted)
        {
            stages[ValidateIndex].Start("Pre-run");
            stages[ValidateIndex].Fail("Pre-run");
            currentStageIndex = ValidateIndex;
            return;
        }

        var (index, detail) = MapFailure(result.Failure, lastPhase, currentStageIndex);
        if (stages[index].Status == BuildStageStatus.Running)
        {
            stages[index].Fail(detail);
        }
        else if (stages[index].Status == BuildStageStatus.Pending)
        {
            stages[index].Start(detail);
            stages[index].Fail(detail);
        }
        else
        {
            // Defensive: no Completed -> Failed transition; fail the current running stage if any.
            if (currentStageIndex >= 0 && stages[currentStageIndex].Status == BuildStageStatus.Running)
            {
                stages[currentStageIndex].Fail(detail);
                index = currentStageIndex;
            }
            else
            {
                stages[ValidateIndex].Fail(detail);
                index = ValidateIndex;
            }
        }

        currentStageIndex = index;
    }

    private (int Index, string Detail) MapFailure(
        BuildFailureKind failure,
        BuildStage? phase,
        int runningIndex)
    {
        var runningDetail = runningIndex >= 0 ? stages[runningIndex].Detail : string.Empty;
        var phaseDetail = phase is null ? null : MapPhase(phase.Value).Detail;
        switch (failure)
        {
            case BuildFailureKind.Io:
                return phase switch
                {
                    BuildStage.Load => (ValidateIndex, "Load"),
                    BuildStage.Select => (ValidateIndex, "Select"),
                    BuildStage.GenerateAndWriteJobs => (WriteIndex, "Write"),
                    BuildStage.Publish => (WriteIndex, "Publish"),
                    _ => runningIndex >= 0
                        ? (runningIndex, string.IsNullOrWhiteSpace(runningDetail) ? phaseDetail ?? "Write" : runningDetail)
                        : (ValidateIndex, "Pre-run"),
                };
            case BuildFailureKind.Load:
                return (ValidateIndex, "Load");
            case BuildFailureKind.TemplateSelection:
                return (ValidateIndex, "Select");
            case BuildFailureKind.JobSelection:
                return (ExpandIndex, "Job selection");
            case BuildFailureKind.Compilation:
                return (CompileIndex, "Compile");
            case BuildFailureKind.Validation:
                return phase == BuildStage.ValidateBuild
                    ? (CompileIndex, "Validate build")
                    : (ValidateIndex, "Validate");
            case BuildFailureKind.Parameterization:
                return (ParameterizeIndex, "Parameterize");
            case BuildFailureKind.JobExpansion:
                return (ExpandIndex, "Expand");
            case BuildFailureKind.Preview:
                return (ExpandIndex, "Preview");
            case BuildFailureKind.LatticeGeneration:
                return (WriteIndex, "Write");
            case BuildFailureKind.PackageWrite:
                return phase == BuildStage.Publish
                    ? (WriteIndex, "Publish")
                    : (WriteIndex, "Write");
            default:
                return runningIndex >= 0
                    ? (runningIndex, string.IsNullOrWhiteSpace(runningDetail) ? phaseDetail ?? "Internal" : runningDetail)
                    : (ValidateIndex, "Pre-run");
        }
    }

    internal void BeginVerification()
    {
        verificationStarted = true;
        stages[VerifyIndex].Start("Verify");
        currentStageIndex = VerifyIndex;
        StatusText = "Verifying.";
    }

    internal void CompleteVerification(bool isValid)
    {
        if (isValid)
        {
            stages[VerifyIndex].Complete();
            StatusText = "Succeeded.";
        }
        else
        {
            stages[VerifyIndex].Fail("Verify");
            StatusText = "Verification failed.";
        }

        currentStageIndex = -1;
    }

    internal void FailVerification()
    {
        stages[VerifyIndex].Fail("Verify");
        currentStageIndex = -1;
    }

    internal void CancelVerification()
    {
        if (stages[VerifyIndex].Status == BuildStageStatus.Running)
        {
            stages[VerifyIndex].Cancel("Verify");
        }
        else
        {
            stages[VerifyIndex].Start("Verify");
            stages[VerifyIndex].Cancel("Verify");
        }

        currentStageIndex = -1;
    }

    internal void SkipVerification()
    {
        stages[VerifyIndex].Skip();
        stages[VerifyIndex].UpdateDetail("Verify");
        currentStageIndex = -1;
    }

    internal static (int Index, string Detail, string LogLabel) MapPhase(BuildStage phase) => phase switch
    {
        BuildStage.Load => (ValidateIndex, "Load", "load"),
        BuildStage.Select => (ValidateIndex, "Select", "select"),
        BuildStage.Validate => (ValidateIndex, "Validate", "validate"),
        BuildStage.Compile => (CompileIndex, "Compile", "compile"),
        BuildStage.ValidateBuild => (CompileIndex, "Validate build", "validate-build"),
        BuildStage.Parameterize => (ParameterizeIndex, "Parameterize", "parameterize"),
        BuildStage.ExpandJobs => (ExpandIndex, "Expand", "expand"),
        BuildStage.GenerateAndWriteJobs => (WriteIndex, "Write", "write"),
        BuildStage.Publish => (WriteIndex, "Publish", "publish"),
        _ => (ValidateIndex, phase.ToString(), phase.ToString().ToLowerInvariant()),
    };
}
