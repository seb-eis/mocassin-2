// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.Energy;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Editing;
using Mocassin.Core.Model.Energy;
using Mocassin.Symmetry.Energy;

namespace Mocassin.App.Tests.Editors.Energy;

/// <summary>
/// Pins the unstable-environments table/detail: custom and inherited state, customize/inherit, sampled pairs,
/// and the foreign-environment conflict.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class EnergyUnstableEditorTests
{
    [Fact]
    public async Task CeriaUnstableSiteShowsCustomEnvironmentAndSampledPairs()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);
        var site = entry.Project.Structure.Sites.Single(candidate => candidate.Stability == Core.Model.Structure.SiteStability.Unstable);
        var row = editor.Table.Rows.Single(candidate => candidate.ObjectId == site.Id.Value);

        Assert.Equal("Custom", row.Cells[1].Text);
        Assert.True(editor.RequestSelection(site.Id.Value));
        var detail = Assert.IsType<UnstableEnvironmentDetailViewModel>(editor.Detail);
        Assert.True(detail.IsCustom);
        Assert.True(detail.SampledImages > 0);
        Assert.True(detail.SampledTables > 0);
    }

    [Fact]
    public async Task InheritRemovesTheCustomEnvironmentAndRevertsToInherited()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);
        var site = entry.Project.Structure.Sites.Single(candidate => candidate.Stability == Core.Model.Structure.SiteStability.Unstable);
        Assert.True(editor.RequestSelection(site.Id.Value));
        var detail = Assert.IsType<UnstableEnvironmentDetailViewModel>(editor.Detail);
        entry.Session.EditCoordinator.Apply(
            "Remove cluster",
            (projectEditor, project) => projectEditor.RemoveCluster(project, entry.Project.Model.Clusters[0].Id));
        Assert.True(editor.RequestSelection(site.Id.Value));
        detail = Assert.IsType<UnstableEnvironmentDetailViewModel>(editor.Detail);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        detail.InheritCommand.Execute(null);

        Assert.Empty(entry.Session.Project.Model.UnstableEnvironments);
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
        Assert.Equal("Inherited", editor.Table.Rows.Single(candidate => candidate.ObjectId == site.Id.Value).Cells[1].Text);
    }

    [Fact]
    public async Task CustomizeAddsTheStableCutoffAsOneUndoEntry()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var site = entry.Project.Structure.Sites.Single(candidate => candidate.Stability == Core.Model.Structure.SiteStability.Unstable);
        entry.Session.EditCoordinator.Apply(
            "Remove cluster",
            (projectEditor, project) => projectEditor.RemoveCluster(project, entry.Project.Model.Clusters[0].Id));
        entry.Session.EditCoordinator.Apply(
            "Remove environment",
            (projectEditor, project) => projectEditor.RemoveUnstableEnvironment(project, site.Id));
        using var editor = CreateEditor(entry);
        Assert.True(editor.RequestSelection(site.Id.Value));
        var detail = Assert.IsType<UnstableEnvironmentDetailViewModel>(editor.Detail);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        detail.CustomizeCommand.Execute(null);

        var environment = entry.Session.Project.FindEnvironment(site.Id);
        Assert.NotNull(environment);
        Assert.Equal(2.7, environment!.Cutoff.Value, 6);
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
    }

    [Fact]
    public async Task ForeignEnvironmentEditMarksTheOpenDetailConflicted()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);
        var site = entry.Project.Structure.Sites.Single(candidate => candidate.Stability == Core.Model.Structure.SiteStability.Unstable);
        Assert.True(editor.RequestSelection(site.Id.Value));
        var detail = Assert.IsType<UnstableEnvironmentDetailViewModel>(editor.Detail);
        var environment = entry.Project.FindEnvironment(site.Id)!;

        entry.Session.EditCoordinator.Apply(
            "Change environment cutoff",
            (projectEditor, project) => projectEditor.UpdateUnstableEnvironment(
                project,
                environment with { Cutoff = new Mocassin.Core.Units.LengthAngstrom(1.6) }));

        Assert.True(detail.HasConflict);
    }

    private static EnergyUnstableEditorViewModel CreateEditor(
        Mocassin.App.ViewModels.Projects.ProjectWorkspaceEntry entry) =>
        new(
            entry.Session,
            new ShellRegionsViewModel(),
            new EnergyPreviewService(),
            new EnergyGeometryValidator());
}
