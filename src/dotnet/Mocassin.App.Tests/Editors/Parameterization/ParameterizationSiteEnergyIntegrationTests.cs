// SPDX-License-Identifier: MIT

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Documents;
using Mocassin.App.ViewModels.Icons;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;
using Mocassin.App.ViewModels.Editors.Matrix;
using Mocassin.App.ViewModels.Editors.ModelTable;
using Mocassin.App.ViewModels.Editors.Parameterization;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.Views.Editors;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Structure;
using Mocassin.Core.Units;

namespace Mocassin.App.Tests.Editors.Parameterization;

/// <summary>
/// Pins the hosted site-energy integration: workspace template list is the only picker/create host, matrix/table
/// behaviour, explicit/non-zero/barrier text states, clear-to-zero, CSV isolation, empty state, navigation and the
/// structural-error gate agreement.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ParameterizationSiteEnergyIntegrationTests
{
    [Fact]
    public void WorkspaceTemplateListReplacesTheMinimalSiteEnergyTemplatePickerAndCreateHost()
    {
        var descriptor = Assert.Single(ModelEditorDomains.AllParameterizations);

        Assert.Same(ModelEditorDomains.ParameterizationWorkspaceEditor, descriptor);
        Assert.Equal(ModelEditorDomains.Parameterization, descriptor.Domain);
        Assert.Equal(DocumentKinds.ParameterizationWorkspace, descriptor.DocumentKind);
        Assert.Equal("Parameterization templates", descriptor.Title);
        Assert.Equal(IconKeys.Parameterizations, descriptor.IconKey);
        Assert.Equal(
            "No parameterization templates yet — compile the model and create a template, or open a parameterization sample.",
            descriptor.EmptyMessage);
        Assert.Equal(
            "Manage parameterization templates, their values, signature compatibility, and migration.",
            descriptor.Description);
        Assert.Null(typeof(ParameterizationWorkspaceEditorViewModel).GetProperty("CreateTemplateCommand"));
        Assert.Null(typeof(ParameterizationWorkspaceEditorViewModel).GetProperty("Templates"));
        Assert.Null(typeof(SiteEnergiesSectionViewModel).GetProperty("CreateTemplateCommand"));
    }

    [Fact]
    public async Task SiteEnergyCellRowColumnPasteAndCsvEditTheSelectedTemplateAndUndoOnceEach()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var storage = new FakeStorageService();
        var clipboard = new RecordingClipboardService { Text = "0.4\t0.5" };
        using var workspace = ParameterizationTestSupport.Create(entry, storage: storage, clipboard: clipboard);
        var template = Assert.Single(entry.Project.Parameterizations);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
        var section = detail.SiteEnergies;
        var site = entry.Project.Structure.Sites.Single(candidate => candidate.Name == "O");
        var oxygen = entry.Project.Particles.Single(candidate => candidate.Name == "O2-").Id;
        section.SelectSite(site.Id.Value, oxygen, focus: false);

        var undo = entry.Session.Document.UndoStack.Length;
        Assert.True(section.Matrix.Commit(section.Matrix.Matrix.ActiveCell, "0.25").IsSuccess);
        Assert.Equal(undo + 1, entry.Session.Document.UndoStack.Length);
        Assert.Equal(0.25, SiteEnergyTable.Value(workspace.FindTemplate(template.Id), site.Id, oxygen), 10);

        section.ClearRowCommand.Execute(null);
        Assert.Equal(undo + 2, entry.Session.Document.UndoStack.Length);
        Assert.DoesNotContain(
            workspace.FindTemplate(template.Id)!.SiteEnergies,
            value => value.SiteId == site.Id);

        section.SelectSite(site.Id.Value, oxygen, focus: false);
        Assert.True(section.Matrix.Commit(section.Matrix.Matrix.ActiveCell, "0.2").IsSuccess);
        Assert.Equal(undo + 3, entry.Session.Document.UndoStack.Length);
        section.ClearColumnCommand.Execute(null);
        Assert.Equal(undo + 4, entry.Session.Document.UndoStack.Length);
        Assert.Equal(0d, SiteEnergyTable.Value(workspace.FindTemplate(template.Id), site.Id, oxygen), 10);

        section.SelectSite(site.Id.Value, oxygen, focus: false);
        await section.PasteCommand.ExecuteAsync(null);
        Assert.Equal(undo + 5, entry.Session.Document.UndoStack.Length);

        storage.OpenPath = "/virtual/site-energies.csv";
        storage.Files[storage.OpenPath] = SiteEnergyCsv.Format(entry.Project, template);
        await section.ImportCommand.ExecuteAsync(null);
        Assert.NotNull(section.PendingImport);
        await section.ApplyImportCommand.ExecuteAsync(null);
        Assert.Equal(undo + 6, entry.Session.Document.UndoStack.Length);
    }

    [Fact]
    public async Task ClearToZeroRemovesEntriesAndNoResetToModelActionExists()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        using var workspace = ParameterizationTestSupport.Create(entry);
        var template = Assert.Single(entry.Project.Parameterizations);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
        var section = detail.SiteEnergies;
        var site = entry.Project.Structure.Sites.Single(candidate => candidate.Name == "O");
        var oxygen = entry.Project.Particles.Single(candidate => candidate.Name == "O2-").Id;
        Assert.Contains(
            template.SiteEnergies,
            candidate => candidate.SiteId == site.Id && candidate.ParticleId == oxygen);
        section.SelectSite(site.Id.Value, oxygen, focus: false);

        Assert.True(section.Matrix.Commit(section.Matrix.Matrix.ActiveCell, "0").IsSuccess);

        var updated = workspace.FindTemplate(template.Id)!;
        Assert.Equal(0d, SiteEnergyTable.Value(updated, site.Id, oxygen), 10);
        Assert.DoesNotContain(updated.SiteEnergies, candidate =>
            candidate.SiteId == site.Id && candidate.ParticleId == oxygen);
        Assert.DoesNotContain(
            typeof(SiteEnergiesSectionViewModel).GetProperties(),
            property => property.Name.Contains("ResetToModel", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(
            typeof(ParameterizationWorkspaceEditorViewModel).GetProperties(),
            property => property.Name.Contains("ResetToModel", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(section.ExportCommand);
    }

    [Fact]
    public async Task ExplicitTemplateEntriesAndNonZeroAndBarrierStatesHaveTextBadges()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var template = Assert.Single(entry.Project.Parameterizations);
        var oxygenSite = entry.Project.Structure.Sites.Single(candidate => candidate.Name == "O");
        var ceSite = entry.Project.Structure.Sites.Single(candidate => candidate.Name == "Ce");
        var unstableSite = entry.Project.Structure.Sites.Single(candidate => candidate.Stability == SiteStability.Unstable);
        var oxygen = entry.Project.Particles.Single(candidate => candidate.Name == "O2-").Id;
        var vacancy = entry.Project.Particles.Single(candidate => candidate.Name == "Vacancy").Id;
        var cerium = entry.Project.Particles.Single(candidate => candidate.Name == "Ce4+").Id;
        var updatedTemplate = template with
        {
            SiteEnergies =
            [
                new SiteEnergyValue(oxygenSite.Id, oxygen, new EnergyEv(0.25)),
                new SiteEnergyValue(oxygenSite.Id, vacancy, new EnergyEv(0.0)),
                new SiteEnergyValue(unstableSite.Id, oxygen, new EnergyEv(0.5)),
            ],
        };
        var project = entry.Project with { Parameterizations = [updatedTemplate] };
        using var workspace = ParameterizationTestSupport.Create(
            ParameterizationTestSupport.Standalone(project));
        var detail = ParameterizationTestSupport.RequireDetail(workspace, updatedTemplate.Id.Value);
        var section = detail.SiteEnergies;
        section.SelectSite(oxygenSite.Id.Value, oxygen, focus: false);
        var explicitNonZero = section.Matrix.Matrix.GetCell(section.Matrix.Matrix.ActiveCell)!;
        Assert.True(explicitNonZero.IsExplicit);
        Assert.Equal(MatrixCellState.Highlighted, explicitNonZero.State);
        Assert.Contains(", template-edited", explicitNonZero.AccessibleName, StringComparison.Ordinal);

        section.SelectSite(oxygenSite.Id.Value, vacancy, focus: false);
        var explicitZero = section.Matrix.Matrix.GetCell(section.Matrix.Matrix.ActiveCell)!;
        Assert.True(explicitZero.IsExplicit);
        Assert.Equal(MatrixCellState.Normal, explicitZero.State);
        Assert.Equal("0", explicitZero.Text);
        Assert.Contains(", template-edited", explicitZero.AccessibleName, StringComparison.Ordinal);

        section.SelectSite(ceSite.Id.Value, oxygen, focus: false);
        var ceRow = section.Matrix.Matrix.Rows
            .Select((row, index) => (row, index))
            .Single(item => item.row.Label == "Ce")
            .index;
        var oxygenColumn = section.Matrix.Matrix.ColumnLabels
            .Select((label, index) => (label, index))
            .Single(item => item.label == "O2-")
            .index;
        var forbidden = section.Matrix.Matrix.GetCell(new MatrixCellAddress(ceRow, oxygenColumn))!;
        Assert.Equal(MatrixCellState.Disabled, forbidden.State);
        Assert.False(forbidden.IsExplicit);

        section.SelectSite(unstableSite.Id.Value, oxygen, focus: false);
        var barrier = section.Matrix.Matrix.GetCell(section.Matrix.Matrix.ActiveCell)!;
        Assert.Equal(MatrixCellState.Barrier, barrier.State);
        Assert.True(barrier.IsExplicit);
        Assert.Contains("unstable-site barrier", barrier.AccessibleName, StringComparison.Ordinal);
        Assert.Contains(section.Table.Columns, column => column.Header == "Explicit" && column.SortKind == ModelSortKind.Number);
        Assert.Contains(
            section.Table.Rows,
            row => row.Cells[3].Text != "0" && !row.Cells[3].Text.Contains('—'));
    }

    [Fact]
    public async Task SiteEnergyCsvLeavesOtherFamiliesAndTemplatesUntouched()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var first = Assert.Single(entry.Project.Parameterizations);
        var second = first with { Id = ParameterizationId.New(), Name = "Second template" };
        var project = entry.Project with { Parameterizations = [first, second] };
        var storage = new FakeStorageService();
        using var workspace = ParameterizationTestSupport.Create(
            ParameterizationTestSupport.Standalone(project),
            storage: storage);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, first.Id.Value);
        var section = detail.SiteEnergies;
        var site = entry.Project.Structure.Sites.Single(candidate => candidate.Name == "O");
        var oxygen = entry.Project.Particles.Single(candidate => candidate.Name == "O2-").Id;
        section.SelectSite(site.Id.Value, oxygen, focus: false);
        Assert.True(section.Matrix.Commit(section.Matrix.Matrix.ActiveCell, "0.33").IsSuccess);
        var template = workspace.FindTemplate(first.Id)!;
        var otherBefore = workspace.FindTemplate(second.Id)!;
        storage.OpenPath = "/virtual/new-site-energies.csv";
        storage.Files[storage.OpenPath] = SiteEnergyCsv.Format(entry.Project, template);
        await section.ImportCommand.ExecuteAsync(null);
        Assert.NotNull(section.PendingImport);
        await section.ApplyImportCommand.ExecuteAsync(null);

        var updated = workspace.FindTemplate(first.Id)!;
        Assert.Equal(template.StablePairSets.SelectMany(static set => set.Entries).ToArray(),
            updated.StablePairSets.SelectMany(static set => set.Entries).ToArray());
        Assert.Equal(template.GroupSets.SelectMany(static set => set.Entries).ToArray(),
            updated.GroupSets.SelectMany(static set => set.Entries).ToArray());
        Assert.Equal(template.TransitionRuleSets.ToArray(), updated.TransitionRuleSets.ToArray());
        Assert.Equal(otherBefore.SiteEnergies.ToArray(), workspace.FindTemplate(second.Id)!.SiteEnergies.ToArray());
        Assert.Equal(otherBefore.StablePairSets.ToArray(), workspace.FindTemplate(second.Id)!.StablePairSets.ToArray());
    }

    [Fact]
    public async Task NoTemplateEmptyStateDisablesEditingAndAddIsReachable()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaAsync();
        var project = entry.Project with { Parameterizations = [] };
        using var editable = ParameterizationTestSupport.Create(
            ParameterizationTestSupport.Standalone(project));
        Assert.Equal(ModelEditorState.Empty, editable.State);
        Assert.Null(editable.Detail);
        Assert.True(editable.AddCommand.CanExecute(null));

        using var readOnly = ParameterizationTestSupport.Create(
            ParameterizationTestSupport.Standalone(project, isReadOnly: true));
        Assert.Equal(ModelEditorState.ReadOnly, readOnly.State);
        Assert.False(readOnly.AddCommand.CanExecute(null));
        await readOnly.CompileCommand.ExecuteAsync(null);
        Assert.False(readOnly.AddCommand.CanExecute(null));
    }

    [Fact]
    public Task EmptyAndNoSelectionWorkspacesExposeAReachableCompileAction() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ParameterizationTestSupport.LoadCeriaAsync();
                var project = entry.Project with { Parameterizations = [] };
                using var empty = ParameterizationTestSupport.Create(ParameterizationTestSupport.Standalone(project));
                var document = new ModelEditorDocumentViewModel(ModelEditorDomains.ParameterizationWorkspaceEditor, empty);
                var view = new ModelEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1100, Height = 760, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var compile = view.GetVisualDescendants().OfType<Button>().Single(button =>
                        AutomationProperties.GetName(button) == "Compile the model for the parameterization workspace");
                    Assert.True(compile.IsEffectivelyVisible);
                    Assert.Same(empty.CompileCommand, compile.Command);
                    Assert.True(compile.Command!.CanExecute(null));
                }
                finally
                {
                    window.Close();
                }

                var selectionEntry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
                using var selection = ParameterizationTestSupport.Create(selectionEntry);
                selection.Table.UpdateSelection([]);
                var selectionDocument = new ModelEditorDocumentViewModel(
                    ModelEditorDomains.ParameterizationWorkspaceEditor,
                    selection);
                var selectionView = new ModelEditorDocumentView { DataContext = selectionDocument };
                var selectionWindow = new Window { Width = 1100, Height = 760, Content = selectionView };
                selectionWindow.Show();
                HeadlessSession.Pump(selectionWindow);
                try
                {
                    Assert.Null(selection.Detail);
                    var compile = selectionView.GetVisualDescendants().OfType<Button>().Single(button =>
                        AutomationProperties.GetName(button) == "Compile the model for the parameterization workspace");
                    Assert.True(compile.IsEffectivelyVisible);
                    Assert.Same(selection.CompileCommand, compile.Command);
                }
                finally
                {
                    selectionWindow.Close();
                }
            });

    [Fact]
    public async Task SiteEnergyNavigationAndReadOnlyBehaviourMoveIntoTheWorkspace()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var template = Assert.Single(entry.Project.Parameterizations);
        var site = entry.Project.Structure.Sites.Single(candidate => candidate.Name == "O");
        var oxygen = entry.Project.Particles.Single(candidate => candidate.Name == "O2-").Id;
        var path = new ModelPath(
            ModelEditorDomains.Parameterization,
            template.Id.Value,
            $"siteEnergies/{site.Id.Value:D}/{oxygen.Value:D}/energyEv");

        using (var editable = ParameterizationTestSupport.Create(entry))
        {
            Assert.True(editable.TryNavigate(path, NavigationIntent.FocusProperty));
            var detail = Assert.IsType<ParameterizationTemplateDetailViewModel>(editable.Detail);
            Assert.Equal(ParameterizationSectionKind.SiteEnergies, detail.SelectedSectionKind);
            Assert.Equal(site.Id.Value, detail.SiteEnergies.Matrix.SelectedSiteId);
            Assert.Equal(oxygen, detail.SiteEnergies.Matrix.ActiveParticleId);
            Assert.Equal("matrix", editable.PendingFocus);
        }

        var readOnlyProject = entry.Project with
        {
            Parameterizations =
            [
                template with
                {
                    SiteEnergies = [new SiteEnergyValue(site.Id, oxygen, new EnergyEv(101))],
                },
            ],
        };
        using var readOnly = ParameterizationTestSupport.Create(
            ParameterizationTestSupport.Standalone(readOnlyProject, isReadOnly: true));
        Assert.True(readOnly.TryNavigate(path, NavigationIntent.FocusProperty));
        var readOnlyDetail = Assert.IsType<ParameterizationTemplateDetailViewModel>(readOnly.Detail);
        Assert.Equal(site.Id.Value, readOnlyDetail.SiteEnergies.Matrix.SelectedSiteId);
        Assert.True(readOnlyDetail.SiteEnergies.Matrix.Matrix.IsReadOnly);
        Assert.True(readOnlyDetail.SiteEnergies.Matrix.HasInvalidEntries);
        Assert.Contains("Read-only:", readOnlyDetail.SiteEnergies.Matrix.StatusMessage, StringComparison.Ordinal);
        Assert.NotNull(readOnlyDetail.SiteEnergies.Matrix.SelectedInvalidEntry);
    }

    [Fact]
    public async Task StructuralErrorElsewhereBlocksSiteEnergyMutationsAgreeingWithCore()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var valid = Assert.Single(entry.Project.Parameterizations);
        var site = entry.Project.Structure.Sites[0];
        var particle = entry.Project.Particles.First(candidate => candidate.Id != ParticleId.Void).Id;
        var invalid = valid with
        {
            Id = ParameterizationId.New(),
            Name = "Invalid sibling",
            SiteEnergies = [new SiteEnergyValue(site.Id, particle, new EnergyEv(101))],
        };
        var project = entry.Project with { Parameterizations = [valid, invalid] };
        using var workspace = ParameterizationTestSupport.Create(
            ParameterizationTestSupport.Standalone(project));
        await ParameterizationTestSupport.CompileAsync(workspace);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, valid.Id.Value);
        var section = detail.SiteEnergies;
        var oSite = entry.Project.Structure.Sites.Single(candidate => candidate.Name == "O");
        var oxygen = entry.Project.Particles.Single(candidate => candidate.Name == "O2-").Id;
        section.SelectSite(oSite.Id.Value, oxygen, focus: false);
        Assert.True(workspace.HasStructuralProjectErrors);
        Assert.False(section.CanBulkEdit);
        Assert.False(section.Matrix.CanBulkEdit);
        var cellCommit = section.Matrix.Commit(section.Matrix.Matrix.ActiveCell, "0.42");
        Assert.False(cellCommit.IsSuccess);
        Assert.False(new ProjectEditor().UpdateParameterizationTemplate(
            project,
            valid with { SiteEnergies = [new SiteEnergyValue(oSite.Id, oxygen, new EnergyEv(0.42))] }).IsSuccess);
    }
}
