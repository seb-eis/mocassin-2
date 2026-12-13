// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors.Lattice;

namespace Mocassin.App.Tests.Editors.Lattice.Dopings;

/// <summary>
/// Pins one undo entry per add, edit, reorder, duplicate, and remove, with selection and detail preservation.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class DopingUndoTests
{
    [Fact]
    public async Task AddEditReorderDuplicateRemoveUndoRedoKeepOneEntryEach()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "lattice", "ceria-hydration.mocprj");
        using var editor = DopingTestSupport.Editor(entry);
        var start = entry.Session.Document.UndoStack.Length;

        editor.AddCommand.Execute(null);
        Assert.Equal(start + 1, entry.Session.Document.UndoStack.Length);
        Assert.Equal(3, entry.Project.Dopings.Length);
        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal(2, entry.Project.Dopings.Length);
        Assert.True(entry.Session.EditCoordinator.Redo());
        Assert.Equal(3, entry.Project.Dopings.Length);

        var target = entry.Project.Dopings.OrderBy(static doping => doping.Priority).First();
        Assert.True(editor.RequestSelection(target.Id.Value));
        var detail = Assert.IsType<DopingDetailViewModel>(editor.Detail);
        detail.Name = "Renamed";
        Assert.True(detail.ApplyCommand.CanExecute(null));
        detail.ApplyCommand.Execute(null);
        Assert.Equal(start + 2, entry.Session.Document.UndoStack.Length);
        Assert.Equal("Renamed", entry.Project.Find(target.Id)!.Name);
        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal(target.Name, entry.Project.Find(target.Id)!.Name);
        Assert.True(entry.Session.EditCoordinator.Redo());
        Assert.Equal("Renamed", entry.Project.Find(target.Id)!.Name);

        var second = entry.Project.Dopings.OrderBy(static doping => doping.Priority).Last();
        Assert.True(editor.RequestSelection(second.Id.Value));
        Assert.True(editor.MoveUpCommand.CanExecute(null));
        editor.MoveUpCommand.Execute(null);
        Assert.Equal(start + 3, entry.Session.Document.UndoStack.Length);
        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.True(entry.Session.EditCoordinator.Redo());

        Assert.True(editor.RequestSelection(target.Id.Value));
        editor.DuplicateCommand.Execute(null);
        Assert.Equal(start + 4, entry.Session.Document.UndoStack.Length);
        Assert.Equal(4, entry.Project.Dopings.Length);
        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal(3, entry.Project.Dopings.Length);

        var added = entry.Project.Dopings.Single(doping => doping.Name == "Doping 1");
        Assert.True(editor.RequestSelection(added.Id.Value));
        Assert.True(editor.RemoveCommand.CanExecute(null));
        editor.RemoveCommand.Execute(null);
        Assert.Equal(start + 4, entry.Session.Document.UndoStack.Length);
        Assert.Equal(2, entry.Project.Dopings.Length);
        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal(3, entry.Project.Dopings.Length);
    }

    [Fact]
    public async Task EditingPreservesSelectionAndOpenDetail()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var editor = DopingTestSupport.Editor(entry);
        var doping = entry.Project.Dopings.Single();
        Assert.True(editor.RequestSelection(doping.Id.Value));
        var detail = Assert.IsType<DopingDetailViewModel>(editor.Detail);

        detail.Name = "Cerium reduction";
        Assert.True(detail.ApplyCommand.CanExecute(null));
        detail.ApplyCommand.Execute(null);

        Assert.Equal(doping.Id.Value, editor.Table.SelectedRow?.ObjectId);
        Assert.Same(detail, editor.Detail);
        Assert.Equal("Cerium reduction", detail.Name);
    }

    [Fact]
    public async Task UndoRedoRestoresPriorityOrderAndSelection()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "lattice", "ceria-hydration.mocprj");
        using var editor = DopingTestSupport.Editor(entry);
        var ordered = entry.Project.Dopings.OrderBy(static doping => doping.Priority).ToArray();
        var second = ordered[1];
        Assert.True(editor.RequestSelection(second.Id.Value));
        editor.MoveUpCommand.Execute(null);
        Assert.Equal(second.Id.Value, editor.Table.SelectedRow?.ObjectId);

        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal(second.Id.Value, editor.Table.SelectedRow?.ObjectId);
        Assert.Equal(
            [ordered[0].Id.Value, second.Id.Value],
            entry.Project.Dopings.OrderBy(static doping => doping.Priority).Select(static doping => doping.Id.Value));

        Assert.True(entry.Session.EditCoordinator.Redo());
        Assert.Equal(
            [second.Id.Value, ordered[0].Id.Value],
            entry.Project.Dopings.OrderBy(static doping => doping.Priority).Select(static doping => doping.Id.Value));
        Assert.Equal(second.Id.Value, editor.Table.SelectedRow?.ObjectId);
    }
}
