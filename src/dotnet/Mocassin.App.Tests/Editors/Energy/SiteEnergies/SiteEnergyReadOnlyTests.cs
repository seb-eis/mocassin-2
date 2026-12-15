// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Energy;
using Mocassin.Core.Units;

namespace Mocassin.App.Tests.Editors.Energy.SiteEnergies;

/// <summary>
/// Pins the read-only site-energy surface: no matrix editing, a gated remove-all, and qualified export.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class SiteEnergyReadOnlyTests
{
    [Fact]
    public async Task CleanReadOnlySessionAllowsExportButNoEdits()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var session = ProjectSession.CreateStandalone(entry.Project, entry.Path, isReadOnly: true);
        using var editor = Create(session, entry);

        Assert.True(editor.IsReadOnly);
        Assert.True(editor.Matrix.Matrix.IsReadOnly);
        Assert.False(editor.Matrix.CanBulkEdit);
        Assert.False(editor.Matrix.RemoveAllInvalidCommand.CanExecute(null));
        Assert.True(editor.Matrix.ExportCommand.CanExecute(null));
        var undoDepth = session.Document.UndoStack.Length;
        editor.Matrix.ClearRowCommand.Execute(null);
        editor.Matrix.ClearColumnCommand.Execute(null);
        editor.Matrix.RemoveAllInvalidCommand.Execute(null);
        Assert.Equal(undoDepth, session.Document.UndoStack.Length);
    }

    [Fact]
    public async Task InvalidReadOnlySessionDisablesExportAndRemoveAllWithoutCallingTheCoordinator()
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
        var session = ProjectSession.CreateStandalone(invalid, entry.Path, isReadOnly: true);
        using var editor = Create(session, entry);

        Assert.True(editor.Matrix.HasInvalidEntries);
        Assert.False(editor.Matrix.CanBulkEdit);
        Assert.False(editor.Matrix.ExportCommand.CanExecute(null));
        Assert.False(editor.Matrix.RemoveAllInvalidCommand.CanExecute(null));
        Assert.False(editor.Matrix.ImportCommand.CanExecute(null));
        Assert.False(editor.Matrix.PasteCommand.CanExecute(null));
        Assert.False(editor.Matrix.ClearRowCommand.CanExecute(null));
    }

    [Fact]
    public async Task ReadOnlyNavigationSelectsTheSiteWithoutEnteringTheMatrix()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var session = ProjectSession.CreateStandalone(entry.Project, entry.Path, isReadOnly: true);
        using var editor = Create(session, entry);
        var oSite = entry.Project.Structure.Sites.Single(site => site.Name == "O");

        var template = Assert.Single(entry.Project.Parameterizations);
        Assert.True(editor.TryNavigate(
            new Mocassin.Core.Diagnostics.ModelPath(
                ModelEditorDomains.Parameterization,
                template.Id.Value,
                $"siteEnergies/{oSite.Id.Value:D}/{entry.Project.Particles.Single(particle => particle.Name == "O2-").Id.Value:D}/energyEv"),
            Mocassin.App.ViewModels.Navigation.NavigationIntent.FocusProperty));

        Assert.Equal(oSite.Id.Value, editor.Matrix.SelectedSiteId);
        Assert.True(editor.Matrix.Matrix.IsReadOnly);
    }

    [Fact]
    public async Task NoTemplateShowsEmptyStateAndDisablesEdits()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var project = entry.Project with { Parameterizations = [] };
        var editableSession = ProjectSession.CreateStandalone(project, entry.Path);
        using var editable = Create(editableSession, entry);

        Assert.False(editable.HasTemplate);
        Assert.False(editable.Matrix.HasTemplate);
        Assert.False(editable.Matrix.CanBulkEdit);
        Assert.False(editable.Matrix.ExportCommand.CanExecute(null));
        Assert.True(editable.CreateTemplateCommand.CanExecute(null));

        var readOnlySession = ProjectSession.CreateStandalone(project, entry.Path, isReadOnly: true);
        using var readOnly = Create(readOnlySession, entry);
        Assert.False(readOnly.HasTemplate);
        Assert.False(readOnly.Matrix.CanBulkEdit);
        Assert.False(readOnly.CreateTemplateCommand.CanExecute(null));
    }

    private static EnergySiteEnergiesEditorViewModel Create(
        ProjectSession session,
        ProjectWorkspaceEntry source) =>
        new(session, new ShellRegionsViewModel(), new RecordingClipboardService(), new FakeStorageService());
}
