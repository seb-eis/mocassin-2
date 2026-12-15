// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;
using Mocassin.App.ViewModels.Shell;

namespace Mocassin.App.Tests.Editors.Energy.SiteEnergies;

/// <summary>
/// Pins one undo entry per cell, row/column, paste, and import, and the save-point/dirty behavior.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class SiteEnergyUndoTests
{
    [Fact]
    public async Task CellRowPasteAndImportAreOneUndoEachAndRestoreTheSavePoint()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var clipboard = new RecordingClipboardService { Text = "0.1\t0\n0\t0" };
        var storage = new FakeStorageService();
        using var editor = new EnergySiteEnergiesEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            clipboard,
            storage);
        var oSite = entry.Project.Structure.Sites.Single(site => site.Name == "O");
        var oxygen = entry.Project.Particles.Single(particle => particle.Name == "O2-").Id;
        var start = entry.Session.Document.UndoStack.Length;

        editor.Matrix.SelectSite(oSite.Id.Value, oxygen, focus: false);
        Assert.True(editor.Matrix.Commit(editor.Matrix.Matrix.ActiveCell, "0.25").HasChange);
        Assert.Equal(start + 1, entry.Session.Document.UndoStack.Length);
        Assert.True(entry.Session.Document.IsDirty);
        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.False(entry.Session.Document.IsDirty);

        editor.Matrix.SelectSite(oSite.Id.Value, oxygen, focus: false);
        editor.Matrix.ClearRowCommand.Execute(null);
        Assert.Equal(start + 1, entry.Session.Document.UndoStack.Length);
        Assert.True(entry.Session.EditCoordinator.Undo());

        editor.Matrix.SelectSite(oSite.Id.Value, oxygen, focus: false);
        await editor.Matrix.PasteCommand.ExecuteAsync(null);
        Assert.Equal(start + 1, entry.Session.Document.UndoStack.Length);
        Assert.True(entry.Session.EditCoordinator.Undo());

        var csv = SiteEnergyCsv.Format(entry.Project, Assert.Single(entry.Project.Parameterizations)).Replace(
            "018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5f07,O transition,,0,0",
            "018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5f07,O transition,,0.25,0",
            StringComparison.Ordinal);
        storage.OpenPath = "in.csv";
        storage.Files["in.csv"] = csv;
        await editor.Matrix.ImportCommand.ExecuteAsync(null);
        Assert.NotNull(editor.Matrix.PendingImport);
        editor.Matrix.ApplyImportCommand.Execute(null);
        Assert.Equal(start + 1, entry.Session.Document.UndoStack.Length);
        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.False(entry.Session.Document.IsDirty);

        while (entry.Session.EditCoordinator.CanUndo)
        {
            entry.Session.EditCoordinator.Undo();
        }

        Assert.False(entry.Session.Document.IsDirty);
    }

    [Fact]
    public async Task CommittingTheSameValueIsANoOpWithNoUndoEntry()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = new EnergySiteEnergiesEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            new RecordingClipboardService(),
            new FakeStorageService());
        var oSite = entry.Project.Structure.Sites.Single(site => site.Name == "O");
        var oxygen = entry.Project.Particles.Single(particle => particle.Name == "O2-").Id;
        editor.Matrix.SelectSite(oSite.Id.Value, oxygen, focus: false);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        var result = editor.Matrix.Commit(editor.Matrix.Matrix.ActiveCell, "-0.5");

        Assert.True(result.IsSuccess);
        Assert.False(result.HasChange);
        Assert.Equal(undoDepth, entry.Session.Document.UndoStack.Length);
        Assert.Equal(-0.5, SiteEnergyTable.Value(Assert.Single(entry.Project.Parameterizations), oSite.Id, oxygen), 10);
    }
}
