// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Dialogs.Requests;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;
using Mocassin.App.ViewModels.Editors.Parameterization;
using Mocassin.App.ViewModels.Projects;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Transitions;
using Mocassin.Core.Units;
using Mocassin.Packages.Parameterization;

namespace Mocassin.App.Tests.Editors.Parameterization;

/// <summary>
/// Acceptance coverage across the ceria parameterization workspace: all value families, stale/rebase report,
/// chiral shared EnergyId editing, bulk/CSV/JSON exchange round trip, and completeness/fill agreement with the
/// Packages summary.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ParameterizationAcceptanceTests
{
    [Fact]
    public async Task CeriaWorkspaceCreatesEditsSiteEnergiesPairGroupAndFrequencyValuesAndUndoesAll()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        using var workspace = ParameterizationTestSupport.Create(entry);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var template = Assert.Single(entry.Project.Parameterizations);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
        var site = entry.Project.Structure.Sites.Single(candidate => candidate.Name == "O");
        var oxygen = entry.Project.Particles.Single(candidate => candidate.Name == "O2-").Id;
        var undo = entry.Session.Document.UndoStack.Length;

        detail.SiteEnergies.SelectSite(site.Id.Value, oxygen, focus: false);
        Assert.True(detail.SiteEnergies.Matrix.Commit(detail.SiteEnergies.Matrix.Matrix.ActiveCell, "0.25").IsSuccess);
        Assert.Equal(undo + 1, entry.Session.Document.UndoStack.Length);
        Assert.Equal(0.25, SiteEnergyTable.Value(workspace.FindTemplate(template.Id), site.Id, oxygen), 10);

        detail.StablePairs.SelectedSet = detail.StablePairs.Sets.First(row => row.Entry.RequiredSlotCount > 0);
        var pairSlots = workspace.Source.GetPairSetSlots(
            entry.Project,
            workspace.Compilation!,
            detail.Template!,
            detail.StablePairs.SelectedSet!.Entry.Kind,
            detail.StablePairs.SelectedSet.Entry.EnergyId).RequiredSlots;
        Assert.True(detail.StablePairs.TrySelectSlot(pairSlots[0].CenterParticleId, pairSlots[0].PartnerParticleId, false));
        Assert.True(detail.StablePairs.Commit(detail.StablePairs.Matrix.ActiveCell, "0.21").IsSuccess);
        Assert.Equal(undo + 2, entry.Session.Document.UndoStack.Length);

        detail.Groups.SelectedRow = detail.Groups.Rows[0];
        detail.Groups.SelectedEnergyText = "0.31";
        detail.Groups.ApplySelectedEnergyCommand.Execute(null);
        Assert.Equal(undo + 3, entry.Session.Document.UndoStack.Length);

        var kmcEntry = await ParameterizationTestSupport.LoadCeriaKmcAsync();
        using var kmcWorkspace = ParameterizationTestSupport.Create(kmcEntry);
        await ParameterizationTestSupport.CompileAsync(kmcWorkspace);
        kmcWorkspace.AddCommand.Execute(null);
        var kmcTemplate = kmcWorkspace.SelectedTemplate!;
        var kmcDetail = ParameterizationTestSupport.RequireDetail(kmcWorkspace, kmcTemplate.Id.Value);
        kmcDetail.Frequencies.SelectedTransition = kmcDetail.Frequencies.Transitions[0];
        var frequencyRow = kmcDetail.Frequencies.Rows[0];
        var kmcUndo = kmcEntry.Session.Document.UndoStack.Length;
        Assert.True(kmcDetail.Frequencies.SetFrequency(frequencyRow, "2.4e13"));
        Assert.Equal(kmcUndo + 1, kmcEntry.Session.Document.UndoStack.Length);
        var updated = kmcWorkspace.FindTemplate(kmcTemplate.Id)!;
        Assert.Contains(
            updated.TransitionRuleSets.SelectMany(static set => set.Rules),
            rule => rule.RuleGeometryId == frequencyRow.Entry.RuleGeometryId && rule.Frequency.Value == 2.4e13);
    }

    [Fact]
    public async Task CeriaStaleSignatureIsVisibleAndRebaseProducesAReport()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var dialogs = new RecordingDialogService
        {
            RebaseHandler = request =>
            {
                var options = new ParameterizationRebaseOptions();
                return new RebaseDialogResult(options, request.Preview(options));
            },
        };
        using var workspace = ParameterizationTestSupport.Create(entry, dialogs: dialogs);
        await ParameterizationTestSupport.CompileAsync(workspace);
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
        var template = Assert.Single(entry.Project.Parameterizations);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
        Assert.True(detail.IsStale);
        Assert.True(detail.HasStaleDiff);
        Assert.Contains("matched", detail.StaleDiffText, StringComparison.Ordinal);

        await workspace.RebaseCommand.ExecuteAsync(null);

        Assert.Single(dialogs.RebaseRequests);
        Assert.True(detail.IsCurrentTemplate);
        Assert.Contains("PRM009", detail.RebaseStatusText, StringComparison.Ordinal);
        Assert.Contains(detail.Completeness.Problems, problem => problem.Code == ParameterizationDiagnosticCodes.RebaseReport);
        Assert.Equal(
            workspace.CompiledModelSignature,
            workspace.FindTemplate(template.Id)!.ModelSignature);
    }

    [Fact]
    public async Task CeriaChiralPairIsEditedOnceThroughTheSharedEnergyId()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "parameterizations", "barium-zirconate-parameters.mocprj");
        using var workspace = ParameterizationTestSupport.Create(entry);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var template = Assert.Single(entry.Project.Parameterizations);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
        var editor = detail.StablePairs;
        editor.SelectedSet = editor.Sets.First(row => row.Entry.IsChiral);
        var slots = workspace.Source.GetPairSetSlots(
            entry.Project,
            workspace.Compilation!,
            detail.Template!,
            editor.SelectedSet!.Entry.Kind,
            editor.SelectedSet.Entry.EnergyId).RequiredSlots;
        var slot = slots.First(candidate => candidate.CenterParticleId != candidate.PartnerParticleId);
        Assert.True(editor.TrySelectSlot(slot.PartnerParticleId, slot.CenterParticleId, focus: false));
        var mirrorCell = editor.Matrix.ActiveCell;
        var undo = entry.Session.Document.UndoStack.Length;

        Assert.True(editor.Commit(mirrorCell, "0.27").IsSuccess);

        Assert.Equal(undo + 1, entry.Session.Document.UndoStack.Length);
        var set = workspace.FindTemplate(template.Id)!.StablePairSets
            .Concat(workspace.FindTemplate(template.Id)!.UnstablePairSets)
            .Single(candidate => candidate.EnergyId == editor.SelectedSet.Entry.EnergyId);
        var forward = set.Entries.Where(candidate =>
            (candidate.CenterParticleId == slot.CenterParticleId && candidate.PartnerParticleId == slot.PartnerParticleId) ||
            (candidate.CenterParticleId == slot.PartnerParticleId && candidate.PartnerParticleId == slot.CenterParticleId)).ToArray();
        var stored = Assert.Single(forward);
        Assert.Equal(0.27, stored.Energy.Value, 10);
        Assert.True(stored.CenterParticleId.Value.CompareTo(stored.PartnerParticleId.Value) <= 0);
        Assert.True(editor.TrySelectSlot(slot.CenterParticleId, slot.PartnerParticleId, focus: false));
        Assert.Equal("0.27", editor.Matrix.GetCell(editor.Matrix.ActiveCell)!.Text);
    }

    [Fact]
    public async Task CeriaBulkFillCsvAndJsonExchangeValidateAndRoundTrip()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var storage = new FakeStorageService();
        using var workspace = ParameterizationTestSupport.Create(entry, storage: storage);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var template = Assert.Single(entry.Project.Parameterizations);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
        var undo = entry.Session.Document.UndoStack.Length;

        await detail.Completeness.FillUnsetDefaultsCommand.ExecuteAsync(null);
        Assert.Equal(undo + 1, entry.Session.Document.UndoStack.Length);
        Assert.Equal(0, detail.Completeness.Report!.Summary!.UnsetValueCount);

        storage.SavePath = "/virtual/pairs.csv";
        await detail.StablePairs.ExportCsvCommand.ExecuteAsync(null);
        var csv = storage.Files[storage.SavePath];
        Assert.StartsWith("kind,energyId,centerSiteId,partnerSiteId,distanceBucketFm,isChiral,centerParticleId,partnerParticleId,energyEv", csv, StringComparison.Ordinal);
        storage.OpenPath = "/virtual/pairs-import.csv";
        storage.Files[storage.OpenPath] = csv;
        var beforeCsvUndo = entry.Session.Document.UndoStack.Length;
        await detail.StablePairs.ImportCsvCommand.ExecuteAsync(null);
        Assert.Equal(beforeCsvUndo, entry.Session.Document.UndoStack.Length);

        storage.SavePath = "/virtual/fragment.mocprj";
        await workspace.ExportJsonCommand.ExecuteAsync(null);
        var fragment = storage.Files[storage.SavePath];
        var destinationProject = entry.Project with { Parameterizations = [] };
        var destination = ParameterizationTestSupport.Standalone(destinationProject);
        using var destinationWorkspace = ParameterizationTestSupport.Create(destination, storage: storage);
        storage.OpenPath = "/virtual/fragment.mocprj";
        var destinationUndo = destination.Session.Document.UndoStack.Length;
        await destinationWorkspace.ImportJsonCommand.ExecuteAsync(null);
        Assert.Equal(destinationUndo + 1, destination.Session.Document.UndoStack.Length);
        var imported = Assert.Single(destination.Project.Parameterizations);
        var current = workspace.FindTemplate(template.Id)!;
        Assert.Equal(current.Id, imported.Id);
        Assert.Equal(current.Name, imported.Name);
        Assert.Equal(current.ModelSignature, imported.ModelSignature);
        Assert.Equal(current.CreatedUtc, imported.CreatedUtc);
        Assert.Equal(current.SiteEnergies.ToArray(), imported.SiteEnergies.ToArray());
        Assert.Equal(
            current.StablePairSets.SelectMany(static set => set.Entries).Select(static entryValue => entryValue.Energy.Value).ToArray(),
            imported.StablePairSets.SelectMany(static set => set.Entries).Select(static entryValue => entryValue.Energy.Value).ToArray());
        Assert.Contains("\"parameterizations\"", fragment, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CeriaCompletenessReportAndFillDefaultsMatchThePackagesSummary()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        using var workspace = ParameterizationTestSupport.Create(entry);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var template = Assert.Single(entry.Project.Parameterizations);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
        var expected = workspace.Source.DescribeSummary(entry.Project, workspace.Compilation!, detail.Template!);
        var report = detail.Completeness.Report!;

        Assert.Equal(expected.RequiredSlotCount, report.Summary!.RequiredSlotCount);
        Assert.Equal(expected.SetValueCount, report.Summary.SetValueCount);
        Assert.Equal(expected.UnsetValueCount, report.Summary.UnsetValueCount);
        Assert.Contains($"{expected.UnsetValueCount} unset of {expected.RequiredSlotCount} required", detail.Completeness.UnsetText, StringComparison.Ordinal);

        await detail.Completeness.FillUnsetDefaultsCommand.ExecuteAsync(null);

        var filledTemplate = workspace.FindTemplate(template.Id)!;
        var filledExpected = workspace.Source.DescribeSummary(entry.Project, workspace.Compilation!, filledTemplate);
        var filledReport = detail.Completeness.Report!;
        Assert.Equal(0, filledExpected.UnsetValueCount);
        Assert.Equal(filledExpected.RequiredSlotCount, filledReport.Summary!.RequiredSlotCount);
        Assert.Equal(filledExpected.SetValueCount, filledReport.Summary.SetValueCount);
        Assert.Equal(filledExpected.UnsetValueCount, filledReport.Summary.UnsetValueCount);
        Assert.Equal(filledExpected.ChiralPairTableCount, filledReport.ChiralPairTableCount);
    }
}
