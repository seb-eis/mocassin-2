// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Editing;

namespace Mocassin.App.Tests.Editors.Energy.SiteEnergies;

/// <summary>
/// Pins the local-cell skip path's diagnostics/commands refresh and the Saved/Replaced/pending-import rules.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class SiteEnergyRefreshTests
{
    [Fact]
    public async Task LocalCellCommitRefreshesDiagnosticsAndCommandsWithoutReload()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = Create(entry);
        var oSite = entry.Project.Structure.Sites.Single(site => site.Name == "O");
        var oxygen = entry.Project.Particles.Single(particle => particle.Name == "O2-").Id;
        editor.Matrix.SelectSite(oSite.Id.Value, oxygen, focus: false);
        var diagnosticEvents = 0;
        var commandEvents = 0;
        var contentEvents = 0;
        var tableRow = editor.Table.Rows[0];
        editor.DiagnosticSummary.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(editor.DiagnosticSummary.Diagnostics))
            {
                diagnosticEvents++;
            }
        };
        editor.ShowUsagesCommand.CanExecuteChanged += (_, _) => commandEvents++;
        editor.Matrix.Matrix.ContentChanged += (_, _) => contentEvents++;

        editor.Matrix.Commit(editor.Matrix.Matrix.ActiveCell, "0.25");

        Assert.True(diagnosticEvents > 0);
        Assert.True(commandEvents > 0);
        Assert.Equal(0, contentEvents);
        Assert.Same(tableRow, editor.Table.Rows[0]);
    }

    [Fact]
    public async Task SavedDoesNotRebuildAndReplacedClearsTheMatrix()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = Create(entry);
        var contentEvents = 0;
        editor.Matrix.Matrix.ContentChanged += (_, _) => contentEvents++;

        entry.Session.Document.MarkSaved();
        entry.Session.EditCoordinator.NotifySaved();
        Assert.Equal(0, contentEvents);

        var template = Assert.Single(entry.Project.Parameterizations);
        var replacement = entry.Project with
        {
            Parameterizations = [template with { SiteEnergies = [] }],
        };
        entry.Session.Document = new ProjectDocument(replacement);
        entry.Session.EditCoordinator.ReplaceDocument(entry.Session.Document, canEdit: true);
        Assert.True(contentEvents > 0);
        Assert.Empty(Assert.Single(editor.Session.Project.Parameterizations).SiteEnergies);
    }

    [Fact]
    public async Task EditedUndoAndRedoPreserveTheSelectedSiteAndParticle()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = Create(entry);
        var oSite = entry.Project.Structure.Sites.Single(site => site.Name == "O");
        var oxygen = entry.Project.Particles.Single(particle => particle.Name == "O2-").Id;
        editor.Matrix.SelectSite(oSite.Id.Value, oxygen, focus: false);

        entry.Session.EditCoordinator.Apply(
            "Change cutoff",
            (projectEditor, project) => projectEditor.SetStableEnvironmentCutoff(
                project,
                new Mocassin.Core.Units.LengthAngstrom(3.1)));
        Assert.Equal(oSite.Id.Value, editor.Matrix.SelectedSiteId);
        Assert.Equal(oxygen, editor.Matrix.ActiveParticleId);

        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal(oSite.Id.Value, editor.Matrix.SelectedSiteId);
        Assert.Equal(oxygen, editor.Matrix.ActiveParticleId);

        Assert.True(entry.Session.EditCoordinator.Redo());
        Assert.Equal(oSite.Id.Value, editor.Matrix.SelectedSiteId);
        Assert.Equal(oxygen, editor.Matrix.ActiveParticleId);
    }

    [Fact]
    public async Task PendingImportIsDiscardedByALocalCellCommit()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var storage = new FakeStorageService
        {
            OpenPath = "in.csv",
            Files = { ["in.csv"] = SiteEnergyCsv.Format(entry.Project, Assert.Single(entry.Project.Parameterizations)) },
        };
        using var editor = new EnergySiteEnergiesEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            new RecordingClipboardService(),
            storage);
        await editor.Matrix.ImportCommand.ExecuteAsync(null);
        Assert.NotNull(editor.Matrix.PendingImport);
        var oSite = entry.Project.Structure.Sites.Single(site => site.Name == "O");
        var oxygen = entry.Project.Particles.Single(particle => particle.Name == "O2-").Id;
        editor.Matrix.SelectSite(oSite.Id.Value, oxygen, focus: false);

        Assert.True(editor.Matrix.Commit(editor.Matrix.Matrix.ActiveCell, "0.25").IsSuccess);

        Assert.Null(editor.Matrix.PendingImport);
    }

    [Fact]
    public async Task PendingImportIsDiscardedByAForeignEdit()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var storage = new FakeStorageService
        {
            OpenPath = "in.csv",
            Files = { ["in.csv"] = SiteEnergyCsv.Format(entry.Project, Assert.Single(entry.Project.Parameterizations)) },
        };
        using var editor = new EnergySiteEnergiesEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            new RecordingClipboardService(),
            storage);
        await editor.Matrix.ImportCommand.ExecuteAsync(null);
        Assert.NotNull(editor.Matrix.PendingImport);

        entry.Session.EditCoordinator.Apply(
            "Change cutoff",
            (projectEditor, project) => projectEditor.SetStableEnvironmentCutoff(
                project,
                new Mocassin.Core.Units.LengthAngstrom(3.1)));

        Assert.Null(editor.Matrix.PendingImport);
    }

    private static EnergySiteEnergiesEditorViewModel Create(ProjectWorkspaceEntry entry) =>
        new(
            entry.Session,
            new ShellRegionsViewModel(),
            new RecordingClipboardService(),
            new FakeStorageService());
}
