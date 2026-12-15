// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;
using Mocassin.App.ViewModels.Editors.Matrix;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Energy;
using Mocassin.Core.Units;
using Mocassin.Packages.Projects;
using Mocassin.Packages.Projects.Validation;

namespace Mocassin.App.Tests.Editors.Energy.SiteEnergies;

/// <summary>
/// Pins the site-energy form: matrix projection, cell commit, paging/filter, invalid-card gate/remove-all, and
/// the void repair link.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class SiteEnergyEditorTests
{
    [Fact]
    public async Task CeriaMatrixExposesTheExpectedRowsColumnsAndValues()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);

        Assert.Equal(3, editor.Matrix.Matrix.Rows.Count);
        Assert.Equal(3, editor.Matrix.Matrix.ColumnCount);
        Assert.Equal(["Ce4+", "O2-", "Vacancy"], editor.Matrix.Matrix.ColumnLabels.ToArray());
        var oSite = entry.Project.Structure.Sites.Single(site => site.Name == "O");
        var oxygen = entry.Project.Particles.Single(particle => particle.Name == "O2-").Id;
        editor.Matrix.SelectSite(oSite.Id.Value, oxygen, focus: false);
        var cell = editor.Matrix.Matrix.GetCell(editor.Matrix.Matrix.ActiveCell);
        Assert.NotNull(cell);
        Assert.Equal("-0.5", cell!.Text);
        Assert.Equal(MatrixCellState.Highlighted, cell.State);
    }

    [Fact]
    public async Task CellCommitIsOneUndoAndUpdatesTheCellWithoutAPageRebuild()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);
        var oSite = entry.Project.Structure.Sites.Single(site => site.Name == "O");
        var oxygen = entry.Project.Particles.Single(particle => particle.Name == "O2-").Id;
        editor.Matrix.SelectSite(oSite.Id.Value, oxygen, focus: false);
        var contentChanges = 0;
        var cellChanges = 0;
        editor.Matrix.Matrix.ContentChanged += (_, _) => contentChanges++;
        editor.Matrix.Matrix.CellChanged += (_, _) => cellChanges++;
        var undoDepth = entry.Session.Document.UndoStack.Length;

        var result = editor.Matrix.Commit(editor.Matrix.Matrix.ActiveCell, "0.25");

        Assert.True(result.IsSuccess);
        Assert.True(result.HasChange);
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
        Assert.Equal(0, contentChanges);
        Assert.Equal(1, cellChanges);
        Assert.Equal(0.25, SiteEnergyTable.Value(editor.SelectedTemplate, oSite.Id, oxygen), 10);
        Assert.Equal("0.25", editor.Matrix.Matrix.GetCell(editor.Matrix.Matrix.ActiveCell)!.Text);

        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal(-0.5, SiteEnergyTable.Value(editor.SelectedTemplate, oSite.Id, oxygen), 10);
        Assert.True(entry.Session.EditCoordinator.Redo());
        Assert.Equal(0.25, SiteEnergyTable.Value(editor.SelectedTemplate, oSite.Id, oxygen), 10);
    }

    [Fact]
    public async Task RowAndColumnZeroAreEachOneUndo()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);
        var oSite = entry.Project.Structure.Sites.Single(site => site.Name == "O");
        var oxygen = entry.Project.Particles.Single(particle => particle.Name == "O2-").Id;
        editor.Matrix.SelectSite(oSite.Id.Value, oxygen, focus: false);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        Assert.True(editor.Matrix.ClearRowCommand.CanExecute(null));
        editor.Matrix.ClearRowCommand.Execute(null);
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
        Assert.DoesNotContain(
            Assert.Single(entry.Project.Parameterizations).SiteEnergies,
            item => item.SiteId == oSite.Id);

        Assert.True(entry.Session.EditCoordinator.Undo());
        editor.Matrix.SelectSite(oSite.Id.Value, oxygen, focus: false);
        editor.Matrix.ClearColumnCommand.Execute(null);
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
        Assert.Equal(0d, SiteEnergyTable.Value(editor.SelectedTemplate, oSite.Id, oxygen), 10);
    }

    [Fact]
    public async Task InvalidCardDisablesEditingAndRemoveAllIsOneUndo()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var oSite = entry.Project.Structure.Sites.Single(site => site.Name == "O");
        var oxygen = entry.Project.Particles.Single(particle => particle.Name == "O2-").Id;
        var template = Assert.Single(entry.Project.Parameterizations);
        var invalid = entry.Project with
        {
            Parameterizations =
            [
                template with
                {
                    SiteEnergies = [new SiteEnergyValue(oSite.Id, oxygen, new EnergyEv(101))],
                },
            ],
        };
        var session = ProjectSession.CreateStandalone(invalid, entry.Path);
        using var editor = CreateEditor(session, entry);

        Assert.True(editor.Matrix.HasInvalidEntries);
        Assert.False(editor.Matrix.CanBulkEdit);
        Assert.False(editor.Matrix.ClearRowCommand.CanExecute(null));
        Assert.True(editor.Matrix.RemoveAllInvalidCommand.CanExecute(null));
        editor.Matrix.SelectSite(oSite.Id.Value, oxygen, focus: false);
        Assert.False(editor.Matrix.IsCellEditable(editor.Matrix.Matrix.ActiveCell));

        var before = Assert.Single(session.Project.Parameterizations).SiteEnergies;
        editor.Matrix.ClearRowCommand.Execute(null);
        editor.Matrix.ClearColumnCommand.Execute(null);
        Assert.Equal(before.ToArray(), Assert.Single(session.Project.Parameterizations).SiteEnergies.ToArray());

        var undoDepth = session.Document.UndoStack.Length;
        editor.Matrix.RemoveAllInvalidCommand.Execute(null);
        Assert.Equal(undoDepth + 1, session.Document.UndoStack.Length);
        Assert.Empty(SiteEnergyTable.InvalidEntries(
            session.Project,
            Assert.Single(session.Project.Parameterizations)));
        Assert.True(editor.Matrix.CanBulkEdit);
    }

    [Fact]
    public async Task ForbiddenEntryIsCardedAndLinksToTheTemplateCell()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var oSite = entry.Project.Structure.Sites.Single(site => site.Name == "O");
        var oxygen = entry.Project.Particles.Single(particle => particle.Name == "O2-").Id;
        var cerium = entry.Project.Particles.Single(particle => particle.Name == "Ce4+").Id;
        var template = Assert.Single(entry.Project.Parameterizations);
        var invalid = entry.Project with
        {
            Parameterizations =
            [
                template with
                {
                    SiteEnergies =
                    [
                        .. template.SiteEnergies,
                        new SiteEnergyValue(oSite.Id, cerium, new EnergyEv(0.3)),
                    ],
                },
            ],
        };
        var session = ProjectSession.CreateStandalone(invalid, entry.Path);
        ModelPath? navigated = null;
        using var editor = CreateEditor(session, entry);
        editor.NavigationRequested += (_, path) => navigated = path;

        editor.Matrix.SelectSite(oSite.Id.Value, oxygen, focus: false);
        var cell = editor.Matrix.Matrix.GetCell(editor.Matrix.Matrix.ActiveCell);
        Assert.NotNull(cell);
        Assert.NotEqual(MatrixCellState.Disabled, cell!.State);
        Assert.Contains(editor.Matrix.Matrix.Rows, row => row.Label == "O");

        var forbidden = Assert.Single(
            editor.Matrix.InvalidEntries,
            item => item.Entry.Kind == SiteEnergyInvalidKind.Forbidden);
        Assert.Equal(ModelEditorDomains.Parameterization, forbidden.RepairPath!.Domain);
        Assert.Equal(template.Id.Value, forbidden.RepairPath.ObjectId);
        Assert.Equal(
            $"siteEnergies/{oSite.Id.Value:D}/{cerium.Value:D}/energyEv",
            forbidden.RepairPath.Property);
        forbidden.OpenRepairCommand.Execute(null);
        Assert.Equal(ModelEditorDomains.Parameterization, navigated!.Domain);

        Assert.False(editor.Matrix.CanBulkEdit);
        var undoDepth = session.Document.UndoStack.Length;
        editor.Matrix.RemoveAllInvalidCommand.Execute(null);
        Assert.Equal(undoDepth + 1, session.Document.UndoStack.Length);
        Assert.True(editor.Matrix.CanBulkEdit);
        Assert.DoesNotContain(
            Assert.Single(session.Project.Parameterizations).SiteEnergies,
            item => item.ParticleId == cerium);
    }

    [Fact]
    public async Task TemplatePickerSelectsTargetAndCreateTemplateAddsOneUndoEntry()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);
        var original = Assert.Single(editor.Templates);
        var oSite = entry.Project.Structure.Sites.Single(site => site.Name == "O");
        var oxygen = entry.Project.Particles.Single(particle => particle.Name == "O2-").Id;
        Assert.Equal(original.Id, editor.SelectedTemplate!.Id);
        Assert.Equal(-0.5, SiteEnergyTable.Value(editor.SelectedTemplate, oSite.Id, oxygen), 10);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        await editor.CreateTemplateCommand.ExecuteAsync(null);

        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
        Assert.Equal(2, editor.Templates.Count);
        var created = Assert.Single(editor.Templates, template => template.Id != original.Id);
        Assert.Equal(created.Id, editor.SelectedTemplate!.Id);
        Assert.Equal(created.Id, editor.Matrix.Template!.Id);
        Assert.Empty(created.SiteEnergies);
        Assert.Equal(0d, SiteEnergyTable.Value(editor.SelectedTemplate, oSite.Id, oxygen), 10);

        editor.SelectedTemplate = original;
        Assert.Equal(original.Id, editor.SelectedTemplate!.Id);
        Assert.Equal(original.Id, editor.Matrix.Template!.Id);
        Assert.Equal(-0.5, SiteEnergyTable.Value(editor.SelectedTemplate, oSite.Id, oxygen), 10);

        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Single(editor.Templates);
        Assert.Equal(original.Id, Assert.Single(entry.Session.Project.Parameterizations).Id);
    }

    [Fact]
    public async Task EmptyFilteredPageDisablesRowAndColumnZeroAndTheHandlerIsNoOp()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);
        editor.Matrix.SearchText = "no such site";
        Assert.Empty(editor.Matrix.Matrix.Rows);
        Assert.False(editor.Matrix.ClearRowCommand.CanExecute(null));
        Assert.False(editor.Matrix.ClearColumnCommand.CanExecute(null));
        var before = Assert.Single(entry.Project.Parameterizations).SiteEnergies;

        editor.Matrix.ClearColumnCommand.Execute(null);
        editor.Matrix.ClearRowCommand.Execute(null);

        Assert.Equal(before.ToArray(), Assert.Single(entry.Project.Parameterizations).SiteEnergies.ToArray());
    }

    [Fact]
    public async Task DuplicateSiteEnergyEntriesAreCardedAndRemoveAllKeepsFirstValues()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var oSite = entry.Project.Structure.Sites.Single(site => site.Name == "O");
        var oxygen = entry.Project.Particles.Single(particle => particle.Name == "O2-").Id;
        var vacancy = entry.Project.Particles.Single(particle => particle.Name == "Vacancy").Id;
        var template = Assert.Single(entry.Project.Parameterizations);
        var duplicate = entry.Project with
        {
            Parameterizations =
            [
                template with
                {
                    SiteEnergies =
                    [
                        new SiteEnergyValue(oSite.Id, oxygen, new EnergyEv(-0.5)),
                        new SiteEnergyValue(oSite.Id, oxygen, new EnergyEv(0.1)),
                        new SiteEnergyValue(oSite.Id, vacancy, new EnergyEv(0.2)),
                    ],
                },
            ],
        };
        var session = ProjectSession.CreateStandalone(duplicate, entry.Path);
        using var editor = CreateEditor(session, entry);

        Assert.Contains(editor.Matrix.InvalidEntries, item => item.Entry.Kind == SiteEnergyInvalidKind.DuplicateEntry);
        Assert.True(editor.Matrix.RemoveAllInvalidCommand.CanExecute(null));
        editor.Matrix.RemoveAllInvalidCommand.Execute(null);

        var entries = Assert.Single(session.Project.Parameterizations).SiteEnergies;
        Assert.Equal(2, entries.Length);
        Assert.Equal(-0.5, entries.Single(entryValue => entryValue.ParticleId == oxygen).Energy.Value, 10);
        Assert.Equal(0.2, entries.Single(entryValue => entryValue.ParticleId == vacancy).Energy.Value, 10);
        Assert.Empty(SiteEnergyTable.InvalidEntries(
            session.Project,
            Assert.Single(session.Project.Parameterizations)));
    }

    [Fact]
    public async Task SeededPrm004AppearsInTheEditorDiagnosticSummary()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var oSite = entry.Project.Structure.Sites.Single(site => site.Name == "O");
        var oxygen = entry.Project.Particles.Single(particle => particle.Name == "O2-").Id;
        var template = Assert.Single(entry.Project.Parameterizations);
        var invalid = entry.Project with
        {
            Parameterizations =
            [
                template with
                {
                    SiteEnergies = [new SiteEnergyValue(oSite.Id, oxygen, new EnergyEv(101))],
                },
            ],
        };
        var session = ProjectSession.CreateFromLoad(
            new ProjectLoadResult(invalid, []),
            entry.Path,
            null,
            isReadOnly: false,
            lockPath: null,
            new ProjectValidationPipeline());
        using var editor = CreateEditor(session, entry);

        Assert.Contains(
            editor.DiagnosticSummary.Diagnostics,
            diagnostic => diagnostic.Code == ParameterizationDiagnosticCodes.InvalidEnergy);
        Assert.DoesNotContain(
            editor.DiagnosticSummary.Diagnostics,
            diagnostic => diagnostic.Code is EnergyDiagnosticCodes.SiteEnergyOutOfRange
                or EnergyDiagnosticCodes.InvalidSiteEnergy
                or EnergyDiagnosticCodes.ForbiddenSiteEnergy);
    }

    [Fact]
    public async Task NoSitesAndNoUsedParticlesExposeTheHintsAndLinks()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var noSites = entry.Project with
        {
            Model = entry.Project.Model with
            {
                Structure = entry.Project.Model.Structure with { Sites = [] },
            },
        };
        var noSitesSession = ProjectSession.CreateStandalone(noSites, entry.Path);
        using var noSitesEditor = CreateEditor(noSitesSession, entry);
        ModelPath? navigated = null;
        noSitesEditor.NavigationRequested += (_, path) => navigated = path;
        Assert.False(noSitesEditor.HasSites);
        noSitesEditor.OpenSitesCommand.Execute(null);
        Assert.Equal(ModelEditorDomains.CellSite, navigated!.Domain);

        var emptySets = entry.Project with
        {
            Model = entry.Project.Model with
            {
                ParticleSets =
                [
                    .. entry.Project.Model.ParticleSets.Select(set => set with { ParticleIds = [] }),
                ],
            },
        };
        var emptySession = ProjectSession.CreateStandalone(emptySets, entry.Path);
        using var emptyEditor = CreateEditor(emptySession, entry);
        ModelPath? particlePath = null;
        emptyEditor.NavigationRequested += (_, path) => particlePath = path;
        Assert.True(emptyEditor.HasSites);
        Assert.False(emptyEditor.HasUsedParticles);
        Assert.True(emptyEditor.NeedsParticleSetsHint);
        emptyEditor.OpenParticleSetsCommand.Execute(null);
        Assert.Equal(ModelEditorDomains.ParticleSet, particlePath!.Domain);
    }

    [Fact]
    public async Task SearchAndStabilityFiltersChangeThePage()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);

        editor.Matrix.SearchText = "O transition";
        Assert.Single(editor.Matrix.Matrix.Rows);
        editor.Matrix.SearchText = string.Empty;
        editor.Matrix.StabilityFilter = SiteEnergyStabilityFilter.Unstable;
        Assert.Single(editor.Matrix.Matrix.Rows);
        editor.Matrix.StabilityFilter = SiteEnergyStabilityFilter.All;
        editor.Matrix.NonZeroOnly = true;
        Assert.Single(editor.Matrix.Matrix.Rows);
    }

    internal static EnergySiteEnergiesEditorViewModel CreateEditor(
        ProjectWorkspaceEntry entry)
    {
        var clipboard = new RecordingClipboardService();
        var storage = new FakeStorageService();
        return new EnergySiteEnergiesEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            clipboard,
            storage);
    }

    internal static EnergySiteEnergiesEditorViewModel CreateEditor(
        ProjectSession session,
        ProjectWorkspaceEntry source)
    {
        var clipboard = new RecordingClipboardService();
        var storage = new FakeStorageService();
        return new EnergySiteEnergiesEditorViewModel(
            session,
            new ShellRegionsViewModel(),
            clipboard,
            storage);
    }
}
