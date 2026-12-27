// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Parameterization;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Editing;
using Mocassin.Core.Model;
using Mocassin.Core.Units;
using Mocassin.Packages.Parameterization;

namespace Mocassin.App.Tests.Editors.Parameterization;

/// <summary>
/// Pins read-only workspace behavior: edits/imports disabled, compile/export/view/navigation available, and forced
/// operations returning ReadOnly without touching undo, dirty state, or the project.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ParameterizationWorkspaceReadOnlyTests
{
    [Fact]
    public async Task ReadOnlyDisablesAllEditsAndImportsButAllowsCompileExportsAndNavigation()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var storage = new FakeStorageService
        {
            SavePath = "/virtual/export.mocprj",
        };
        using var workspace = ParameterizationTestSupport.Create(
            ParameterizationTestSupport.Standalone(entry.Project, isReadOnly: true),
            storage: storage);
        var template = Assert.Single(entry.Project.Parameterizations);
        Assert.True(workspace.IsReadOnly);
        Assert.False(workspace.AddCommand.CanExecute(null));
        Assert.True(workspace.CompileCommand.CanExecute(null));
        await ParameterizationTestSupport.CompileAsync(workspace);
        Assert.True(workspace.IsCompiled);

        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
        Assert.False(workspace.RemoveCommand.CanExecute(null));
        Assert.False(workspace.DuplicateCommand.CanExecute(null));
        Assert.False(workspace.RebaseCommand.CanExecute(null));
        Assert.False(workspace.ImportJsonCommand.CanExecute(null));
        Assert.False(detail.CanRenameTemplate);
        Assert.False(detail.Completeness.CanFillDefaults);
        Assert.False(detail.StablePairs.CanEditCurrent);
        Assert.False(detail.UnstablePairs.CanEditCurrent);
        Assert.False(detail.Groups.CanEditCurrent);
        Assert.False(detail.Frequencies.CanEditCurrent);
        Assert.False(detail.SiteEnergies.CanBulkEdit);
        Assert.False(detail.SiteEnergies.RemoveAllInvalidCommand.CanExecute(null));
        Assert.True(detail.SiteEnergies.ExportCommand.CanExecute(null));
        Assert.True(detail.Completeness.ExportReportCommand.CanExecute(null));

        storage.SavePath = "/virtual/export.mocprj";
        await workspace.ExportJsonCommand.ExecuteAsync(null);
        Assert.Contains("\"parameterizations\"", storage.Files[storage.SavePath], StringComparison.Ordinal);
        storage.SavePath = "/virtual/site.csv";
        await detail.SiteEnergies.ExportCommand.ExecuteAsync(null);
        Assert.StartsWith("siteId,siteName,", storage.Files[storage.SavePath], StringComparison.Ordinal);
        storage.SavePath = "/virtual/report.md";
        await detail.Completeness.ExportReportCommand.ExecuteAsync(null);
        Assert.Contains("## Completeness", storage.Files[storage.SavePath], StringComparison.Ordinal);

        var site = entry.Project.Structure.Sites.Single(candidate => candidate.Name == "O");
        var oxygen = entry.Project.Particles.Single(candidate => candidate.Name == "O2-").Id;
        Assert.True(workspace.TryNavigate(
            new ModelPath(
                ModelEditorDomains.Parameterization,
                template.Id.Value,
                $"siteEnergies/{site.Id.Value:D}/{oxygen.Value:D}/energyEv"),
            Mocassin.App.ViewModels.Navigation.NavigationIntent.FocusProperty));
        Assert.Equal(site.Id.Value, detail.SiteEnergies.Matrix.SelectedSiteId);
        Assert.Empty(workspace.Session.Document.UndoStack);
        Assert.False(workspace.Session.IsDirty);
    }

    [Fact]
    public async Task ForcedOpsReturnReadOnlyAndLeaveUndoStackUntouched()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        using var workspace = ParameterizationTestSupport.Create(
            ParameterizationTestSupport.Standalone(entry.Project, isReadOnly: true));
        await ParameterizationTestSupport.CompileAsync(workspace);
        var template = Assert.Single(entry.Project.Parameterizations);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
        var before = entry.Project;
        var undo = workspace.Session.Document.UndoStack.Length;

        detail.EditNameText = "Forced rename";
        var rename = detail.Commit();
        Assert.Equal(EditApplyOutcome.ReadOnly, rename.Outcome);
        var direct = workspace.CommitTemplate(template with { Name = "Forced direct" }, "Forced direct", 4096);
        Assert.Equal(EditApplyOutcome.ReadOnly, direct.Outcome);
        var exact = workspace.CommitTemplateExact(template with { Name = "Forced exact" }, "Forced exact");
        Assert.Equal(EditApplyOutcome.ReadOnly, exact.Outcome);
        var repair = workspace.CommitRepair(template, "Forced repair");
        Assert.Equal(EditApplyOutcome.ReadOnly, repair.Outcome);
        var site = entry.Project.Structure.Sites.Single(candidate => candidate.Name == "O");
        var oxygen = entry.Project.Particles.Single(candidate => candidate.Name == "O2-").Id;
        detail.SiteEnergies.SelectSite(site.Id.Value, oxygen, focus: false);
        Assert.False(detail.SiteEnergies.Matrix.Commit(detail.SiteEnergies.Matrix.Matrix.ActiveCell, "0.3").IsSuccess);
        Assert.False(detail.StablePairs.Commit(new Mocassin.App.ViewModels.Editors.Matrix.MatrixCellAddress(0, 0), "0.2").IsSuccess);
        Assert.False(detail.Frequencies.SetFrequency(
            new TransitionRuleRowViewModel(
                new ParameterizationRuleSlot(
                    new string('a', 64), 0, 0, false, [], 1e13, 1e13, null, false, false, "key"),
                Guid.Empty,
                "none",
                "a",
                "b",
                "c",
                "—"),
            "2e13"));
        workspace.AddCommand.Execute(null);

        Assert.Same(before, workspace.Session.Project);
        Assert.Equal(undo, workspace.Session.Document.UndoStack.Length);
        Assert.False(workspace.Session.IsDirty);
    }
}
