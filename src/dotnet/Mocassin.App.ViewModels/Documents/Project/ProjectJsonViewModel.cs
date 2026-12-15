// SPDX-License-Identifier: MIT

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Dialogs;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Icons;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Project;

namespace Mocassin.App.ViewModels.Documents.Project;

/// <summary>
/// Read-only canonical project JSON document with syntax presentation, search, copy, and save-a-copy.
/// </summary>
internal sealed partial class ProjectJsonViewModel : ProjectDocumentViewModel, IInspectorContributor
{
    private readonly ProjectWorkspaceEntry entry;
    private readonly IClipboardService clipboard;
    private readonly IStorageService storage;
    private IReadOnlyList<JsonTextMatch> matches = [];

    [ObservableProperty]
    private string jsonText;

    [ObservableProperty]
    private string searchText = string.Empty;

    [ObservableProperty]
    private int currentMatchIndex = -1;

    [ObservableProperty]
    private string? statusMessage;

    /// <summary>
    /// Initializes a project JSON document.
    /// </summary>
    /// <param name="entry">The project workspace entry.</param>
    /// <param name="clipboard">The clipboard boundary.</param>
    /// <param name="storage">The text-file picker/write boundary used by save-a-copy.</param>
    public ProjectJsonViewModel(
        ProjectWorkspaceEntry entry,
        IClipboardService clipboard,
        IStorageService storage)
        : base(new DocumentKey(DocumentKinds.ProjectJson, entry.Id), entry.Session.EditCoordinator)
    {
        this.entry = entry;
        this.clipboard = clipboard;
        this.storage = storage ?? throw new ArgumentNullException(nameof(storage));
        jsonText = ProjectJson.Serialize(entry.Project, indented: true);
        RecomputeMatches();
    }

    /// <inheritdoc />
    public override string Title => $"Project JSON — {entry.Name}";

    /// <inheritdoc />
    public override object? Icon => new AppIcon(IconKeys.Json);

    /// <inheritdoc />
    public override string? ToolTip => entry.Path;

    /// <summary>Gets the current search matches.</summary>
    public IReadOnlyList<JsonTextMatch> Matches
    {
        get => matches;
        private set
        {
            if (SetProperty(ref matches, value))
            {
                OnPropertyChanged(nameof(MatchCount));
                OnPropertyChanged(nameof(HasSearchText));
                OnPropertyChanged(nameof(MatchSummaryText));
                OnPropertyChanged(nameof(CanFind));
            }
        }
    }

    /// <summary>Gets the match count.</summary>
    public int MatchCount => Matches.Count;

    /// <summary>Gets a value indicating whether a search text is present.</summary>
    public bool HasSearchText => !string.IsNullOrEmpty(SearchText);

    /// <summary>Gets the match summary shown beside the search controls.</summary>
    public string MatchSummaryText => !HasSearchText
        ? string.Empty
        : Matches.Count == 0
            ? "No matches"
            : $"{CurrentMatchIndex + 1} of {Matches.Count}";

    /// <summary>Gets a value indicating whether match navigation is available.</summary>
    public bool CanFind => Matches.Count > 0;

    /// <summary>Gets a value indicating whether a status message is present.</summary>
    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(StatusMessage);

    /// <inheritdoc />
    public object? CreateInspector(InspectorSelection selection) =>
        new InspectorSummaryViewModel(
            "Project JSON",
            [entry.Path, "Read-only canonical document"]);

    /// <inheritdoc />
    protected override void OnProjectChanged(ProjectChangedEventArgs args)
    {
        if (args.Kind == ProjectChangeKind.Saved)
        {
            return;
        }

        JsonText = ProjectJson.Serialize(entry.Project, indented: true);
        OnPropertyChanged(nameof(Title));
    }

    /// <summary>
    /// Copies the JSON text.
    /// </summary>
    [RelayCommand]
    private Task CopyJsonAsync(CancellationToken cancellationToken) =>
        clipboard.SetTextAsync(JsonText, cancellationToken);

    /// <summary>
    /// Saves a copy of the canonical JSON text through the text-file picker boundary.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "The picker/write boundary failure must become an inline status, not a crash.")]
    [RelayCommand]
    private async Task SaveCopyAsync()
    {
        try
        {
            var path = await storage.PickSaveTextAsync("Save JSON copy", $"{entry.Name}.json", "json");
            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            await storage.WriteTextAsync(path, JsonText);
            StatusMessage = "Saved JSON copy.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"The JSON copy could not be written: {exception.Message}";
        }
    }

    /// <summary>Advances to the next search match, wrapping at the end.</summary>
    [RelayCommand]
    private void FindNext()
    {
        if (Matches.Count == 0)
        {
            return;
        }

        CurrentMatchIndex = (CurrentMatchIndex + 1) % Matches.Count;
    }

    /// <summary>Moves to the previous search match, wrapping at the start.</summary>
    [RelayCommand]
    private void FindPrevious()
    {
        if (Matches.Count == 0)
        {
            return;
        }

        CurrentMatchIndex = CurrentMatchIndex <= 0 ? Matches.Count - 1 : CurrentMatchIndex - 1;
    }

    /// <summary>Clears the search text and matches.</summary>
    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    partial void OnJsonTextChanged(string value) => RecomputeMatches();

    partial void OnSearchTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasSearchText));
        RecomputeMatches();
    }

    partial void OnCurrentMatchIndexChanged(int value) => OnPropertyChanged(nameof(MatchSummaryText));

    partial void OnStatusMessageChanged(string? value) => OnPropertyChanged(nameof(HasStatusMessage));

    private void RecomputeMatches()
    {
        var previous = CurrentMatchIndex;
        Matches = JsonTextSearch.FindMatches(JsonText, SearchText);
        CurrentMatchIndex = Matches.Count == 0 ? -1 : Math.Clamp(previous < 0 ? 0 : previous, 0, Matches.Count - 1);
        OnPropertyChanged(nameof(MatchSummaryText));
    }
}
