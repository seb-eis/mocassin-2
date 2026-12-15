// SPDX-License-Identifier: MIT

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Documents.Project;
using Mocassin.App.Views.Documents.Project;

namespace Mocassin.App.Tests.Documents;

/// <summary>Verifies the spec-23A JSON search, copy, and save-a-copy contract.</summary>
[Trait("Tier", "PR-fast")]
public sealed class JsonSearchAndSaveCopyTests
{
    [Fact]
    public async Task SearchFindsMatchesNavigatesAndReportsEmptyState()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var document = new ProjectJsonViewModel(
            entry,
            new RecordingClipboardService(),
            new FakeStorageService());

        document.SearchText = "ceria";
        Assert.True(document.MatchCount > 0);
        Assert.True(document.HasSearchText);
        Assert.Contains($"1 of {document.MatchCount}", document.MatchSummaryText);
        var first = document.CurrentMatchIndex;
        document.FindNextCommand.Execute(null);
        Assert.NotEqual(first, document.CurrentMatchIndex);
        document.FindPreviousCommand.Execute(null);
        Assert.Equal(first, document.CurrentMatchIndex);

        document.SearchText = "no-such-token-xyz";
        Assert.Empty(document.Matches);
        Assert.Equal("No matches", document.MatchSummaryText);
        Assert.False(document.CanFind);

        document.ClearSearchCommand.Execute(null);
        Assert.Equal(string.Empty, document.SearchText);
        Assert.Empty(document.Matches);
        Assert.Equal(string.Empty, document.MatchSummaryText);
        Assert.False(document.HasSearchText);

        document.SearchText = "Renamed";
        document.JsonText = document.JsonText.Replace("Ceria", "Renamed");
        Assert.True(document.MatchCount > 0);
    }

    [Fact]
    public async Task CopyAndSaveCopyUseClipboardAndTextFileBoundary()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var clipboard = new RecordingClipboardService();
        var storage = new FakeStorageService();
        var document = new ProjectJsonViewModel(entry, clipboard, storage);

        await document.CopyJsonCommand.ExecuteAsync(null);
        Assert.Contains(document.JsonText, clipboard.Values);

        storage.SavePath = "/tmp/copy.json";
        await document.SaveCopyCommand.ExecuteAsync(null);
        Assert.Equal(document.JsonText, storage.Files["/tmp/copy.json"]);
        Assert.Contains("Saved JSON copy", document.StatusMessage);

        storage.SavePath = null;
        document.StatusMessage = null;
        await document.SaveCopyCommand.ExecuteAsync(null);
        Assert.Null(document.StatusMessage);

        storage.WriteException = new IOException("disk full");
        storage.SavePath = "/tmp/copy2.json";
        await document.SaveCopyCommand.ExecuteAsync(null);
        Assert.Contains("disk full", document.StatusMessage, StringComparison.Ordinal);
    }

    [Fact]
    public Task ProjectJsonViewExposesSearchCopyAndSaveControls() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ProjectFixtures.LoadCeriaAsync();
                var storage = new FakeStorageService { SavePath = "/tmp/view-copy.json" };
                var document = new ProjectJsonViewModel(entry, new RecordingClipboardService(), storage);
                var view = new ProjectJsonView { DataContext = document };
                var window = new Window { Width = 900, Height = 600, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    Assert.Contains(
                        view.GetVisualDescendants().OfType<TextBox>(),
                        box => AutomationProperties.GetName(box) == "Search project JSON");
                    Assert.Contains(
                        view.GetVisualDescendants().OfType<Button>(),
                        button => AutomationProperties.GetName(button) == "Copy JSON");
                    Assert.Contains(
                        view.GetVisualDescendants().OfType<Button>(),
                        button => AutomationProperties.GetName(button) == "Save a copy of the project JSON");

                    document.SearchText = "Ceria";
                    HeadlessSession.Pump(window);
                    var block = view.GetVisualDescendants().OfType<SelectableTextBlock>()
                        .Single(control => control.Name == "JsonTextBlock");
                    Assert.Contains(
                        block.Inlines!.OfType<Avalonia.Controls.Documents.Run>(),
                        run => run.Background is not null);
                }
                finally
                {
                    window.Close();
                }
            });
}
