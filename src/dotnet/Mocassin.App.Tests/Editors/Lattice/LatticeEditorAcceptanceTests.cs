// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors.Lattice;
using Mocassin.App.ViewModels.Shell;

namespace Mocassin.App.Tests.Editors.Lattice;

/// <summary>
/// The 25B1 acceptance: author and inspect ceria-reduction exchanges through the real store session and undo
/// every edit back to the loaded state. The doping/preview acceptance belongs to 25B2.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class LatticeEditorAcceptanceTests
{
    [Fact]
    public async Task CeriaReductionExchangesCanBeAuthoredInspectedAndUndone()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        var startUndo = entry.Session.Document.UndoStack.Length;

        using (var building = new DefaultBuildingBlockEditorViewModel(
                   entry.Session,
                   new ShellRegionsViewModel()))
        {
            var ce = LatticeTestSupport.Site(entry.Project, "Ce");
            Assert.True(building.RequestSelection(ce.Id.Value));
            var detail = Assert.IsType<BuildingBlockDetailViewModel>(building.Detail);
            Assert.Contains("Ce4+", detail.DefaultText, StringComparison.Ordinal);
            Assert.Equal("Cerium site", detail.SetName);
        }

        using (var editor = new OccupationExchangeEditorViewModel(
                   entry.Session,
                   new ShellRegionsViewModel()))
        {
            var cerium = LatticeTestSupport.CeriumExchange(entry.Project);
            Assert.True(editor.RequestSelection(cerium.Id.Value));
            var detail = Assert.IsType<OccupationExchangeDetailViewModel>(editor.Detail);
            Assert.Contains("1 doping(s)", detail.UsageText, StringComparison.Ordinal);
            detail.Name = "Cerium reduction";
            Assert.True(detail.ApplyCommand.CanExecute(null));
            detail.ApplyCommand.Execute(null);
            Assert.Equal("Cerium reduction", entry.Project.Find(cerium.Id)!.Name);

            editor.AddCommand.Execute(null);
            var added = Assert.Single(
                entry.Project.OccupationExchanges,
                exchange => exchange.Name == "Occupation exchange 1");
            Assert.Equal(added.Id.Value, editor.Table.SelectedRow?.ObjectId);
            Assert.True(editor.RemoveCommand.CanExecute(null));
            editor.RemoveCommand.Execute(null);
            Assert.Equal(2, entry.Project.OccupationExchanges.Length);
        }

        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal(3, entry.Project.OccupationExchanges.Length);
        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal(2, entry.Project.OccupationExchanges.Length);
        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal("Ce4+ -> Ce3+", LatticeTestSupport.CeriumExchange(entry.Project).Name);
        Assert.Equal(startUndo, entry.Session.Document.UndoStack.Length);
    }
}
