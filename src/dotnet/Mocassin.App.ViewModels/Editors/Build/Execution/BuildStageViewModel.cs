// SPDX-License-Identifier: MIT

using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Mocassin.App.ViewModels.Editors.Build.Execution;

/// <summary>
/// Monotonic stage status of the six-stage build projection.
/// </summary>
internal enum BuildStageStatus
{
    /// <summary>The stage has not started.</summary>
    Pending,

    /// <summary>The stage is currently running.</summary>
    Running,

    /// <summary>The stage completed successfully.</summary>
    Completed,

    /// <summary>The stage failed.</summary>
    Failed,

    /// <summary>The stage was cancelled.</summary>
    Cancelled,

    /// <summary>Verification never started after publication (Verify-only terminal state).</summary>
    Skipped,
}

/// <summary>
/// One of the six ordered UI build stages with text status and the actual underlying phase detail.
/// </summary>
internal sealed class BuildStageViewModel : ObservableObject
{
    private BuildStageStatus status = BuildStageStatus.Pending;
    private string detail = string.Empty;
    private TimeSpan elapsed;

    /// <summary>
    /// Initializes a stage.
    /// </summary>
    /// <param name="name">The visible stage name.</param>
    public BuildStageViewModel(string name)
    {
        Name = name;
    }

    /// <summary>Gets the visible stage name.</summary>
    public string Name { get; }

    /// <summary>Gets the stage status.</summary>
    public BuildStageStatus Status
    {
        get => status;
        private set
        {
            if (SetProperty(ref status, value))
            {
                OnPropertyChanged(nameof(StatusText));
                OnPropertyChanged(nameof(IsPending));
                OnPropertyChanged(nameof(IsRunning));
                OnPropertyChanged(nameof(IsCompleted));
                OnPropertyChanged(nameof(IsFailed));
                OnPropertyChanged(nameof(IsCancelled));
                OnPropertyChanged(nameof(IsSkipped));
                OnPropertyChanged(nameof(AccessibleText));
            }
        }
    }

    /// <summary>Gets the actual underlying phase detail.</summary>
    public string Detail
    {
        get => detail;
        private set
        {
            if (SetProperty(ref detail, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(DetailText));
                OnPropertyChanged(nameof(AccessibleText));
            }
        }
    }

    /// <summary>Gets the accumulated stage elapsed time.</summary>
    public TimeSpan Elapsed
    {
        get => elapsed;
        private set
        {
            if (SetProperty(ref elapsed, value))
            {
                OnPropertyChanged(nameof(ElapsedText));
                OnPropertyChanged(nameof(AccessibleText));
            }
        }
    }

    /// <summary>Gets the status text.</summary>
    public string StatusText => Status.ToString();

    /// <summary>Gets the detail text with a separator when present.</summary>
    public string DetailText => string.IsNullOrWhiteSpace(Detail) ? StatusText : $"{StatusText} — {Detail}";

    /// <summary>Gets the elapsed display text.</summary>
    public string ElapsedText => Elapsed <= TimeSpan.Zero
        ? string.Empty
        : string.Create(CultureInfo.InvariantCulture, $"{Elapsed.TotalSeconds:0.###} s");

    /// <summary>Gets the combined screen-reader text.</summary>
    public string AccessibleText => string.IsNullOrWhiteSpace(ElapsedText)
        ? $"{Name}: {DetailText}"
        : $"{Name}: {DetailText} ({ElapsedText})";

    public bool IsPending => Status == BuildStageStatus.Pending;
    public bool IsRunning => Status == BuildStageStatus.Running;
    public bool IsCompleted => Status == BuildStageStatus.Completed;
    public bool IsFailed => Status == BuildStageStatus.Failed;
    public bool IsCancelled => Status == BuildStageStatus.Cancelled;
    public bool IsSkipped => Status == BuildStageStatus.Skipped;

    internal void Reset()
    {
        Status = BuildStageStatus.Pending;
        Detail = string.Empty;
        Elapsed = TimeSpan.Zero;
    }

    internal void Start(string phaseDetail)
    {
        Status = BuildStageStatus.Running;
        Detail = phaseDetail;
    }

    internal void UpdateDetail(string phaseDetail)
    {
        Detail = phaseDetail;
    }

    internal void AddElapsed(TimeSpan value) => Elapsed += value;

    internal void Complete()
    {
        if (Status == BuildStageStatus.Running)
        {
            Status = BuildStageStatus.Completed;
        }
    }

    internal void Fail(string failureDetail)
    {
        if (Status != BuildStageStatus.Completed && Status != BuildStageStatus.Skipped)
        {
            Status = BuildStageStatus.Failed;
            if (!string.IsNullOrWhiteSpace(failureDetail))
            {
                Detail = failureDetail;
            }
        }
    }

    internal void Cancel(string? phaseDetail = null)
    {
        if (Status != BuildStageStatus.Completed && Status != BuildStageStatus.Skipped)
        {
            Status = BuildStageStatus.Cancelled;
            if (!string.IsNullOrWhiteSpace(phaseDetail))
            {
                Detail = phaseDetail;
            }
        }
    }

    internal void Skip()
    {
        Status = BuildStageStatus.Skipped;
    }
}
