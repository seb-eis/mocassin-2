// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Parameterization;
using Mocassin.App.ViewModels.Projects;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Energy;
using Mocassin.Core.Project;
using Mocassin.Core.Units;
using Mocassin.Packages.Projects;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.Tests.Editors.Parameterization;

/// <summary>
/// Pins the structural-error recovery contract: workspace gates agree with Core whole-project validation,
/// Delete remains the final-candidate recovery path, build-referenced templates stay unrepairable, malformed
/// signatures stay template-read-only, export refuses invalid templates, and null template elements never crash
/// the usage index.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ParameterizationWorkspaceRecoveryTests
{
    [Fact]
    public async Task AddDuplicateRenameImportAndSiteEnergyEditAreRejectedWhileStructuralErrorExistsAgreeingWithCore()
    {
        var (entry, original, _) = await CreateRecoveryAsync();
        using var workspace = ParameterizationTestSupport.Create(entry);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        Assert.True(workspace.HasStructuralProjectErrors);
        Assert.False(workspace.AddCommand.CanExecute(null));
        workspace.AddCommand.Execute(null);
        Assert.Equal(2, entry.Project.Parameterizations.Length);
        Assert.Equal(undoDepth, entry.Session.Document.UndoStack.Length);

        var detail = ParameterizationTestSupport.RequireDetail(workspace, original.Id.Value);
        Assert.False(workspace.DuplicateCommand.CanExecute(null));
        workspace.DuplicateCommand.Execute(null);
        Assert.Equal(2, entry.Project.Parameterizations.Length);

        Assert.False(detail.CanRenameTemplate);
        detail.EditNameText = "Renamed while invalid";
        var rename = detail.Commit();
        Assert.Equal(EditApplyOutcome.Rejected, rename.Outcome);
        Assert.Equal(undoDepth, entry.Session.Document.UndoStack.Length);
        var coreRename = new ProjectEditor().UpdateParameterizationTemplate(
            entry.Project,
            original with { Name = "Renamed while invalid" });
        Assert.False(coreRename.IsSuccess);

        Assert.False(workspace.ImportJsonCommand.CanExecute(null));

        var site = entry.Project.Structure.Sites.Single(candidate => candidate.Name == "O");
        var oxygen = entry.Project.Particles.Single(candidate => candidate.Name == "O2-").Id;
        detail.SiteEnergies.SelectSite(site.Id.Value, oxygen, focus: false);
        Assert.False(detail.SiteEnergies.Matrix.CanBulkEdit);
        var cell = detail.SiteEnergies.Matrix.Matrix.ActiveCell;
        var commit = detail.SiteEnergies.Matrix.Commit(cell, "0.4");
        Assert.False(commit.IsSuccess);
        Assert.Equal(undoDepth, entry.Session.Document.UndoStack.Length);
        var coreSite = new ProjectEditor().UpdateParameterizationTemplate(
            entry.Project,
            original with
            {
                SiteEnergies = [new SiteEnergyValue(site.Id, oxygen, new EnergyEv(0.4))],
            });
        Assert.False(coreSite.IsSuccess);
    }

    [Fact]
    public async Task BulkValueEditsAndAllCsvImportsAreBlockedWhileStructuralErrorExistsAgreeingWithCore()
    {
        var (entry, original, _) = await CreateRecoveryAsync();
        using var workspace = ParameterizationTestSupport.Create(entry);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, original.Id.Value);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        Assert.False(detail.StablePairs.CanEditCurrent);
        Assert.False(detail.StablePairs.SetAllZeroCommand.CanExecute(null));
        Assert.False(detail.StablePairs.ImportCsvCommand.CanExecute(null));
        await detail.StablePairs.SetAllZeroCommand.ExecuteAsync(null);
        await detail.StablePairs.ClearEntriesCommand.ExecuteAsync(null);
        Assert.Equal(undoDepth, entry.Session.Document.UndoStack.Length);

        Assert.False(detail.UnstablePairs.CanEditCurrent);
        Assert.False(detail.UnstablePairs.SetAllZeroCommand.CanExecute(null));
        Assert.False(detail.UnstablePairs.ImportCsvCommand.CanExecute(null));

        Assert.False(detail.Groups.CanEditCurrent);
        Assert.False(detail.Groups.SetFilteredZeroCommand.CanExecute(null));
        Assert.False(detail.Groups.ClearEntriesCommand.CanExecute(null));
        Assert.False(detail.Groups.ImportCsvCommand.CanExecute(null));
        await detail.Groups.SetFilteredZeroCommand.ExecuteAsync(null);
        await detail.Groups.ClearEntriesCommand.ExecuteAsync(null);
        Assert.Equal(undoDepth, entry.Session.Document.UndoStack.Length);

        Assert.False(detail.Frequencies.CanEditCurrent);
        Assert.False(detail.Frequencies.FillDefaultCommand.CanExecute(null));
        Assert.False(detail.Frequencies.ScaleCommand.CanExecute(null));
        Assert.False(detail.Frequencies.ImportCsvCommand.CanExecute(null));
        await detail.Frequencies.FillDefaultCommand.ExecuteAsync(null);
        Assert.Equal(undoDepth, entry.Session.Document.UndoStack.Length);

        Assert.False(detail.SiteEnergies.CanBulkEdit);
        Assert.False(detail.SiteEnergies.PasteCommand.CanExecute(null));
        Assert.False(detail.SiteEnergies.ImportCommand.CanExecute(null));

        var core = new ProjectEditor().UpdateParameterizationTemplate(
            entry.Project,
            original with { SiteEnergies = [] });
        Assert.False(core.IsSuccess);
    }

    [Fact]
    public async Task FillUnsetDefaultsAndRebaseAreBlockedWhileStructuralErrorExistsAgreeingWithCore()
    {
        var (entry, original, _) = await CreateRecoveryAsync(staleValid: true);
        using var workspace = ParameterizationTestSupport.Create(entry);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, original.Id.Value);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        Assert.False(detail.Completeness.CanFillDefaults);
        Assert.False(detail.Completeness.FillUnsetDefaultsCommand.CanExecute(null));
        await detail.Completeness.FillUnsetDefaultsCommand.ExecuteAsync(null);
        Assert.Equal(undoDepth, entry.Session.Document.UndoStack.Length);

        Assert.False(workspace.RebaseCommand.CanExecute(null));
        await workspace.RebaseCommand.ExecuteAsync(null);
        Assert.Equal(undoDepth, entry.Session.Document.UndoStack.Length);
        var core = new ProjectEditor().UpdateParameterizationTemplate(
            entry.Project,
            original with { Name = "Forced update" });
        Assert.False(core.IsSuccess);
    }

    [Fact]
    public async Task DeleteInvalidUnreferencedTemplateRecoversAndUndoesOneEntry()
    {
        var (entry, original, invalid) = await CreateRecoveryAsync();
        using var workspace = ParameterizationTestSupport.Create(entry);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var undoDepth = entry.Session.Document.UndoStack.Length;
        Assert.True(workspace.RequestSelection(invalid.Id.Value));

        Assert.True(workspace.TryRemoveSelected());

        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
        Assert.Equal(original.Id, Assert.Single(entry.Project.Parameterizations).Id);
        Assert.False(workspace.HasStructuralProjectErrors);
        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal(2, entry.Project.Parameterizations.Length);
    }

    [Fact]
    public async Task DeleteOtherTemplateIsRejectedWhileInvalidTemplateRemains()
    {
        var (entry, original, _) = await CreateRecoveryAsync();
        using var workspace = ParameterizationTestSupport.Create(entry);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var undoDepth = entry.Session.Document.UndoStack.Length;
        Assert.True(workspace.RequestSelection(original.Id.Value));

        Assert.False(workspace.TryRemoveSelected());

        Assert.Equal(undoDepth, entry.Session.Document.UndoStack.Length);
        Assert.Equal(2, entry.Project.Parameterizations.Length);
        Assert.NotNull(workspace.WorkspaceMessage);
        Assert.Contains("PRM004", workspace.WorkspaceMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MultiInvalidTemplatesDeleteTogetherRecoversAtomicallyInOneUndo()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var template = Assert.Single(entry.Project.Parameterizations);
        var t1 = MakeInvalid(entry.Project, template, "Invalid 1");
        var t2 = MakeInvalid(entry.Project, template, "Invalid 2");
        var standalone = ParameterizationTestSupport.Standalone(
            entry.Project with { Parameterizations = [t1, t2] });
        using var workspace = ParameterizationTestSupport.Create(standalone);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var undoDepth = standalone.Session.Document.UndoStack.Length;
        workspace.Table.UpdateSelection(workspace.Table.Rows);

        Assert.True(workspace.TryRemoveSelected());

        Assert.Empty(standalone.Project.Parameterizations);
        Assert.Equal(undoDepth + 1, standalone.Session.Document.UndoStack.Length);
        Assert.False(workspace.HasStructuralProjectErrors);
        Assert.True(standalone.Session.EditCoordinator.Undo());
        Assert.Equal(2, standalone.Project.Parameterizations.Length);
    }

    [Fact]
    public async Task MixedValidAndInvalidBatchDeleteIsOrderIndependentAndOneUndo()
    {
        var (entry, original, invalid) = await CreateRecoveryAsync();
        foreach (var reversed in new[] { false, true })
        {
            using var workspace = ParameterizationTestSupport.Create(entry);
            await ParameterizationTestSupport.CompileAsync(workspace);
            var undoDepth = entry.Session.Document.UndoStack.Length;
            var rows = reversed ? workspace.Table.Rows.Reverse().ToArray() : workspace.Table.Rows.ToArray();
            workspace.Table.UpdateSelection(rows);

            Assert.True(workspace.TryRemoveSelected());
            Assert.Empty(entry.Project.Parameterizations);
            Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
            Assert.True(entry.Session.EditCoordinator.Undo());
            Assert.Equal(2, entry.Project.Parameterizations.Length);
            Assert.Contains(entry.Project.Parameterizations, candidate => candidate.Id == original.Id);
            Assert.Contains(entry.Project.Parameterizations, candidate => candidate.Id == invalid.Id);
        }
    }

    [Fact]
    public async Task MultiInvalidBatchLeavingAnotherErrorIsRejectedWithNoChange()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var template = Assert.Single(entry.Project.Parameterizations);
        var t1 = MakeInvalid(entry.Project, template, "Invalid 1");
        var t2 = MakeInvalid(entry.Project, template, "Invalid 2");
        var t3 = MakeInvalid(entry.Project, template, "Invalid 3");
        var standalone = ParameterizationTestSupport.Standalone(
            entry.Project with { Parameterizations = [t1, t2, t3] });
        using var workspace = ParameterizationTestSupport.Create(standalone);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var undoDepth = standalone.Session.Document.UndoStack.Length;
        workspace.Table.UpdateSelection(workspace.Table.Rows.Take(2));

        Assert.False(workspace.TryRemoveSelected());

        Assert.Equal(3, standalone.Project.Parameterizations.Length);
        Assert.Equal(undoDepth, standalone.Session.Document.UndoStack.Length);
        Assert.Contains("PRM004", workspace.WorkspaceMessage ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InvalidTemplateReferencedByBuildTemplateCannotBeDeletedOrRepairedAndIsExplained()
    {
        var entry = await ParameterizationTestSupport.LoadBuildTemplateFixtureAsync();
        var template = Assert.Single(entry.Project.Parameterizations);
        var invalid = MakeInvalid(entry.Project, template, template.Name) with { Id = template.Id };
        var project = entry.Project with { Parameterizations = [invalid] };
        var standalone = ParameterizationTestSupport.Standalone(project);
        using var workspace = ParameterizationTestSupport.Create(standalone);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, invalid.Id.Value);
        var undoDepth = standalone.Session.Document.UndoStack.Length;

        Assert.False(workspace.TryRemoveSelected());
        Assert.True(workspace.HasBlockedDelete);
        Assert.Contains("Unset warning", workspace.BlockedDeleteMessage, StringComparison.Ordinal);
        Assert.Contains("26C", workspace.BlockedDeleteMessage, StringComparison.Ordinal);
        Assert.Contains("Unset warning", detail.IncompatibleBannerText, StringComparison.Ordinal);
        Assert.Contains("26C", detail.IncompatibleBannerText, StringComparison.Ordinal);
        Assert.False(workspace.CanRepairTemplate(invalid));
        Assert.True(detail.SiteEnergies.Matrix.HasInvalidEntries);
        Assert.False(detail.SiteEnergies.Matrix.RemoveAllInvalidCommand.CanExecute(null));
        Assert.Equal(undoDepth, standalone.Session.Document.UndoStack.Length);
        Assert.Single(standalone.Project.Parameterizations);
        var core = new ProjectEditor().RemoveParameterizationTemplates(project, [invalid.Id]);
        Assert.False(core.IsSuccess);
    }

    [Fact]
    public async Task MalformedSignatureTemplateIsReadOnlyInWorkspaceWithoutBlockingCoreValidSiblings()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var valid = Assert.Single(entry.Project.Parameterizations);
        var malformed = valid with
        {
            Id = ParameterizationId.New(),
            Name = "Malformed signature",
            ModelSignature = "not-64-hex",
        };
        var standalone = ParameterizationTestSupport.Standalone(
            entry.Project with { Parameterizations = [malformed, valid] });
        using var workspace = ParameterizationTestSupport.Create(standalone);
        await ParameterizationTestSupport.CompileAsync(workspace);

        Assert.False(workspace.HasStructuralProjectErrors);
        Assert.True(workspace.IsIncompatible(malformed));
        Assert.False(workspace.CanEditTemplate(malformed));
        var malformedDetail = ParameterizationTestSupport.RequireDetail(workspace, malformed.Id.Value);
        Assert.True(malformedDetail.IsIncompatible);
        Assert.False(malformedDetail.CanRenameTemplate);

        var validDetail = ParameterizationTestSupport.RequireDetail(workspace, valid.Id.Value);
        Assert.True(validDetail.CanRenameTemplate);
        validDetail.EditNameText = "Editable sibling";
        var renamed = validDetail.Commit();
        Assert.Equal(EditApplyOutcome.Applied, renamed.Outcome);
        Assert.Equal("Editable sibling", workspace.FindTemplate(valid.Id)!.Name);

        Assert.True(workspace.RequestSelection(malformed.Id.Value));
        Assert.True(workspace.TryRemoveSelected());
        Assert.Single(standalone.Project.Parameterizations);
        Assert.Equal(valid.Id, Assert.Single(standalone.Project.Parameterizations).Id);
    }

    [Fact]
    public async Task ExportRefusesIncompatibleTemplates()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var valid = Assert.Single(entry.Project.Parameterizations);
        var malformed = valid with
        {
            Id = ParameterizationId.New(),
            Name = "Malformed signature",
            ModelSignature = "not-64-hex",
        };
        var standalone = ParameterizationTestSupport.Standalone(
            entry.Project with { Parameterizations = [malformed, valid] });
        var storage = new FakeStorageService { SavePath = "/virtual/export.mocprj" };
        using var workspace = ParameterizationTestSupport.Create(standalone, storage: storage);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var undoDepth = standalone.Session.Document.UndoStack.Length;
        Assert.True(workspace.RequestSelection(malformed.Id.Value));

        Assert.False(workspace.ExportJsonCommand.CanExecute(null));
        await workspace.ExportJsonCommand.ExecuteAsync(null);

        Assert.Empty(storage.Files);
        Assert.NotNull(workspace.WorkspaceMessage);
        Assert.Contains("malformed", workspace.WorkspaceMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(undoDepth, standalone.Session.Document.UndoStack.Length);
    }

    [Fact]
    public async Task IncompatibleTemplateWithNullElementsDoesNotCrashUsageIndex()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var template = Assert.Single(entry.Project.Parameterizations);
        var invalid = template with
        {
            Id = ParameterizationId.New(),
            Name = "Null elements",
            StablePairSets = new PairEnergySet[] { null! }.ToImmutableArray(),
            UnstablePairSets = new PairEnergySet[] { null! }.ToImmutableArray(),
            GroupSets = new GroupEnergySet[] { null! }.ToImmutableArray(),
            SiteEnergies = new SiteEnergyValue[] { null! }.ToImmutableArray(),
            TransitionRuleSets = new TransitionRuleSet[] { null! }.ToImmutableArray(),
        };
        var project = entry.Project with { Parameterizations = [invalid] };

        var index = ModelUsageIndex.Create(project);
        Assert.NotNull(index);
        var standalone = ParameterizationTestSupport.Standalone(project);
        using var workspace = ParameterizationTestSupport.Create(standalone);
        Assert.Single(workspace.Table.Rows);
        Assert.Equal("Incompatible", workspace.Table.Rows[0].Cells[1].Text);
        Assert.Equal(ParameterizationSignatureStatus.Incompatible, workspace.GetSignatureStatus(invalid));
        var detail = ParameterizationTestSupport.RequireDetail(workspace, invalid.Id.Value);
        Assert.True(detail.IsIncompatible);
        Assert.NotNull(detail.Completeness.Problems);
    }

    private static (ProjectWorkspaceEntry Entry, ParameterizationTemplate Original, ParameterizationTemplate Invalid)
        CreateRecoveryAsyncCore(ProjectModel project, ParameterizationTemplate original, bool staleValid)
    {
        var baseline = staleValid
            ? original with { ModelSignature = new string('0', 64) }
            : original;
        var invalid = MakeInvalid(project, baseline, "Invalid template");
        var projectWithErrors = project with { Parameterizations = [baseline, invalid] };
        return (ParameterizationTestSupport.Standalone(projectWithErrors), baseline, invalid);
    }

    private static async Task<(ProjectWorkspaceEntry Entry, ParameterizationTemplate Original, ParameterizationTemplate Invalid)>
        CreateRecoveryAsync(bool staleValid = false)
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var original = Assert.Single(entry.Project.Parameterizations);
        return CreateRecoveryAsyncCore(entry.Project, original, staleValid);
    }

    private static ParameterizationTemplate MakeInvalid(
        ProjectModel project,
        ParameterizationTemplate template,
        string name)
    {
        var site = template.SiteEnergies.FirstOrDefault()?.SiteId
            ?? project.Model.Structure.Sites[0].Id;
        var particle = template.SiteEnergies.FirstOrDefault()?.ParticleId
            ?? project.Model.Particles.First(candidate => candidate.Id != ParticleId.Void).Id;

        return template with
        {
            Id = ParameterizationId.New(),
            Name = name,
            SiteEnergies = [new SiteEnergyValue(site, particle, new EnergyEv(101))],
        };
    }
}
