// SPDX-License-Identifier: MIT

using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.Energy;
using Mocassin.App.ViewModels.Editors.Energy.Clusters;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Structure;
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
        Assert.True(detail.EmbeddedViewer.HasScene);
        Assert.True(detail.PreviewSummary.HasData);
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
        Assert.All(detail.OffsetRows, static row => Assert.NotEqual("—", row.ResolvedSiteText));
    }

    [Fact]
    public async Task PeriodicImageOffsetsApplyWithoutCrashing()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);
        editor.AddCommand.Execute(null);
        var detail = Assert.IsType<ClusterDetailViewModel>(editor.Detail);
        detail.CenterSite = detail.CenterSites.Single(option => option.Value == entry.Project.Structure.Sites
            .Single(static site => site.Name == "Ce").Id);
        detail.AddOffsetCommand.Execute(null);
        detail.AddOffsetCommand.Execute(null);
        detail.OffsetRows[0].AText = "1";
        detail.OffsetRows[0].BText = "0";
        detail.OffsetRows[0].CText = "0";
        detail.OffsetRows[1].AText = "-1";
        detail.OffsetRows[1].BText = "0";
        detail.OffsetRows[1].CText = "0";

        detail.RefreshPreviewNow();

        Assert.True(detail.CanApply);
        Assert.DoesNotContain("ENM", detail.DiagnosticsText, StringComparison.Ordinal);
        Assert.All(detail.OffsetRows, static row => Assert.False(row.HasError));
        Assert.All(detail.OffsetRows, static row => Assert.Contains("periodic image", row.StatusText, StringComparison.OrdinalIgnoreCase));
        var result = detail.Commit();
        Assert.Equal(EditApplyOutcome.Applied, result.Outcome);
    }

    [Fact]
    public async Task GenuineDuplicateOffsetShowsPeriodicPositionMessageAndBlocksApply()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);
        editor.AddCommand.Execute(null);
        var detail = Assert.IsType<ClusterDetailViewModel>(editor.Detail);
        detail.CenterSite = detail.CenterSites.First();
        detail.AddOffsetCommand.Execute(null);
        detail.AddOffsetCommand.Execute(null);
        foreach (var row in detail.OffsetRows)
        {
            row.AText = "0.25";
            row.BText = "0.25";
            row.CText = "0.25";
        }

        detail.RefreshPreviewNow();

        Assert.False(detail.CanApply);
        Assert.Contains("ENM009", detail.OffsetRows[1].Error, StringComparison.Ordinal);
        Assert.Contains("same surrounding position", detail.OffsetRows[1].Error, StringComparison.Ordinal);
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
    public async Task AddAfterSelectingAnExistingClusterAppendsAndKeepsTheExistingOne()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);
        var existing = entry.Project.Model.Clusters.Single();
        Assert.True(editor.RequestSelection(existing.Id.Value));
        var existingDetail = editor.Detail;

        editor.AddCommand.Execute(null);

        var added = Assert.IsType<ClusterDetailViewModel>(editor.Detail);
        Assert.NotSame(existingDetail, added);
        Assert.True(added.IsNew);
        Assert.NotEqual(existing.Id.Value, added.ObjectId);
        Assert.Empty(editor.Table.SelectedRows);
        Assert.Null(editor.Table.SelectedRow);
        added.CenterSite = added.CenterSites.Single(option => option.Value == existing.CenterSiteId);
        added.AddOffsetCommand.Execute(null);
        added.AddOffsetCommand.Execute(null);
        added.OffsetRows[0].AText = "-0.25";
        added.OffsetRows[0].BText = "0";
        added.OffsetRows[0].CText = "0";
        added.OffsetRows[1].AText = "0.25";
        added.OffsetRows[1].BText = "0";
        added.OffsetRows[1].CText = "0";
        added.RefreshPreviewNow();

        var result = added.Commit();

        Assert.Equal(EditApplyOutcome.Applied, result.Outcome);
        Assert.Equal(2, entry.Project.Model.Clusters.Length);
        var preserved = entry.Project.Model.Clusters.Single(cluster => cluster.Id == existing.Id);
        Assert.Equal(existing.Name, preserved.Name);
        Assert.Equal(existing.OffsetVectors, preserved.OffsetVectors);
        Assert.Contains(entry.Project.Model.Clusters, cluster => cluster.Id.Value == added.ObjectId);
        Assert.Equal(2, editor.Table.TotalCount);
        Assert.Equal(added.ObjectId, editor.Table.SelectedRow?.ObjectId);
    }

    [Fact]
    public async Task AddWithTwoExistingClustersAppendsAndKeepsBoth()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var source = entry.Project.Model.Clusters.Single();
        var second = source with { Id = ClusterId.New(), Name = "Second existing" };
        var add = entry.Session.EditCoordinator.Apply(
            "Add second cluster",
            (editor, project) => editor.AddCluster(project, second));
        Assert.True(add.Outcome == EditApplyOutcome.Applied, add.Message);
        using var editor = CreateEditor(entry);
        Assert.True(editor.RequestSelection(source.Id.Value));

        editor.AddCommand.Execute(null);
        var added = Assert.IsType<ClusterDetailViewModel>(editor.Detail);
        added.CenterSite = added.CenterSites.Single(option => option.Value == source.CenterSiteId);
        added.AddOffsetCommand.Execute(null);
        added.AddOffsetCommand.Execute(null);
        added.OffsetRows[0].AText = "-0.25";
        added.OffsetRows[0].BText = "0";
        added.OffsetRows[0].CText = "0";
        added.OffsetRows[1].AText = "0.25";
        added.OffsetRows[1].BText = "0";
        added.OffsetRows[1].CText = "0";
        added.RefreshPreviewNow();

        var result = added.Commit();

        Assert.Equal(EditApplyOutcome.Applied, result.Outcome);
        Assert.Equal(3, entry.Project.Model.Clusters.Length);
        Assert.Contains(entry.Project.Model.Clusters, cluster => cluster.Id == source.Id);
        Assert.Contains(entry.Project.Model.Clusters, cluster => cluster.Id == second.Id);
        Assert.Contains(entry.Project.Model.Clusters, cluster => cluster.Id.Value == added.ObjectId);
        Assert.Equal(3, editor.Table.TotalCount);
    }

    [Fact]
    public async Task AddWithZeroExistingClustersCreatesTheFirstCluster()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var empty = entry.Project with { Model = entry.Project.Model with { Clusters = [] } };
        var session = ProjectSession.CreateStandalone(empty, entry.Path, entry.LastWrittenUtc);
        var emptyEntry = new ProjectWorkspaceEntry(session);
        using var editor = CreateEditor(emptyEntry);
        Assert.Equal(0, editor.Table.TotalCount);

        editor.AddCommand.Execute(null);
        var added = Assert.IsType<ClusterDetailViewModel>(editor.Detail);
        var center = entry.Project.Structure.Sites.Single(static site => site.Stability == SiteStability.Unstable);
        added.CenterSite = added.CenterSites.Single(option => option.Value == center.Id);
        added.AddOffsetCommand.Execute(null);
        added.AddOffsetCommand.Execute(null);
        added.OffsetRows[0].AText = "-0.25";
        added.OffsetRows[0].BText = "0";
        added.OffsetRows[0].CText = "0";
        added.OffsetRows[1].AText = "0.25";
        added.OffsetRows[1].BText = "0";
        added.OffsetRows[1].CText = "0";
        added.RefreshPreviewNow();

        var result = added.Commit();

        Assert.Equal(EditApplyOutcome.Applied, result.Outcome);
        Assert.Single(emptyEntry.Project.Model.Clusters);
        Assert.Equal(added.ObjectId, emptyEntry.Project.Model.Clusters[0].Id.Value);
        Assert.Equal(1, editor.Table.TotalCount);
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
        Assert.True(usage.IsNavigable);
        Assert.Equal("groupSets", usage.Property);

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
