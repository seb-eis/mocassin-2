// SPDX-License-Identifier: MIT

using System.Globalization;

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors.Matrix;
using Mocassin.App.ViewModels.Editors.Parameterization;
using Mocassin.App.ViewModels.Projects;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Model;
using Mocassin.Core.Units;
using Mocassin.Packages.Parameterization;

namespace Mocassin.App.Tests.Editors.Parameterization;

/// <summary>
/// Pins the stable/unstable pair-energy editors: grouping/filters, required-slot matrix edits, chiral shared
/// orientation and conflicts, bulk/TSV one-undo semantics, explicit-column CSV, and non-Current gating.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ParameterizationPairEnergyEditorTests
{
    [Fact]
    public async Task PairSetsGroupByCenterPartnerDistanceAndFilterBySiteDistanceUnsetAndNonZero()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        using var workspace = ParameterizationTestSupport.Create(entry);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var template = Assert.Single(entry.Project.Parameterizations);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
        var editor = detail.StablePairs;

        Assert.NotEmpty(editor.Sets);
        var first = editor.Sets[0];
        Assert.False(string.IsNullOrWhiteSpace(first.CenterSiteName));
        Assert.False(string.IsNullOrWhiteSpace(first.PartnerSiteName));
        Assert.Contains("Å", first.DistanceText, StringComparison.Ordinal);
        Assert.True(editor.SiteFilters.Count > 1);
        Assert.True(editor.DistanceFilters.Count > 1);
        var siteId = first.Entry.CenterSiteId;
        var siteFilter = editor.SiteFilters.Single(option => option.SiteId == siteId);
        editor.SelectedSiteFilter = siteFilter;
        Assert.All(editor.Sets, row => Assert.True(row.Entry.CenterSiteId == siteId || row.Entry.PartnerSiteId == siteId));
        editor.SelectedSiteFilter = editor.SiteFilters[0];

        var distance = first.Entry.DistanceBucketFm;
        editor.SelectedDistanceFilter = editor.DistanceFilters.Single(option => option.BucketFm == distance);
        Assert.All(editor.Sets, row => Assert.Equal(distance, row.Entry.DistanceBucketFm));
        editor.SelectedDistanceFilter = editor.DistanceFilters[0];

        editor.ValueFilter = ParameterizationValueFilter.Unset;
        Assert.All(editor.Sets, row => Assert.True(row.Entry.HasUnsetSlots));
        editor.ValueFilter = ParameterizationValueFilter.NonZero;
        Assert.All(editor.Sets, row => Assert.True(row.Entry.NonZeroCount > 0));
        editor.ValueFilter = ParameterizationValueFilter.All;
        Assert.NotEmpty(editor.Sets);
    }

    [Fact]
    public async Task ParticleMatrixShowsOnlyRequiredSlotsAndCommitsOneUndoPerCell()
    {
        var (entry, workspace, detail) = await CreateCompiledCeriaAsync();
        var editor = detail.StablePairs;
        editor.SelectedSet = editor.Sets.First(row => row.Entry.RequiredSlotCount > 0);
        var slots = workspace.Source.GetPairSetSlots(
            entry.Project,
            workspace.Compilation!,
            detail.Template!,
            editor.SelectedSet!.Entry.Kind,
            editor.SelectedSet.Entry.EnergyId);
        var slot = slots.RequiredSlots[0];
        Assert.True(editor.TrySelectSlot(slot.CenterParticleId, slot.PartnerParticleId, focus: false));
        var undo = entry.Session.Document.UndoStack.Length;

        var result = editor.Commit(editor.Matrix.ActiveCell, "0.27");

        Assert.True(result.IsSuccess);
        Assert.True(result.HasChange);
        Assert.Equal(undo + 1, entry.Session.Document.UndoStack.Length);
        var updated = workspace.FindTemplate(detail.Template!.Id)!;
        var entryValue = updated.StablePairSets.Concat(updated.UnstablePairSets)
            .Single(set => set.EnergyId == editor.SelectedSet.Entry.EnergyId)
            .Entries.Single(candidate =>
                candidate.CenterParticleId == slot.CenterParticleId &&
                candidate.PartnerParticleId == slot.PartnerParticleId);
        Assert.Equal(0.27, entryValue.Energy.Value, 10);
        Assert.True(editor.Matrix.GetCell(editor.Matrix.ActiveCell)!.IsExplicit);
        Assert.Equal(0, editor.Matrix.Rows.Count(row => row.Cells.Any(static cell => cell.IsEditable && cell.State == MatrixCellState.Normal && cell.Text == "—")));
    }

    [Fact]
    public async Task ChiralMirrorCellsShareOneEntryAndShowPartnerDescriptor()
    {
        var entry = await ParameterizationTestSupport.LoadChiralParametersAsync();
        using var workspace = ParameterizationTestSupport.Create(entry);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var template = Assert.Single(entry.Project.Parameterizations);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
        var editor = detail.StablePairs;
        editor.SelectedSet = editor.Sets.First(row => row.Entry.IsChiral);
        Assert.Contains("Chiral shared pair", editor.SelectedChiralPartnerText, StringComparison.Ordinal);
        var slots = workspace.Source.GetPairSetSlots(
            entry.Project,
            workspace.Compilation!,
            detail.Template!,
            editor.SelectedSet!.Entry.Kind,
            editor.SelectedSet.Entry.EnergyId).RequiredSlots;
        var slot = slots.First(candidate => candidate.CenterParticleId != candidate.PartnerParticleId);
        Assert.True(editor.TrySelectSlot(slot.CenterParticleId, slot.PartnerParticleId, focus: false));
        var forwardCell = editor.Matrix.ActiveCell;
        var forwardValue = editor.Matrix.GetCell(forwardCell)!.Text;
        Assert.True(editor.TrySelectSlot(slot.PartnerParticleId, slot.CenterParticleId, focus: false));
        var mirrorCell = editor.Matrix.ActiveCell;
        Assert.Equal(forwardCell.Column, mirrorCell.Row);
        Assert.Equal(forwardCell.Row, mirrorCell.Column);
        Assert.Equal(forwardValue, editor.Matrix.GetCell(mirrorCell)!.Text);
        var undo = entry.Session.Document.UndoStack.Length;

        Assert.True(editor.Commit(mirrorCell, "0.33").IsSuccess);

        Assert.Equal(undo + 1, entry.Session.Document.UndoStack.Length);
        var set = workspace.FindTemplate(detail.Template!.Id)!.StablePairSets
            .Concat(workspace.FindTemplate(detail.Template.Id)!.UnstablePairSets)
            .Single(candidate => candidate.EnergyId == editor.SelectedSet.Entry.EnergyId);
        var low = slot.CenterParticleId.Value.CompareTo(slot.PartnerParticleId.Value) <= 0
            ? slot.CenterParticleId
            : slot.PartnerParticleId;
        var high = low == slot.CenterParticleId ? slot.PartnerParticleId : slot.CenterParticleId;
        var entries = set.Entries.Where(candidate =>
            (candidate.CenterParticleId == low && candidate.PartnerParticleId == high) ||
            (candidate.CenterParticleId == high && candidate.PartnerParticleId == low)).ToArray();
        var stored = Assert.Single(entries);
        Assert.Equal(0.33, stored.Energy.Value, 10);
        Assert.True(stored.CenterParticleId.Value.CompareTo(stored.PartnerParticleId.Value) <= 0);
        Assert.True(editor.TrySelectSlot(slot.CenterParticleId, slot.PartnerParticleId, focus: false));
        Assert.Equal("0.33", editor.Matrix.GetCell(editor.Matrix.ActiveCell)!.Text);
    }

    [Fact]
    public async Task InvalidSymmetricConflictIsReportedAndBlocksEditing()
    {
        var entry = await ParameterizationTestSupport.LoadChiralParametersAsync();
        var template = Assert.Single(entry.Project.Parameterizations);
        var chiralIndex = -1;
        for (var index = 0; index < template.StablePairSets.Length; index++)
        {
            if (template.StablePairSets[index].IsChiral)
            {
                chiralIndex = index;
                break;
            }
        }

        Assert.True(chiralIndex >= 0);
        var chiral = template.StablePairSets[chiralIndex];
        var particles = entry.Project.Particles
            .Where(candidate => candidate.Id != Mocassin.Core.Ids.ParticleId.Void)
            .ToArray();
        var conflicting = chiral with
        {
            Entries =
            [
                new PairEnergyEntry(particles[0].Id, particles[1].Id, new EnergyEv(0.11)),
                new PairEnergyEntry(particles[1].Id, particles[0].Id, new EnergyEv(0.22)),
            ],
        };
        var sets = template.StablePairSets.ToBuilder();
        sets[chiralIndex] = conflicting;
        var invalid = template with { StablePairSets = sets.ToImmutable() };
        var project = entry.Project with { Parameterizations = [invalid] };
        using var workspace = ParameterizationTestSupport.Create(
            ParameterizationTestSupport.Standalone(project));
        await ParameterizationTestSupport.CompileAsync(workspace);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, invalid.Id.Value);

        Assert.True(detail.IsIncompatible);
        Assert.Contains(detail.Completeness.Problems,
            problem => problem.Code == ParameterizationDiagnosticCodes.InvalidKey);
        Assert.False(detail.StablePairs.CanEditCurrent);
        Assert.False(detail.StablePairs.SetAllZeroCommand.CanExecute(null));
    }

    [Fact]
    public async Task SetAllZeroRowColumnClearCopyPasteAreAllOrNothingOneUndoEach()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var clipboard = new RecordingClipboardService();
        using var workspace = ParameterizationTestSupport.Create(entry, clipboard: clipboard);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var template = Assert.Single(entry.Project.Parameterizations);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
        var editor = detail.StablePairs;
        editor.SelectedSet = editor.Sets.First(row => row.Entry.RequiredSlotCount > 0);
        var slots = workspace.Source.GetPairSetSlots(
            entry.Project,
            workspace.Compilation!,
            detail.Template!,
            editor.SelectedSet!.Entry.Kind,
            editor.SelectedSet.Entry.EnergyId).RequiredSlots;
        var undo = entry.Session.Document.UndoStack.Length;

        await editor.SetAllZeroCommand.ExecuteAsync(null);
        Assert.Equal(undo + 1, entry.Session.Document.UndoStack.Length);
        var updated = workspace.FindTemplate(detail.Template!.Id)!;
        var set = updated.StablePairSets.Concat(updated.UnstablePairSets).Single(candidate => candidate.EnergyId == editor.SelectedSet.Entry.EnergyId);
        Assert.Equal(slots.Length, set.Entries.Length);
        Assert.All(set.Entries, entryValue => Assert.Equal(0.0, entryValue.Energy.Value));

        await editor.ClearEntriesCommand.ExecuteAsync(null);
        Assert.Equal(undo + 2, entry.Session.Document.UndoStack.Length);
        Assert.Empty(workspace.FindTemplate(detail.Template.Id)!.StablePairSets
            .Concat(workspace.FindTemplate(detail.Template.Id)!.UnstablePairSets)
            .Single(candidate => candidate.EnergyId == editor.SelectedSet.Entry.EnergyId).Entries);

        Assert.True(editor.TrySelectSlot(slots[0].CenterParticleId, slots[0].PartnerParticleId, focus: false));
        Assert.True(editor.Commit(editor.Matrix.ActiveCell, "0.12").IsSuccess);
        Assert.Equal(undo + 3, entry.Session.Document.UndoStack.Length);
        var beforeRow = workspace.FindTemplate(detail.Template.Id)!.StablePairSets
            .Concat(workspace.FindTemplate(detail.Template.Id)!.UnstablePairSets)
            .Single(candidate => candidate.EnergyId == editor.SelectedSet.Entry.EnergyId).Entries.Length;
        editor.ClearRowCommand.Execute(null);
        Assert.Equal(undo + 4, entry.Session.Document.UndoStack.Length);
        Assert.True(workspace.FindTemplate(detail.Template.Id)!.StablePairSets
            .Concat(workspace.FindTemplate(detail.Template.Id)!.UnstablePairSets)
            .Single(candidate => candidate.EnergyId == editor.SelectedSet.Entry.EnergyId).Entries.Length <= beforeRow);

        await editor.CopyCommand.ExecuteAsync(null);
        Assert.False(string.IsNullOrWhiteSpace(clipboard.Text));
        clipboard.Text = "not-a-number";
        var beforeInvalidPasteUndo = entry.Session.Document.UndoStack.Length;
        await editor.PasteCommand.ExecuteAsync(null);
        Assert.Equal(beforeInvalidPasteUndo, entry.Session.Document.UndoStack.Length);
        Assert.NotNull(editor.StatusMessage);
    }

    [Fact]
    public async Task PairCsvRoundTripsExplicitColumnsAndRejectsInvalidRows()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var storage = new FakeStorageService();
        using var workspace = ParameterizationTestSupport.Create(entry, storage: storage);
        await ParameterizationTestSupport.CompileAsync(workspace);
        await ParameterizationTestSupport.AddAsync(workspace);
        var template = workspace.SelectedTemplate!;
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
        var editor = detail.StablePairs;
        editor.SelectedSet = editor.Sets.First(row => row.Entry.RequiredSlotCount > 0);
        var slots = workspace.Source.GetPairSetSlots(
            entry.Project,
            workspace.Compilation!,
            detail.Template!,
            editor.SelectedSet!.Entry.Kind,
            editor.SelectedSet.Entry.EnergyId).RequiredSlots;
        Assert.True(editor.TrySelectSlot(slots[0].CenterParticleId, slots[0].PartnerParticleId, focus: false));
        Assert.True(editor.Commit(editor.Matrix.ActiveCell, "0.19").IsSuccess);
        storage.SavePath = "/virtual/pairs.csv";
        await editor.ExportCsvCommand.ExecuteAsync(null);
        var csv = storage.Files[storage.SavePath];
        Assert.StartsWith(
            "kind,energyId,centerSiteId,partnerSiteId,distanceBucketFm,isChiral,centerParticleId,partnerParticleId,energyEv",
            csv,
            StringComparison.Ordinal);
        var beforePairs = workspace.FindTemplate(template.Id)!.StablePairSets.SelectMany(static set => set.Entries).ToArray();
        var beforeGroups = workspace.FindTemplate(template.Id)!.GroupSets.SelectMany(static set => set.Entries).ToArray();

        storage.OpenPath = "/virtual/bad-pairs.csv";
        storage.Files[storage.OpenPath] = csv + "\nstable,bad-id,not-guid,not-guid,0,false,not-guid,not-guid,0.2\n";
        await editor.ImportCsvCommand.ExecuteAsync(null);
        Assert.NotNull(editor.StatusMessage);
        Assert.Equal(beforePairs.ToArray(), workspace.FindTemplate(template.Id)!.StablePairSets.SelectMany(static set => set.Entries).ToArray());

        storage.OpenPath = "/virtual/good-pairs.csv";
        storage.Files[storage.OpenPath] = csv.Replace(",0.19\n", ",0.29\n", StringComparison.Ordinal);
        var undo = entry.Session.Document.UndoStack.Length;
        await editor.ImportCsvCommand.ExecuteAsync(null);
        Assert.Equal(undo + 1, entry.Session.Document.UndoStack.Length);
        Assert.Equal(beforeGroups.ToArray(), workspace.FindTemplate(template.Id)!.GroupSets.SelectMany(static set => set.Entries).ToArray());
    }

    [Fact]
    public async Task PairCsvNormalizesStableAndChiralOrientations()
    {
        var ceria = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        using (var workspace = ParameterizationTestSupport.Create(ceria))
        {
            await ParameterizationTestSupport.CompileAsync(workspace);
            var template = Assert.Single(ceria.Project.Parameterizations);
            var descriptor = workspace.Source.DescribePairSets(ceria.Project, workspace.Compilation!, template)
                .First(static entry =>
                    entry.Kind == ParameterizationValueKind.StablePair &&
                    !entry.IsChiral &&
                    entry.RequiredSlotCount > 0);
            var slot = workspace.Source.GetPairSetSlots(
                    ceria.Project,
                    workspace.Compilation!,
                    template,
                    descriptor.Kind,
                    descriptor.EnergyId).RequiredSlots
                .First(static candidate => candidate.CenterParticleId != candidate.PartnerParticleId);
            var header = "kind,energyId,centerSiteId,partnerSiteId,distanceBucketFm,isChiral,centerParticleId,partnerParticleId,energyEv";
            var row = string.Join(
                ',',
                "stable",
                descriptor.EnergyId,
                descriptor.CenterSiteId.Value.ToString("D", CultureInfo.InvariantCulture),
                descriptor.PartnerSiteId.Value.ToString("D", CultureInfo.InvariantCulture),
                descriptor.DistanceBucketFm.ToString(CultureInfo.InvariantCulture),
                "false",
                slot.PartnerParticleId.Value.ToString("D", CultureInfo.InvariantCulture),
                slot.CenterParticleId.Value.ToString("D", CultureInfo.InvariantCulture),
                "0.2");
            var parsed = ParameterizationValueCsv.ParsePairs(
                header + "\n" + row + "\n",
                ceria.Project,
                workspace.Compilation!,
                template,
                workspace.Source);
            Assert.True(parsed.IsSuccess, parsed.Error);
            var updated = parsed.Apply(template);
            var set = updated.StablePairSets.Single(candidate => candidate.EnergyId == descriptor.EnergyId);
            var entry = Assert.Single(set.Entries.Where(candidate =>
                (candidate.CenterParticleId == slot.CenterParticleId && candidate.PartnerParticleId == slot.PartnerParticleId) ||
                (candidate.CenterParticleId == slot.PartnerParticleId && candidate.PartnerParticleId == slot.CenterParticleId)));
            Assert.True(entry.CenterParticleId.Value.CompareTo(entry.PartnerParticleId.Value) <= 0);
            Assert.Equal(0.2, entry.Energy.Value, 10);
        }

        var chiralEntry = await ParameterizationTestSupport.LoadChiralParametersAsync();
        using (var workspace = ParameterizationTestSupport.Create(chiralEntry))
        {
            await ParameterizationTestSupport.CompileAsync(workspace);
            var template = Assert.Single(chiralEntry.Project.Parameterizations);
            var descriptor = workspace.Source.DescribePairSets(chiralEntry.Project, workspace.Compilation!, template)
                .First(static entry => entry.IsChiral && entry.RequiredSlotCount > 0);
            var slot = workspace.Source.GetPairSetSlots(
                    chiralEntry.Project,
                    workspace.Compilation!,
                    template,
                    descriptor.Kind,
                    descriptor.EnergyId).RequiredSlots
                .First(static candidate => candidate.CenterParticleId != candidate.PartnerParticleId);
            var header = "kind,energyId,centerSiteId,partnerSiteId,distanceBucketFm,isChiral,centerParticleId,partnerParticleId,energyEv";
            var kind = descriptor.Kind == ParameterizationValueKind.StablePair ? "stable" : "unstable";
            var row = string.Join(
                ',',
                kind,
                descriptor.EnergyId,
                descriptor.CenterSiteId.Value.ToString("D", CultureInfo.InvariantCulture),
                descriptor.PartnerSiteId.Value.ToString("D", CultureInfo.InvariantCulture),
                descriptor.DistanceBucketFm.ToString(CultureInfo.InvariantCulture),
                "true",
                slot.PartnerParticleId.Value.ToString("D", CultureInfo.InvariantCulture),
                slot.CenterParticleId.Value.ToString("D", CultureInfo.InvariantCulture),
                "0.27");
            var parsed = ParameterizationValueCsv.ParsePairs(
                header + "\n" + row + "\n",
                chiralEntry.Project,
                workspace.Compilation!,
                template,
                workspace.Source);
            Assert.True(parsed.IsSuccess, parsed.Error);
            var updated = parsed.Apply(template);
            var set = updated.StablePairSets.Concat(updated.UnstablePairSets)
                .Single(candidate => candidate.EnergyId == descriptor.EnergyId);
            var entry = Assert.Single(set.Entries.Where(candidate =>
                (candidate.CenterParticleId == slot.CenterParticleId && candidate.PartnerParticleId == slot.PartnerParticleId) ||
                (candidate.CenterParticleId == slot.PartnerParticleId && candidate.PartnerParticleId == slot.CenterParticleId)));
            Assert.Equal(slot.CenterParticleId, entry.CenterParticleId);
            Assert.Equal(slot.PartnerParticleId, entry.PartnerParticleId);
            Assert.True(entry.CenterParticleId.Value.CompareTo(entry.PartnerParticleId.Value) <= 0);
            Assert.Equal(0.27, entry.Energy.Value, 10);
        }
    }

    [Fact]
    public async Task PairEditorsAreGatedWhenTemplateIsNotCurrent()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        using var workspace = ParameterizationTestSupport.Create(entry);
        var template = Assert.Single(entry.Project.Parameterizations);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
        Assert.False(detail.IsCurrentTemplate);
        Assert.False(detail.StablePairs.CanEditCurrent);
        Assert.False(detail.UnstablePairs.CanEditCurrent);
        Assert.False(detail.StablePairs.SetAllZeroCommand.CanExecute(null));

        await ParameterizationTestSupport.CompileAsync(workspace);
        Assert.True(detail.StablePairs.CanEditCurrent);
        Assert.True(detail.UnstablePairs.CanEditCurrent);

        var cell = entry.Project.Model.Structure.Cell;
        entry.Session.EditCoordinator.Apply(
            "Change model",
            (editor, project) => editor.SetCellParameters(
                project,
                cell with
                {
                    A = new LengthAngstrom(cell.A.Value + 0.05),
                    B = new LengthAngstrom(cell.B.Value + 0.05),
                    C = new LengthAngstrom(cell.C.Value + 0.05),
                }));
        await ParameterizationTestSupport.CompileAsync(workspace);
        Assert.True(detail.IsStale);
        Assert.False(detail.StablePairs.CanEditCurrent);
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
