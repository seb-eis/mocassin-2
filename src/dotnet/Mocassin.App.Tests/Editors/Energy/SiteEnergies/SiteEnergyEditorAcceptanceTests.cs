// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Diagnostics;

namespace Mocassin.App.Tests.Editors.Energy.SiteEnergies;

/// <summary>
/// The 25A3 ceria acceptance: define the ceria site energies through the GUI, exercise cell/row/column/paste/CSV
/// edits, and undo every edit back to the loaded table.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class SiteEnergyEditorAcceptanceTests
{
    [Fact]
    public async Task TemplateSiteEnergiesCanBeAuthoredInTheMatrixAndUndone()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var clipboard = new RecordingClipboardService();
        var storage = new FakeStorageService();
        using var editor = new EnergySiteEnergiesEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            clipboard,
            storage);
        var oSite = entry.Project.Structure.Sites.Single(site => site.Name == "O");
        var transition = entry.Project.Structure.Sites.Single(site => site.Name == "O transition");
        var oxygen = entry.Project.Particles.Single(particle => particle.Name == "O2-").Id;
        var vacancy = entry.Project.Particles.Single(particle => particle.Name == "Vacancy").Id;
        var startUndo = entry.Session.Document.UndoStack.Length;

        editor.Matrix.SelectSite(oSite.Id.Value, oxygen, focus: false);
        editor.Matrix.ClearRowCommand.Execute(null);
        Assert.DoesNotContain(
            Assert.Single(entry.Project.Parameterizations).SiteEnergies,
            item => item.SiteId == oSite.Id);
        Assert.Equal(startUndo + 1, entry.Session.Document.UndoStack.Length);

        editor.Matrix.SelectSite(oSite.Id.Value, oxygen, focus: false);
        Assert.True(editor.Matrix.Commit(editor.Matrix.Matrix.ActiveCell, "-0.5").IsSuccess);
        Assert.Equal(startUndo + 2, entry.Session.Document.UndoStack.Length);
        var template = Assert.Single(entry.Project.Parameterizations);
        var entryValue = Assert.Single(template.SiteEnergies);
        Assert.Equal(oSite.Id, entryValue.SiteId);
        Assert.Equal(oxygen, entryValue.ParticleId);
        Assert.Equal(-0.5, entryValue.Energy.Value);

        editor.Matrix.SelectSite(oSite.Id.Value, oxygen, focus: false);
        editor.Matrix.ClearColumnCommand.Execute(null);
        Assert.Equal(startUndo + 3, entry.Session.Document.UndoStack.Length);
        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal(-0.5, SiteEnergyTable.Value(Assert.Single(entry.Project.Parameterizations), oSite.Id, oxygen), 10);

        clipboard.Text = "0.25\t0\n0\t0";
        editor.Matrix.SelectSite(oSite.Id.Value, oxygen, focus: false);
        await editor.Matrix.PasteCommand.ExecuteAsync(null);
        Assert.Equal(startUndo + 3, entry.Session.Document.UndoStack.Length);
        Assert.Equal(0.25, SiteEnergyTable.Value(Assert.Single(entry.Project.Parameterizations), oSite.Id, oxygen), 10);
        Assert.Equal(0d, SiteEnergyTable.Value(Assert.Single(entry.Project.Parameterizations), transition.Id, vacancy), 10);

        var csv = SiteEnergyCsv.Format(entry.Project, Assert.Single(entry.Project.Parameterizations)).Replace(
            $"{transition.Id.Value:D},O transition,,0,0",
            $"{transition.Id.Value:D},O transition,,0.3,0",
            StringComparison.Ordinal);
        storage.OpenPath = "in.csv";
        storage.Files["in.csv"] = csv;
        await editor.Matrix.ImportCommand.ExecuteAsync(null);
        Assert.NotNull(editor.Matrix.PendingImport);
        editor.Matrix.ApplyImportCommand.Execute(null);
        Assert.Equal(startUndo + 4, entry.Session.Document.UndoStack.Length);
        Assert.Equal(0.3, SiteEnergyTable.Value(Assert.Single(entry.Project.Parameterizations), transition.Id, oxygen), 10);

        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal(0d, SiteEnergyTable.Value(Assert.Single(entry.Project.Parameterizations), transition.Id, oxygen), 10);
        Assert.True(entry.Session.EditCoordinator.Redo());
        Assert.Equal(0.3, SiteEnergyTable.Value(Assert.Single(entry.Project.Parameterizations), transition.Id, oxygen), 10);

        var currentTemplate = Assert.Single(entry.Project.Parameterizations);
        Assert.Empty(SiteEnergyTable.InvalidEntries(entry.Project, currentTemplate));
        Assert.DoesNotContain(
            entry.Session.ValidationCoordinator.Diagnostics,
            diagnostic => diagnostic.Code is EnergyDiagnosticCodes.SiteEnergyOutOfRange
                or EnergyDiagnosticCodes.InvalidSiteEnergy
                or EnergyDiagnosticCodes.ForbiddenSiteEnergy
                or Mocassin.Core.Diagnostics.ParameterizationDiagnosticCodes.InvalidEnergy
                or Mocassin.Core.Diagnostics.ParameterizationDiagnosticCodes.InvalidSiteEnergyTarget);

        while (entry.Session.EditCoordinator.CanUndo)
        {
            entry.Session.EditCoordinator.Undo();
        }

        Assert.False(entry.Session.Document.IsDirty);
        Assert.Equal(-0.5, SiteEnergyTable.Value(Assert.Single(entry.Project.Parameterizations), oSite.Id, oxygen), 10);

        var expected = await ProjectFixtures.LoadCeriaAsync();
        foreach (var site in expected.Project.Structure.Sites)
        {
            foreach (var particle in SiteEnergyTable.UsedParticles(expected.Project))
            {
                Assert.Equal(
                    SiteEnergyTable.Value(Assert.Single(expected.Project.Parameterizations), site.Id, particle),
                    SiteEnergyTable.Value(Assert.Single(entry.Project.Parameterizations), site.Id, particle),
                    10);
            }
        }
    }
}
