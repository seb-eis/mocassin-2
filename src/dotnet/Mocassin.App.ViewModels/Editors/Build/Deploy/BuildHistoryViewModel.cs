// SPDX-License-Identifier: MIT

using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Dialogs;
using Mocassin.App.ViewModels.Dialogs.Requests;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Settings.Build;

namespace Mocassin.App.ViewModels.Editors.Build.Deploy;

/// <summary>
/// The per-project build-history list with selection, missing-file state, and confirmed clear.
/// </summary>
internal sealed class BuildHistoryViewModel : ObservableObject
{
    private readonly IBuildSettingsService settings;
    private readonly IProjectFileProbe probe;
    private readonly IDialogService dialogs;
    private readonly TimeProvider clock;
    private BuildHistoryEntryViewModel? selectedEntry;
    private Guid projectId;
    private string projectPath = string.Empty;
    private string message = string.Empty;
    private bool isClearing;

    /// <summary>
    /// Initializes the history list.
    /// </summary>
    public BuildHistoryViewModel(
        IBuildSettingsService settings,
        IProjectFileProbe probe,
        IDialogService dialogs,
        TimeProvider clock)
    {
        this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
        this.probe = probe ?? throw new ArgumentNullException(nameof(probe));
        this.dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
        ClearHistoryCommand = new AsyncRelayCommand(ClearHistoryAsync, () => HasEntries && !IsClearing && projectId != Guid.Empty);
    }

    /// <summary>Raised when the selected history row changes.</summary>
    public event EventHandler<BuildHistoryEntryViewModel?>? SelectionChanged;

    /// <summary>Gets the history rows, newest first.</summary>
    public ObservableCollection<BuildHistoryEntryViewModel> Entries { get; } = [];

    /// <summary>Gets the selected row.</summary>
    public BuildHistoryEntryViewModel? SelectedEntry
    {
        get => selectedEntry;
        set
        {
            if (SetProperty(ref selectedEntry, value))
            {
                OnPropertyChanged(nameof(HasSelectedEntry));
                OnPropertyChanged(nameof(SelectedSummaryText));
                SelectionChanged?.Invoke(this, value);
            }
        }
    }

    public bool HasSelectedEntry => SelectedEntry is not null;
    public string SelectedSummaryText => SelectedEntry?.SummaryText ?? string.Empty;
    public bool HasEntries => Entries.Count > 0;
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Bound view property.")]
    public string EmptyText => "No build history for this project.";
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

    public bool IsClearing
    {
        get => isClearing;
        private set
        {
            if (SetProperty(ref isClearing, value))
            {
                ClearHistoryCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public IAsyncRelayCommand ClearHistoryCommand { get; }

    /// <summary>
    /// Loads the stored history for one project.
    /// </summary>
    public void LoadForProject(Guid projectId, string? projectPath)
    {
        this.projectId = projectId;
        this.projectPath = projectPath ?? string.Empty;
        Reload(preserveEntry: null);
    }

    /// <summary>
    /// Reloads rows from the current settings snapshot.
    /// </summary>
    internal void Reload(BuildHistoryEntryViewModel? preserveEntry = null)
    {
        var selected = preserveEntry ?? SelectedEntry;
        Entries.Clear();
        if (projectId != Guid.Empty)
        {
            var project = settings.GetProject(projectId);
            foreach (var entry in project.History)
            {
                Entries.Add(new BuildHistoryEntryViewModel(entry, probe));
            }
        }

        OnPropertyChanged(nameof(HasEntries));
        OnPropertyChanged(nameof(EmptyText));
        if (selected is not null)
        {
            var replacement = Entries.FirstOrDefault(candidate => candidate.Entry == selected.Entry);
            if (ReferenceEquals(replacement, selected))
            {
                // Same row instance: keep the selection.
            }
            else if (replacement is not null && ReferenceEquals(selectedEntry, selected))
            {
                // Refresh the row wrapper without re-announcing the same selected entry.
                selectedEntry = replacement;
                OnPropertyChanged(nameof(SelectedEntry));
                OnPropertyChanged(nameof(HasSelectedEntry));
                OnPropertyChanged(nameof(SelectedSummaryText));
            }
            else
            {
                SelectedEntry = replacement;
            }
        }
        else if (SelectedEntry is not null && !Entries.Contains(SelectedEntry))
        {
            SelectedEntry = null;
        }

        ClearHistoryCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Persists one terminal history entry for this project; failure is a non-fatal inline warning.
    /// </summary>
    internal Task AppendAsync(BuildHistoryEntry entry, CancellationToken cancellationToken = default) =>
        AppendAsync(projectId, projectPath, entry, reload: true, cancellationToken);

    /// <summary>
    /// Persists one terminal history entry for an explicit project identity; reloads the visible list when active.
    /// </summary>
    internal async Task AppendAsync(
        Guid targetProjectId,
        string? targetProjectPath,
        BuildHistoryEntry entry,
        bool reload,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (targetProjectId == Guid.Empty)
        {
            return;
        }

        var result = await settings.AppendHistoryAsync(
            targetProjectId,
            targetProjectPath,
            entry,
            clock.GetUtcNow(),
            cancellationToken).ConfigureAwait(true);
        if (reload)
        {
            if (!result.IsSuccess)
            {
                Message = $"Build history could not be saved: {result.Message ?? "settings write failed."}";
            }
            else
            {
                Message = string.Empty;
            }

            Reload();
        }
    }

    /// <summary>
    /// Clears only this project's entries after confirmation.
    /// </summary>
    internal async Task ClearHistoryAsync()
    {
        if (projectId == Guid.Empty || !HasEntries || IsClearing)
        {
            return;
        }

        var confirmed = await dialogs.ConfirmAsync(new ConfirmDialogRequest(
            "Clear build history",
            "Remove this project's app-local build history? The packages and project file are not changed.",
            "Clear history",
            "Cancel",
            IsDestructive: true)).ConfigureAwait(true);
        if (!confirmed)
        {
            return;
        }

        IsClearing = true;
        try
        {
            var result = await settings.ClearHistoryAsync(
                projectId,
                projectPath,
                clock.GetUtcNow()).ConfigureAwait(true);
            if (!result.IsSuccess)
            {
                Message = $"Build history could not be cleared: {result.Message ?? "settings write failed."}";
            }
            else
            {
                Message = string.Empty;
                SelectedEntry = null;
            }

            Reload();
        }
        finally
        {
            IsClearing = false;
        }
    }

    /// <summary>
    /// Formats a history count for display/tests.
    /// </summary>
    public string CountText => Entries.Count.ToString(CultureInfo.InvariantCulture);
}
