// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors.Lattice;
using Mocassin.App.ViewModels.Shell;

namespace Mocassin.App.Tests.Editors.Lattice;

/// <summary>
/// Pins one undo entry per exchange action and selection preservation by object id.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class OccupationExchangeUndoTests
{
    [Fact]
    public async Task AddEditRemoveUndoRedoKeepOneEntryEach()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var editor = new OccupationExchangeEditorViewModel(entry.Session, new ShellRegionsViewModel());
        var start = entry.Session.Document.UndoStack.Length;

        editor.AddCommand.Execute(null);
        Assert.Equal(start + 1, entry.Session.Document.UndoStack.Length);
        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal(2, entry.Project.OccupationExchanges.Length);
        Assert.True(entry.Session.EditCoordinator.Redo());
        Assert.Equal(3, entry.Project.OccupationExchanges.Length);

        var cerium = LatticeTestSupport.CeriumExchange(entry.Project);
        Assert.True(editor.RequestSelection(cerium.Id.Value));
        var detail = Assert.IsType<OccupationExchangeDetailViewModel>(editor.Detail);
        detail.Name = "Cerium reduction";
        Assert.True(detail.ApplyCommand.CanExecute(null));
        detail.ApplyCommand.Execute(null);
        Assert.Equal(start + 2, entry.Session.Document.UndoStack.Length);
        Assert.Equal("Cerium reduction", entry.Project.Find(cerium.Id)!.Name);
        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal("Ce4+ -> Ce3+", entry.Project.Find(cerium.Id)!.Name);
        Assert.True(entry.Session.EditCoordinator.Redo());
        Assert.Equal("Cerium reduction", entry.Project.Find(cerium.Id)!.Name);

        var added = entry.Project.OccupationExchanges.Single(
            exchange => exchange.Name == "Occupation exchange 1");
        Assert.True(editor.RequestSelection(added.Id.Value));
        Assert.True(editor.RemoveCommand.CanExecute(null));
        editor.RemoveCommand.Execute(null);
        Assert.Equal(2, entry.Project.OccupationExchanges.Length);
        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal(3, entry.Project.OccupationExchanges.Length);
        Assert.True(entry.Session.EditCoordinator.Redo());
        Assert.Equal(2, entry.Project.OccupationExchanges.Length);
    }

    [Fact]
    public async Task EditingPreservesSelectionAndOpenDetail()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var editor = new OccupationExchangeEditorViewModel(entry.Session, new ShellRegionsViewModel());
        var exchange = LatticeTestSupport.CeriumExchange(entry.Project);
        Assert.True(editor.RequestSelection(exchange.Id.Value));
        var detail = Assert.IsType<OccupationExchangeDetailViewModel>(editor.Detail);
        detail.Name = "Cerium reduction";
        detail.ApplyCommand.Execute(null);

        Assert.Equal(exchange.Id.Value, editor.Table.SelectedRow?.ObjectId);
        Assert.Same(detail, editor.Detail);
        Assert.Equal("Cerium reduction", detail.Name);
    }

    [Fact]
    public async Task UndoRedoRestoresSelectionByObjectId()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var editor = new OccupationExchangeEditorViewModel(entry.Session, new ShellRegionsViewModel());
        var exchange = LatticeTestSupport.CeriumExchange(entry.Project);
        Assert.True(editor.RequestSelection(exchange.Id.Value));
        var detail = Assert.IsType<OccupationExchangeDetailViewModel>(editor.Detail);
        detail.Name = "Cerium reduction";
        detail.ApplyCommand.Execute(null);

        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal(exchange.Id.Value, editor.Table.SelectedRow?.ObjectId);
        Assert.True(entry.Session.EditCoordinator.Redo());
        Assert.Equal(exchange.Id.Value, editor.Table.SelectedRow?.ObjectId);
    }
}
