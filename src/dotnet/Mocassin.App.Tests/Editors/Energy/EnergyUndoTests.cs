// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.Energy;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Symmetry.Energy;

namespace Mocassin.App.Tests.Editors.Energy;

/// <summary>
/// Pins undo/redo across the 25A1 stable and unstable environment edits.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class EnergyUndoTests
{
    [Fact]
    public async Task StableCutoffUndoAndRedoAreOneEntry()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = new EnergyStableEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            new EnergyPreviewService(),
            new EnergyGeometryPreviewService(),
            new EnergyGeometryValidator());
        var undoDepth = entry.Session.Document.UndoStack.Length;
        editor.Stable.CutoffText = "3.0";
        editor.Stable.Commit();
        Assert.Equal(3.0, entry.Session.Project.Model.StableEnvironment!.Cutoff.Value, 6);
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);

        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal(2.7, entry.Session.Project.Model.StableEnvironment!.Cutoff.Value, 6);
        Assert.True(entry.Session.EditCoordinator.Redo());
        Assert.Equal(3.0, entry.Session.Project.Model.StableEnvironment!.Cutoff.Value, 6);
    }

    [Fact]
    public async Task StableFilterApplyUndoRedoAndSavePointAreOneEntry()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = new EnergyStableEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            new EnergyPreviewService(),
            new EnergyGeometryPreviewService(),
            new EnergyGeometryValidator());
        editor.Stable.SelectedDiagramSite = editor.Stable.DiagramSites.First();
        editor.Stable.RefreshPreviewNow();
        var center = editor.Stable.SelectedDiagramSite!.Value;
        var point = editor.Stable.Ring.Points.First(candidate => candidate.SiteId != center);
        editor.Stable.Filters.AddCommand.Execute(null);
        var row = Assert.IsType<EnergyFilterRowViewModel>(editor.Stable.Filters.SelectedRow);
        row.StartText = "0";
        row.EndText = "2.7";
        row.SiteAPicker.Selected = row.SiteAPicker.FilteredOptions.First(option => option.Value == center);
        row.SiteBPicker.Selected = row.SiteBPicker.FilteredOptions.First(option => option.Value == point.SiteId);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        Assert.Equal(EditApplyOutcome.Applied, editor.Stable.Commit().Outcome);
        Assert.Single(entry.Session.Project.Model.StableEnvironment!.Filters);
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);

        entry.Session.Document.MarkSaved();
        entry.Session.EditCoordinator.NotifySaved();
        Assert.False(entry.Session.Document.IsDirty);
        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Empty(entry.Session.Project.Model.StableEnvironment!.Filters);
        Assert.True(entry.Session.Document.IsDirty);
        Assert.True(entry.Session.EditCoordinator.Redo());
        Assert.Single(entry.Session.Project.Model.StableEnvironment!.Filters);
        Assert.False(entry.Session.Document.IsDirty);
    }

    [Fact]
    public async Task UnstableInheritUndoAndRedoAreOneEntry()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var site = entry.Project.Structure.Sites.Single(
            candidate => candidate.Stability == Core.Model.Structure.SiteStability.Unstable);
        entry.Session.EditCoordinator.Apply(
            "Remove cluster",
            (projectEditor, project) => projectEditor.RemoveCluster(project, entry.Project.Model.Clusters[0].Id));
        using var editor = new EnergyUnstableEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            new EnergyPreviewService(),
            new EnergyGeometryPreviewService(),
            new EnergyGeometryValidator());
        Assert.True(editor.RequestSelection(site.Id.Value));
        var detail = Assert.IsType<UnstableEnvironmentDetailViewModel>(editor.Detail);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        detail.RequestInheritCommand.Execute(null);
        detail.ConfirmInheritCommand.Execute(null);
        Assert.Null(entry.Session.Project.FindEnvironment(site.Id));
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);

        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.NotNull(entry.Session.Project.FindEnvironment(site.Id));
        Assert.True(entry.Session.EditCoordinator.Redo());
        Assert.Null(entry.Session.Project.FindEnvironment(site.Id));
    }
}
