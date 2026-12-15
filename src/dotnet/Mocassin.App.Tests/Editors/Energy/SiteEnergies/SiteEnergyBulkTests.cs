// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Energy;
using Mocassin.Core.Units;

namespace Mocassin.App.Tests.Editors.Energy.SiteEnergies;

/// <summary>
/// Pins the rectangular TSV paste/clear, the invalid-card gate, and the copy format.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class SiteEnergyBulkTests
{
    [Fact]
    public async Task PasteAppliesTheRectangularBlockAndIsOneUndo()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var clipboard = new RecordingClipboardService { Text = "0.1\t0\n0\t0" };
        using var editor = Create(entry, clipboard, out _);
        var oxygenSite = entry.Project.Structure.Sites.Single(site => site.Name == "O");
        var transition = entry.Project.Structure.Sites.Single(site => site.Name == "O transition");
        var oxygen = entry.Project.Particles.Single(particle => particle.Name == "O2-").Id;
        var vacancy = entry.Project.Particles.Single(particle => particle.Name == "Vacancy").Id;
        editor.Matrix.SelectSite(oxygenSite.Id.Value, oxygen, focus: false);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        await editor.Matrix.PasteCommand.ExecuteAsync(null);

        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
        Assert.Equal(0.1, SiteEnergyTable.Value(editor.SelectedTemplate, oxygenSite.Id, oxygen), 10);
        Assert.Equal(0d, SiteEnergyTable.Value(editor.SelectedTemplate, oxygenSite.Id, vacancy), 10);
        Assert.Equal(0d, SiteEnergyTable.Value(editor.SelectedTemplate, transition.Id, vacancy), 10);
        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal(-0.5, SiteEnergyTable.Value(editor.SelectedTemplate, oxygenSite.Id, oxygen), 10);
    }

    [Fact]
    public async Task CopyUsesHeaderlessTSVAndBlankForDisabledCells()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var clipboard = new RecordingClipboardService();
        using var editor = Create(entry, clipboard, out _);
        var oSite = entry.Project.Structure.Sites.Single(site => site.Name == "O");
        var oxygen = entry.Project.Particles.Single(particle => particle.Name == "O2-").Id;
        editor.Matrix.SelectSite(oSite.Id.Value, oxygen, focus: false);

        await editor.Matrix.CopyCommand.ExecuteAsync(null);

        var copied = Assert.Single(clipboard.Values);
        Assert.Contains("-0.5", copied, StringComparison.Ordinal);
        Assert.DoesNotContain("siteId", copied, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InvalidCardDisablesEveryBulkPathAndRemoveAllRecovers()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var oSite = entry.Project.Structure.Sites.Single(site => site.Name == "O");
        var oxygen = entry.Project.Particles.Single(particle => particle.Name == "O2-").Id;
        var template = Assert.Single(entry.Project.Parameterizations);
        var invalid = entry.Project with
        {
            Parameterizations =
            [
                template with
                {
                    SiteEnergies = [new SiteEnergyValue(oSite.Id, oxygen, new EnergyEv(101))],
                },
            ],
        };
        var session = ProjectSession.CreateStandalone(invalid, entry.Path);
        var clipboard = new RecordingClipboardService { Text = "0.1" };
        using var editor = Create(session, entry, clipboard, out _);
        var undoDepth = session.Document.UndoStack.Length;

        Assert.True(editor.Matrix.HasInvalidEntries);
        Assert.False(editor.Matrix.PasteCommand.CanExecute(null));
        Assert.False(editor.Matrix.ClearRowCommand.CanExecute(null));
        Assert.False(editor.Matrix.ClearColumnCommand.CanExecute(null));
        Assert.False(editor.Matrix.ImportCommand.CanExecute(null));
        Assert.False(editor.Matrix.ExportCommand.CanExecute(null));
        Assert.True(editor.Matrix.RemoveAllInvalidCommand.CanExecute(null));

        editor.Matrix.RemoveAllInvalidCommand.Execute(null);

        Assert.False(editor.Matrix.HasInvalidEntries);
        Assert.True(editor.Matrix.CanBulkEdit);
        Assert.Equal(undoDepth + 1, session.Document.UndoStack.Length);
    }

    [Fact]
    public async Task ClearSelectionClearsOnlyTheRectangleAsOneUndo()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var clipboard = new RecordingClipboardService();
        using var editor = Create(entry, clipboard, out _);
        var oSite = entry.Project.Structure.Sites.Single(site => site.Name == "O");
        var oxygen = entry.Project.Particles.Single(particle => particle.Name == "O2-").Id;
        editor.Matrix.SelectSite(oSite.Id.Value, oxygen, focus: false);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        editor.Matrix.Clear(editor.Matrix.Matrix.Selection);

        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
        Assert.Equal(0d, SiteEnergyTable.Value(editor.SelectedTemplate, oSite.Id, oxygen), 10);
        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal(-0.5, SiteEnergyTable.Value(editor.SelectedTemplate, oSite.Id, oxygen), 10);
    }

    private static EnergySiteEnergiesEditorViewModel Create(
        ProjectWorkspaceEntry entry,
        RecordingClipboardService clipboard,
        out FakeStorageService storage)
    {
        storage = new FakeStorageService();
        return new EnergySiteEnergiesEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            clipboard,
            storage);
    }

    private static EnergySiteEnergiesEditorViewModel Create(
        ProjectSession session,
        ProjectWorkspaceEntry source,
        RecordingClipboardService clipboard,
        out FakeStorageService storage)
    {
        storage = new FakeStorageService();
        return new EnergySiteEnergiesEditorViewModel(
            session,
            new ShellRegionsViewModel(),
            clipboard,
            storage);
    }
}
