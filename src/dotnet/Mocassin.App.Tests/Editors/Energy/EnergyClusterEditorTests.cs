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



    [Fact]
    public async Task HalfValidAddFormNeverCommits()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);
        var undoDepth = entry.Session.Document.UndoStack.Length;
        editor.AddCommand.Execute(null);
        var detail = Assert.IsType<ClusterDetailViewModel>(editor.Detail);
        Assert.False(detail.CanApply);

        var result = detail.Commit();

        Assert.Single(entry.Project.Model.Clusters);
        Assert.Equal(undoDepth, entry.Session.Document.UndoStack.Length);
        Assert.False(result.HasChange);
    }

    [Fact]
    public async Task DuplicateOffsetsBlockApply()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);
        editor.AddCommand.Execute(null);
        var detail = Assert.IsType<ClusterDetailViewModel>(editor.Detail);
        detail.CenterSite = detail.CenterSites.First();
        detail.AddOffsetCommand.Execute(null);
        detail.AddOffsetCommand.Execute(null);
        var row = Assert.IsType<ClusterOffsetRowViewModel>(detail.OffsetRows[0]);
        row.AText = "0.1";
        row.BText = "0.1";
        row.CText = "0.1";
        detail.OffsetRows[1].AText = "0.1";
        detail.OffsetRows[1].BText = "0.1";
        detail.OffsetRows[1].CText = "0.1";
        detail.RefreshPreviewNow();

        Assert.False(detail.CanApply);
        Assert.Contains(detail.OffsetRows, static offsetRow => offsetRow.HasError);
    }

    [Fact]
    public async Task UnstableCentreWithoutEnvironmentBlocksApply()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var project = entry.Project with
        {
            Model = entry.Project.Model with { UnstableEnvironments = [] },
        };
        var session = ProjectSession.CreateStandalone(project, entry.Path, entry.LastWrittenUtc);
        var modified = new ProjectWorkspaceEntry(session);
        using var editor = CreateEditor(modified);
        var cluster = modified.Project.Model.Clusters.Single();
        Assert.True(editor.RequestSelection(cluster.Id.Value));
        var detail = Assert.IsType<ClusterDetailViewModel>(editor.Detail);
        detail.RefreshPreviewNow();

        Assert.False(detail.CanApply);
        Assert.Contains("unavailable", detail.PreviewStatus, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ForeignChangePreservesAStagedOffsetAndMarksConflict()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);
        var cluster = entry.Project.Model.Clusters.Single();
        Assert.True(editor.RequestSelection(cluster.Id.Value));
        var detail = Assert.IsType<ClusterDetailViewModel>(editor.Detail);
        detail.OffsetRows[0].AText = "0.1";
        Assert.True(detail.HasUncommittedChanges);

        entry.Session.EditCoordinator.Apply(
            "Change cluster elsewhere",
            (projectEditor, project) => projectEditor.UpdateCluster(
                project,
                cluster with { Name = "Changed elsewhere" }));

        Assert.False(detail.IsRemoved);
        Assert.Equal("0.1", detail.OffsetRows[0].AText);
        Assert.False(string.IsNullOrWhiteSpace(detail.ConflictMessage));
    }

    [Fact]
    public async Task ForeignChangeKeepsTheUncommittedAddFormUsable()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);
        var source = entry.Project.Model.Clusters.Single();
        editor.AddCommand.Execute(null);
        var detail = Assert.IsType<ClusterDetailViewModel>(editor.Detail);
        detail.CenterSite = detail.CenterSites.Single(option => option.Value == source.CenterSiteId);
        detail.AddOffsetCommand.Execute(null);
        detail.AddOffsetCommand.Execute(null);
        detail.OffsetRows[0].AText = "-0.25";
        detail.OffsetRows[1].AText = "0.25";
        detail.RefreshPreviewNow();
        Assert.True(detail.CanApply);

        entry.Session.EditCoordinator.Apply(
            "Change cluster elsewhere",
            (projectEditor, project) => projectEditor.UpdateCluster(
                project,
                source with { Name = "Changed elsewhere" }));

        Assert.False(detail.IsRemoved);
        Assert.True(detail.CanApply);
        Assert.Equal(2, detail.OffsetRows.Count);
        Assert.Equal("-0.25", detail.OffsetRows[0].AText);
    }

    [Fact]
    public async Task UnavailablePermutationPreviewDoesNotPresentZeroCounts()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);
        var cluster = entry.Project.Model.Clusters.Single();
        Assert.True(editor.RequestSelection(cluster.Id.Value));
        var detail = Assert.IsType<ClusterDetailViewModel>(editor.Detail);
        detail.OffsetRows[0].AText = "not-a-number";
        detail.RefreshPreviewNow();

        Assert.False(detail.HasPermutationPreview);
        Assert.Contains("unavailable", detail.PreviewStatus, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TemplateUsageIsInformationalAndDoesNotBlockClusterDeletion()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var cluster = entry.Project.Model.Clusters.Single();
        var template = new Mocassin.Core.Model.ParameterizationTemplate(
            ParameterizationId.New(),
            "Energy template",
            new string('a', 64),
            DateTimeOffset.UtcNow,
            groupSets:
            [
                new Mocassin.Core.Model.GroupEnergySet(
                    new string('a', 64),
                    cluster.Id,
                    cluster.CenterSiteId,
                    []),
            ]);
        var session = ProjectSession.CreateStandalone(
            entry.Project with { Parameterizations = [template] },
            entry.Path,
            entry.LastWrittenUtc);
        var templatedEntry = new ProjectWorkspaceEntry(session);
        using var editor = CreateEditor(templatedEntry);
        Assert.True(editor.RequestSelection(cluster.Id.Value));
        var detail = Assert.IsType<ClusterDetailViewModel>(editor.Detail);
        Assert.Contains("Energy template", detail.TemplateUsageText, StringComparison.Ordinal);

        editor.ShowUsagesCommand.Execute(null);

        var usage = Assert.Single(editor.SelectedUsages);
        Assert.Equal(Mocassin.App.ViewModels.Editors.Usage.ModelUsageKind.ParameterizationTemplate, usage.Kind);
        Assert.False(usage.IsBlocking);
        Assert.False(usage.IsNavigable);

        editor.RemoveCommand.Execute(null);
        Assert.Empty(templatedEntry.Project.Model.Clusters);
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
