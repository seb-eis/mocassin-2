// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;
using Mocassin.App.ViewModels.Editors.Parameterization;
using Mocassin.App.ViewModels.Projects;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Editing;
using Mocassin.Core.Model;
using Mocassin.Core.Units;
using Mocassin.Packages.Parameterization;

namespace Mocassin.App.Tests.Editors.Parameterization;

/// <summary>
/// Pins cross-editor refresh: model-change invalidation/gating, compiled-session survival across template edits
/// and saves with foreign detail refresh/conflict, and Replaced rebuild/selection behavior.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ParameterizationWorkspaceRefreshTests
{
    [Fact]
    public async Task ModelEditShowsBannerInvalidatesSessionAndGatesModelDerivedSections()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        using var workspace = ParameterizationTestSupport.Create(entry);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var template = Assert.Single(entry.Project.Parameterizations);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
        var site = entry.Project.Structure.Sites.Single(candidate => candidate.Name == "O");
        var oxygen = entry.Project.Particles.Single(candidate => candidate.Name == "O2-").Id;
        detail.SelectSection(ParameterizationSectionKind.SiteEnergies);
        detail.SiteEnergies.SelectSite(site.Id.Value, oxygen, focus: false);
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

        Assert.True(workspace.ModelChangedBannerVisible);
        Assert.False(workspace.IsCompiled);
        Assert.Equal(ParameterizationSignatureStatus.Unknown, workspace.GetSignatureStatus(workspace.FindTemplate(template.Id)!));
        Assert.False(detail.StablePairs.CanEditCurrent);
        Assert.False(detail.Groups.CanEditCurrent);
        Assert.False(detail.Frequencies.CanEditCurrent);
        Assert.True(detail.SiteEnergies.CanBulkEdit);
        Assert.Equal(ParameterizationSectionKind.SiteEnergies, detail.SelectedSectionKind);
        Assert.Equal(template.Id.Value, workspace.Detail!.ObjectId);
        Assert.Equal(site.Id.Value, detail.SiteEnergies.Matrix.SelectedSiteId);
        Assert.True(detail.SiteEnergies.Matrix.Commit(detail.SiteEnergies.Matrix.Matrix.ActiveCell, "0.27").IsSuccess);

        await ParameterizationTestSupport.CompileAsync(workspace);

        Assert.False(workspace.ModelChangedBannerVisible);
        Assert.Equal(ParameterizationSignatureStatus.Stale, workspace.GetSignatureStatus(workspace.FindTemplate(template.Id)!));
        Assert.False(detail.StablePairs.CanEditCurrent);
        Assert.False(detail.Groups.CanEditCurrent);
        Assert.False(detail.Frequencies.CanEditCurrent);
    }

    [Fact]
    public async Task TemplateEditAndSaveKeepCompiledSessionWhileForeignEditRefreshesDetail()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        using var workspace = ParameterizationTestSupport.Create(entry);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var template = Assert.Single(entry.Project.Parameterizations);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);

        detail.EditNameText = "Own rename";
        Assert.Equal(EditApplyOutcome.Applied, detail.Commit().Outcome);
        Assert.True(workspace.IsCompiled);
        Assert.Equal(ParameterizationSignatureStatus.Current, workspace.GetSignatureStatus(workspace.FindTemplate(template.Id)!));

        entry.Session.Document.MarkSaved();
        entry.Session.EditCoordinator.NotifySaved();
        Assert.True(workspace.IsCompiled);
        Assert.Equal(ParameterizationSignatureStatus.Current, workspace.GetSignatureStatus(workspace.FindTemplate(template.Id)!));

        entry.Session.EditCoordinator.Apply(
            "Foreign rename",
            (editor, project) => editor.UpdateParameterizationTemplate(
                project,
                project.Parameterizations.Single(candidate => candidate.Id == template.Id) with { Name = "Foreign name" }));
        Assert.True(workspace.IsCompiled);
        Assert.Equal(template.Id, detail.Template!.Id);
        Assert.Equal("Foreign name", detail.EditNameText);
        Assert.False(detail.HasConflict);

        detail.EditNameText = "Pending rename";
        entry.Session.EditCoordinator.Apply(
            "Second foreign rename",
            (editor, project) => editor.UpdateParameterizationTemplate(
                project,
                project.Parameterizations.Single(candidate => candidate.Id == template.Id) with { Name = "Second foreign name" }));
        Assert.True(workspace.IsCompiled);
        Assert.True(detail.HasConflict);
        detail.RevertCommand.Execute(null);
        Assert.False(detail.HasConflict);
        Assert.Equal("Second foreign name", detail.EditNameText);
        Assert.Equal("Second foreign name", detail.Template!.Name);
    }

    [Fact]
    public async Task ReplacedProjectRebuildsAndPreservesValidSelectionOnly()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        using var workspace = ParameterizationTestSupport.Create(entry);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var template = Assert.Single(entry.Project.Parameterizations);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
        Assert.True(workspace.IsCompiled);

        var replacement = entry.Project with
        {
            Parameterizations =
            [
                template with
                {
                    Name = "Replaced template",
                    SiteEnergies = [new SiteEnergyValue(
                        entry.Project.Structure.Sites[0].Id,
                        entry.Project.Particles.First(candidate => candidate.Id != Mocassin.Core.Ids.ParticleId.Void).Id,
                        new EnergyEv(0.44))],
                },
            ],
        };
        entry.Session.Document = new ProjectDocument(replacement);
        entry.Session.EditCoordinator.ReplaceDocument(entry.Session.Document, canEdit: true);

        Assert.False(workspace.IsCompiled);
        Assert.Equal(ParameterizationSignatureStatus.Unknown, workspace.GetSignatureStatus(workspace.FindTemplate(template.Id)!));
        Assert.Single(workspace.Table.Rows);
        Assert.Equal(template.Id.Value, workspace.Table.SelectedRow!.ObjectId);
        Assert.Equal(template.Id.Value, workspace.Detail!.ObjectId);
        var replacedDetail = Assert.IsType<ParameterizationTemplateDetailViewModel>(workspace.Detail);
        Assert.Equal("Replaced template", replacedDetail.Template!.Name);

        var empty = replacement with { Parameterizations = [] };
        entry.Session.Document = new ProjectDocument(empty);
        entry.Session.EditCoordinator.ReplaceDocument(entry.Session.Document, canEdit: true);

        Assert.Equal(ModelEditorState.Empty, workspace.State);
        Assert.Empty(workspace.Table.Rows);
        Assert.Null(workspace.Table.SelectedRow);
        Assert.Null(workspace.Detail);
    }
}
