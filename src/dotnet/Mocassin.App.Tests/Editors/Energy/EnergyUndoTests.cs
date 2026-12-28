// SPDX-License-Identifier: MIT

using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.Energy;
using Mocassin.App.ViewModels.Editors.Energy.Clusters;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Packages.Energy;
using Mocassin.Symmetry.Energy;

namespace Mocassin.App.Tests.Editors.Energy;

/// <summary>
/// Pins undo/redo across the 25A1/25A2 stable, unstable, and cluster edits.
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
        var shell = new EnergyGeometryPreviewService().TryCreateShell(entry.Project.Model, center, out _);
        var point = shell!.Points.First(candidate => candidate.SiteId != center);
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

    [Fact]
    public async Task ClusterUpdateReorderAndRemoveAreOneEntryEach()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateClusterEditor(entry);
        var cluster = entry.Project.Model.Clusters.Single();
        Assert.True(editor.RequestSelection(cluster.Id.Value));
        var detail = Assert.IsType<ClusterDetailViewModel>(editor.Detail);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        detail.Name = "Renamed cluster";
        Assert.Equal(EditApplyOutcome.Applied, detail.Commit().Outcome);
        Assert.Equal("Renamed cluster", entry.Project.Model.Clusters.Single().Name);
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal(cluster.Name, entry.Project.Model.Clusters.Single().Name);
        Assert.True(entry.Session.EditCoordinator.Redo());

        Assert.True(editor.RequestSelection(cluster.Id.Value));
        detail = Assert.IsType<ClusterDetailViewModel>(editor.Detail);
        detail.SelectedOffsetRow = detail.OffsetRows[0];
        var before = entry.Project.Model.Clusters.Single().OffsetVectors[0];
        detail.MoveDownCommand.Execute(null);
        Assert.Equal(EditApplyOutcome.Applied, detail.Commit().Outcome);
        Assert.NotEqual(before, entry.Project.Model.Clusters.Single().OffsetVectors[0]);
        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal(before, entry.Project.Model.Clusters.Single().OffsetVectors[0]);

        Assert.True(editor.RequestSelection(cluster.Id.Value));
        editor.RemoveCommand.Execute(null);
        Assert.Empty(entry.Project.Model.Clusters);
        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Single(entry.Project.Model.Clusters);
    }

    private static EnergyClustersEditorViewModel CreateClusterEditor(
        Mocassin.App.ViewModels.Projects.ProjectWorkspaceEntry entry) =>
        new(
            entry.Session,
            new ShellRegionsViewModel(),
            new EnergyPreviewService(),
            new EnergyGeometryPreviewService(),
            new EnergyGeometryValidator(),
            TimeProvider.System,
            new InlineUiDispatcher(),
            new EnergyCompilePreviewSource(new EnergyCompilePreviewService()),
            new EnergyPreviewController(),
            new ProjectDocumentHasher());

}
