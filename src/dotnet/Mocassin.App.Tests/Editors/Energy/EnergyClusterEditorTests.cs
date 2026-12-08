// SPDX-License-Identifier: MIT

using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.Energy;
using Mocassin.App.ViewModels.Editors.Energy.Clusters;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Ids;
using Mocassin.Packages.Energy;
using Mocassin.Symmetry.Energy;

namespace Mocassin.App.Tests.Editors.Energy;

/// <summary>
/// Pins the 25A2 cluster editor, geometry preview, add gate, and identity semantics.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class EnergyClusterEditorTests
{
    [Fact]
    public async Task CeriaClusterRowAndDetailPreviewArePopulated()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);
        var cluster = entry.Project.Model.Clusters.Single();

        Assert.True(editor.RequestSelection(cluster.Id.Value));
        var detail = Assert.IsType<ClusterDetailViewModel>(editor.Detail);

        Assert.Equal(1, editor.Table.TotalCount);
        Assert.False(detail.IsNew);
        Assert.Equal(2, detail.OffsetRows.Count);
        Assert.True(detail.RawPermutationCount > 0);
        Assert.True(detail.UniquePermutationCount > 0);
        Assert.True(detail.MiniPreview.Points.Count > 0);
        Assert.Contains("Oxygen migration edge", detail.Name, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AddFormRequiresValidGeometryAndAppliesOneEntry()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);
        var source = entry.Project.Model.Clusters.Single();
        editor.AddCommand.Execute(null);
        var detail = Assert.IsType<ClusterDetailViewModel>(editor.Detail);

        Assert.True(detail.IsNew);
        Assert.False(detail.CanApply);

        detail.CenterSite = detail.CenterSites.Single(option => option.Value == source.CenterSiteId);
        detail.AddOffsetCommand.Execute(null);
        detail.AddOffsetCommand.Execute(null);
        var first = detail.OffsetRows[0];
        var second = detail.OffsetRows[1];
        first.AText = "-0.25";
        first.BText = "0";
        first.CText = "0";
        second.AText = "0.25";
        second.BText = "0";
        second.CText = "0";
        detail.RefreshPreviewNow();

        Assert.True(detail.CanApply);
        var undoDepth = entry.Session.Document.UndoStack.Length;
        var result = detail.Commit();

        Assert.Equal(EditApplyOutcome.Applied, result.Outcome);
        Assert.Equal(2, editor.Table.TotalCount);
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
    }

    [Fact]
    public async Task TwoClustersMayShareADisplayName()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var source = entry.Project.Model.Clusters.Single();
        var add = entry.Session.EditCoordinator.Apply(
            "Add same-name cluster",
            (editor, project) => editor.AddCluster(
                project,
                source with { Id = ClusterId.New(), Name = source.Name }));
        using var editor = CreateEditor(entry);

        Assert.True(add.Outcome == EditApplyOutcome.Applied, add.Message);
        Assert.True(add.HasChange);
        Assert.Equal(2, entry.Project.Model.Clusters.Length);
        Assert.Equal(2, editor.Table.TotalCount);
        Assert.Single(editor.Table.Rows.Select(row => row.Cells[0].Text).Distinct(StringComparer.Ordinal));
        Assert.Equal(2, editor.Table.Rows.Select(row => row.ObjectId).Distinct().Count());
    }

    [Fact]
    public async Task DuplicateClusterGetsANewIdAndName()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);
        var source = entry.Project.Model.Clusters.Single();
        Assert.True(editor.RequestSelection(source.Id.Value));
        var undoDepth = entry.Session.Document.UndoStack.Length;

        editor.DuplicateCommand.Execute(null);

        Assert.Equal(2, editor.Table.TotalCount);
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
        Assert.Equal(2, entry.Project.Model.Clusters.Select(cluster => cluster.Id).Distinct().Count());
        Assert.Equal(2, entry.Project.Model.Clusters.Select(cluster => cluster.Name).Distinct().Count());
    }

    private static EnergyClustersEditorViewModel CreateEditor(ProjectWorkspaceEntry entry) =>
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
