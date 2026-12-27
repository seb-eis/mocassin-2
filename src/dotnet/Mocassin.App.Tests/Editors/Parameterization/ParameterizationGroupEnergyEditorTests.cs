// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors.Parameterization;
using Mocassin.App.ViewModels.Projects;
using Mocassin.Core.Ids;
using Mocassin.Packages.Parameterization;

namespace Mocassin.App.Tests.Editors.Parameterization;

/// <summary>
/// Pins the group-energy editor: cluster/center grouping, canonical occupation rows with equivalent counts,
/// 50-row paging and row selection, filters/bulk one-undo semantics, and explicit-column CSV exchange.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ParameterizationGroupEnergyEditorTests
{
    [Fact]
    public async Task GroupsListByClusterAndCenterWithOccupationsAndEquivalentConfigCounts()
    {
        var (entry, workspace, detail) = await CreateCompiledCeriaAsync();
        _ = workspace;
        var editor = detail.Groups;

        Assert.NotEmpty(editor.Groups);
        Assert.All(editor.Groups, row =>
        {
            Assert.False(string.IsNullOrWhiteSpace(row.ClusterName));
            Assert.False(string.IsNullOrWhiteSpace(row.CenterSiteName));
            Assert.Contains("/", row.SlotText, StringComparison.Ordinal);
        });
        Assert.NotNull(editor.SelectedGroup);
        Assert.NotEmpty(editor.Rows);
        Assert.All(editor.Rows, row =>
        {
            Assert.False(string.IsNullOrWhiteSpace(row.OccupationText));
            Assert.True(row.EquivalentCount > 0);
        });
        Assert.NotNull(editor.SelectedRow);
        Assert.True(editor.SiteFilters.Count > 1);
    }

    [Fact]
    public async Task GroupTablePagesLargeOccupationSetsAndPreservesRowSelection()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var template = Assert.Single(entry.Project.Parameterizations);
        var cluster = entry.Project.Model.Clusters[0];
        var site = entry.Project.Structure.Sites[0];
        var p1 = entry.Project.Particles.First(candidate => candidate.Id != ParticleId.Void).Id;
        var p2 = entry.Project.Particles.Skip(1).First(candidate => candidate.Id != ParticleId.Void).Id;
        const int total = 120;
        var source = new ParameterizationTestSupport.ConfigurableWorkspaceSource();
        source.DescribeGroupSetsHandler = (_, _, _) =>
        [
            new ParameterizationGroupSetCatalogEntry(
                new string('a', 64),
                cluster.Id,
                site.Id,
                total,
                0,
                0,
                true),
        ];
        source.GetGroupSetSlotsHandler = (_, _, _, _, offset, count) =>
        {
            var start = Math.Clamp(offset, 0, total);
            var length = Math.Max(0, Math.Min(count, total - start));
            var slots = ImmutableArray.CreateBuilder<ParameterizationGroupSlot>(length);
            for (var index = start; index < start + length; index++)
            {
                var ids = ImmutableArray.Create(
                    ParticleId.Create(Guid.Parse($"00000000-0000-0000-0000-{index + 1:D12}")),
                    p2);
                slots.Add(new ParameterizationGroupSlot(ids, 1 + (index % 3), index * 0.01, index % 2 == 0));
            }

            return new ParameterizationGroupSlotPage(start, total, slots.ToImmutable());
        };
        using var workspace = ParameterizationTestSupport.Create(entry, source);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
        var editor = detail.Groups;

        Assert.Equal(GroupEnergyEditorViewModel.PageSize, editor.Rows.Count);
        Assert.Equal(3, editor.PageCount);
        Assert.Equal("1–50 of 120", editor.PageText);
        editor.SelectedRow = editor.Rows[10];
        var selectedIds = editor.SelectedRow!.OccupationParticleIds;

        editor.NextPageCommand.Execute(null);

        Assert.Equal(1, editor.PageIndex);
        Assert.Equal(50, editor.Rows.Count);
        Assert.Equal("51–100 of 120", editor.PageText);
        editor.NextPageCommand.Execute(null);
        Assert.Equal(20, editor.Rows.Count);
        Assert.Equal("101–120 of 120", editor.PageText);
        editor.PreviousPageCommand.Execute(null);
        Assert.Equal(1, editor.PageIndex);

        editor.SelectedRow = editor.Rows[7];
        var preserved = editor.SelectedRow!.OccupationParticleIds;
        detail.Groups.Refresh();
        Assert.NotNull(editor.SelectedRow);
        Assert.Equal(preserved, editor.SelectedRow!.OccupationParticleIds);
        Assert.NotEqual(selectedIds, editor.SelectedRow.OccupationParticleIds);
        Assert.True(editor.PreviousPageCommand.CanExecute(null));
    }

    [Fact]
    public async Task FiltersBySiteUnsetAndNonZeroAndBulkFillClearUndoOnce()
    {
        var (entry, workspace, detail) = await CreateCompiledCeriaAsync();
        var editor = detail.Groups;
        var undo = entry.Session.Document.UndoStack.Length;
        var firstGroup = editor.SelectedGroup!;
        var row = editor.Rows[0];

        editor.SelectedRow = row;
        editor.SelectedEnergyText = "0.22";
        editor.ApplySelectedEnergyCommand.Execute(null);
        Assert.Equal(undo + 1, entry.Session.Document.UndoStack.Length);
        var updated = workspace.FindTemplate(detail.Template!.Id)!;
        var set = updated.GroupSets.Single(candidate => candidate.ClusterEnergyId == firstGroup.Entry.ClusterEnergyId);
        Assert.Contains(set.Entries, candidate =>
            candidate.OccupationParticleIds.SequenceEqual(row.OccupationParticleIds) &&
            candidate.Energy.Value == 0.22);

        editor.ValueFilter = ParameterizationValueFilter.NonZero;
        Assert.All(editor.Groups, group => Assert.True(group.Entry.NonZeroCount > 0));
        editor.ValueFilter = ParameterizationValueFilter.Unset;
        Assert.All(editor.Groups, group => Assert.True(group.Entry.HasUnsetSlots));
        editor.ValueFilter = ParameterizationValueFilter.All;
        editor.SelectedSiteFilter = editor.SiteFilters.Single(option =>
            option.SiteId == entry.Project.Model.Clusters[0].CenterSiteId);
        Assert.All(editor.Groups, group => Assert.Equal(entry.Project.Model.Clusters[0].CenterSiteId, group.Entry.CenterSiteId));
        editor.SelectedSiteFilter = editor.SiteFilters[0];

        await editor.SetFilteredZeroCommand.ExecuteAsync(null);
        Assert.Equal(undo + 2, entry.Session.Document.UndoStack.Length);
        var zeroed = workspace.FindTemplate(detail.Template.Id)!.GroupSets
            .Single(candidate => candidate.ClusterEnergyId == firstGroup.Entry.ClusterEnergyId);
        Assert.Equal(firstGroup.Entry.OccupationCount, zeroed.Entries.Length);
        Assert.All(zeroed.Entries, entryValue => Assert.Equal(0.0, entryValue.Energy.Value));

        await editor.ClearEntriesCommand.ExecuteAsync(null);
        Assert.Equal(undo + 3, entry.Session.Document.UndoStack.Length);
        Assert.Empty(workspace.FindTemplate(detail.Template.Id)!.GroupSets
            .Single(candidate => candidate.ClusterEnergyId == firstGroup.Entry.ClusterEnergyId).Entries);
    }

    [Fact]
    public async Task GroupBulkActionsRespectFilterAndSelectedRowScope()
    {
        var (entry, workspace, detail) = await CreateCompiledCeriaAsync();
        var editor = detail.Groups;
        var clusterEnergyId = editor.SelectedGroup!.Entry.ClusterEnergyId;
        var row0 = editor.Rows[0];
        var row1 = editor.Rows[1];

        editor.SelectedRow = row0;
        editor.SelectedEnergyText = "0";
        editor.ApplySelectedEnergyCommand.Execute(null);
        editor.SelectedRow = row1;
        editor.SelectedEnergyText = "0.2";
        editor.ApplySelectedEnergyCommand.Execute(null);
        var set = workspace.FindTemplate(detail.Template!.Id)!.GroupSets
            .Single(candidate => candidate.ClusterEnergyId == clusterEnergyId);
        Assert.Equal(2, set.Entries.Length);

        editor.ValueFilter = ParameterizationValueFilter.NonZero;
        await editor.ClearEntriesCommand.ExecuteAsync(null);
        set = workspace.FindTemplate(detail.Template.Id)!.GroupSets
            .Single(candidate => candidate.ClusterEnergyId == clusterEnergyId);
        var remaining = Assert.Single(set.Entries);
        Assert.Equal(row0.OccupationParticleIds.ToArray(), remaining.OccupationParticleIds.ToArray());
        Assert.Equal(0.0, remaining.Energy.Value);

        editor.ValueFilter = ParameterizationValueFilter.All;
        editor.SelectedRow = editor.Rows[0];
        editor.BulkValueText = "0.77";
        await editor.PasteValueCommand.ExecuteAsync(null);
        set = workspace.FindTemplate(detail.Template.Id)!.GroupSets
            .Single(candidate => candidate.ClusterEnergyId == clusterEnergyId);
        var pasted = Assert.Single(set.Entries);
        Assert.Equal(editor.Rows[0].OccupationParticleIds.ToArray(), pasted.OccupationParticleIds.ToArray());
        Assert.Equal(0.77, pasted.Energy.Value, 10);

        editor.ValueFilter = ParameterizationValueFilter.NonZero;
        editor.SelectedRow = editor.Rows[0];
        var selectedZero = editor.Rows[0].OccupationParticleIds;
        var selectedZeroPartner = editor.Rows[1].OccupationParticleIds;
        editor.SelectedRows.Add(editor.Rows[1]);
        await editor.SetFilteredZeroCommand.ExecuteAsync(null);
        set = workspace.FindTemplate(detail.Template.Id)!.GroupSets
            .Single(candidate => candidate.ClusterEnergyId == clusterEnergyId);
        Assert.Equal(2, set.Entries.Length);
        Assert.All(set.Entries, entryValue => Assert.Equal(0.0, entryValue.Energy.Value));
        Assert.Contains(set.Entries, entryValue => entryValue.OccupationParticleIds.SequenceEqual(selectedZero));
        Assert.Contains(set.Entries, entryValue => entryValue.OccupationParticleIds.SequenceEqual(selectedZeroPartner));
    }

    [Fact]
    public async Task GroupCsvRoundTripsExplicitColumnsAndRejectsBadTupleOrEnergy()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var storage = new FakeStorageService();
        using var workspace = ParameterizationTestSupport.Create(entry, storage: storage);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var template = Assert.Single(entry.Project.Parameterizations);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
        var editor = detail.Groups;
        var row = editor.Rows[0];
        editor.SelectedRow = row;
        editor.SelectedEnergyText = "0.24";
        editor.ApplySelectedEnergyCommand.Execute(null);
        storage.SavePath = "/virtual/groups.csv";
        await editor.ExportCsvCommand.ExecuteAsync(null);
        var csv = storage.Files[storage.SavePath];
        Assert.StartsWith(
            "clusterEnergyId,clusterId,centerSiteId,occupationParticleIds,energyEv",
            csv,
            StringComparison.Ordinal);
        var beforePairs = workspace.FindTemplate(template.Id)!.StablePairSets.ToArray();
        var beforeSite = workspace.FindTemplate(template.Id)!.SiteEnergies.ToArray();

        storage.OpenPath = "/virtual/bad-groups.csv";
        var lines = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();
        var bad = lines[0] + "\n" + lines[1].Split(',').Select((field, index) => index == 4 ? "101" : field).Aggregate((a, b) => a + "," + b) + "\n";
        storage.Files[storage.OpenPath] = bad;
        await editor.ImportCsvCommand.ExecuteAsync(null);
        Assert.NotNull(editor.StatusMessage);
        var badTuple = lines[0] + "\n" + string.Join(',', lines[1].Split(',').Select((field, index) => index == 3 ? "not-a-guid" : field)) + "\n";
        storage.Files[storage.OpenPath] = badTuple;
        await editor.ImportCsvCommand.ExecuteAsync(null);
        Assert.NotNull(editor.StatusMessage);

        storage.OpenPath = "/virtual/good-groups.csv";
        storage.Files[storage.OpenPath] = csv.Replace(",0.24\n", ",0.34\n", StringComparison.Ordinal);
        var undo = entry.Session.Document.UndoStack.Length;
        await editor.ImportCsvCommand.ExecuteAsync(null);
        Assert.Equal(undo + 1, entry.Session.Document.UndoStack.Length);
        Assert.Equal(beforePairs, workspace.FindTemplate(template.Id)!.StablePairSets.ToArray());
        Assert.Equal(beforeSite, workspace.FindTemplate(template.Id)!.SiteEnergies.ToArray());
    }

    private static async Task<(
        ProjectWorkspaceEntry Entry,
        ParameterizationWorkspaceEditorViewModel Workspace,
        ParameterizationTemplateDetailViewModel Detail)> CreateCompiledCeriaAsync()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var workspace = ParameterizationTestSupport.Create(entry);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var template = Assert.Single(entry.Project.Parameterizations);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
        return (entry, workspace, detail);
    }
}
