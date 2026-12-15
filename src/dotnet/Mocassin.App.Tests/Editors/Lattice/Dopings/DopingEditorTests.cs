// SPDX-License-Identifier: MIT

using Mocassin.App.Composition;
using Mocassin.App.ViewModels.Editors.Lattice;
using Mocassin.App.ViewModels.Shell;

namespace Mocassin.App.Tests.Editors.Lattice.Dopings;

/// <summary>
/// Pins add/duplicate/edit/reorder/delete, the priority rules, and the sequence projection.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class DopingEditorTests
{
    [Fact]
    public async Task AddCreatesADopingAtTheNextPriorityAndSelectsItAsOneUndoEntry()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var editor = DopingTestSupport.Editor(entry);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        editor.AddCommand.Execute(null);

        Assert.Null(editor.LastEditError);
        Assert.Equal(2, entry.Project.Dopings.Length);
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
        var added = Assert.Single(entry.Project.Dopings, doping => doping.Name == "Doping 1");
        Assert.Equal(1, added.Priority);
        var primary = entry.Project.OccupationExchanges[0];
        var oxygen = LatticeTestSupport.OxygenExchange(entry.Project);
        Assert.Equal(primary.Id, added.PrimaryExchangeId);
        Assert.Equal(oxygen.Id, added.DependentExchangeId);
        Assert.True(added.ChargeCompensation);
        Assert.Equal(added.Id.Value, editor.Table.SelectedRow?.ObjectId);
        var detail = Assert.IsType<DopingDetailViewModel>(editor.Detail);
        Assert.True(detail.ChargeCompensation);
        Assert.Equal(oxygen.Id, detail.RawDependentExchangeId);
        Assert.Equal(oxygen.Id, detail.DependentPicker.Selected?.Value);
        Assert.NotEqual("—", detail.RatioText);
        Assert.True(detail.CanApply);
    }

    [Fact]
    public async Task AddFallsBackToAValidUncompensatedDopingWhenNoOpposingExchangeExists()
    {
        var fixture = await LatticeTestSupport.LoadCeriaReductionAsync();
        var single = fixture.Project with
        {
            Model = fixture.Project.Model with
            {
                OccupationExchanges = [LatticeTestSupport.CeriumExchange(fixture.Project)],
                Dopings = [],
            },
        };
        var session = LatticeTestSupport.Session(single, fixture.Path);
        using var editor = DopingTestSupport.Editor(session);
        var undoDepth = session.Document.UndoStack.Length;

        editor.AddCommand.Execute(null);

        Assert.Null(editor.LastEditError);
        Assert.Equal(undoDepth + 1, session.Document.UndoStack.Length);
        var added = Assert.Single(session.Project.Dopings);
        Assert.Null(added.DependentExchangeId);
        Assert.False(added.ChargeCompensation);
        Assert.Equal(added.Id.Value, editor.Table.SelectedRow?.ObjectId);
        var detail = Assert.IsType<DopingDetailViewModel>(editor.Detail);
        Assert.False(detail.ChargeCompensation);
        Assert.Null(detail.RawDependentExchangeId);
        Assert.True(detail.CanApply);
    }

    [Fact]
    public async Task AddRefusesWithoutAnOccupationExchangeAndLeavesTheUndoStackUnchanged()
    {
        var fixture = await LatticeTestSupport.LoadCeriaReductionAsync();
        var noExchanges = fixture.Project with
        {
            Model = fixture.Project.Model with
            {
                OccupationExchanges = [],
            },
        };
        var session = LatticeTestSupport.Session(noExchanges, fixture.Path);
        using var editor = new DopingEditorViewModel(
            session,
            new ShellRegionsViewModel(),
            DopingTestSupport.RealSource(),
            new ProjectModelHasher(),
            new Mocassin.App.Tests.TestSupport.ManualTimeProvider(),
            new Mocassin.App.Tests.TestSupport.InlineUiDispatcher());
        var undoDepth = session.Document.UndoStack.Length;

        editor.AddCommand.Execute(null);

        Assert.Contains("occupation exchange", editor.LastEditError!, StringComparison.OrdinalIgnoreCase);
        Assert.Single(session.Project.Dopings);
        Assert.Equal(undoDepth, session.Document.UndoStack.Length);
    }

    [Fact]
    public async Task DuplicateCopiesTheModelWithANewIdentityUniqueNameAndNextPriorityAsOneUndoEntry()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var editor = DopingTestSupport.Editor(entry);
        var doping = entry.Project.Dopings.Single();
        Assert.True(editor.RequestSelection(doping.Id.Value));
        var undoDepth = entry.Session.Document.UndoStack.Length;

        editor.DuplicateCommand.Execute(null);

        Assert.Equal(2, entry.Project.Dopings.Length);
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
        var copy = Assert.Single(entry.Project.Dopings, candidate => candidate.Name == "Reduce ceria copy");
        Assert.NotEqual(doping.Id, copy.Id);
        Assert.Equal(1, copy.Priority);
        Assert.Equal(doping.PrimaryExchangeId, copy.PrimaryExchangeId);
        Assert.Equal(doping.DependentExchangeId, copy.DependentExchangeId);
        Assert.Equal(doping.ChargeCompensation, copy.ChargeCompensation);
        Assert.Equal(copy.Id.Value, editor.Table.SelectedRow?.ObjectId);

        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Single(entry.Project.Dopings);
        Assert.Equal(doping.Id, entry.Project.Dopings[0].Id);
    }

    [Fact]
    public async Task ApplyEditsNamePriorityPrimaryDependentAndCompensationAsOneUndoEntry()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var editor = DopingTestSupport.Editor(entry);
        var doping = entry.Project.Dopings.Single();
        Assert.True(editor.RequestSelection(doping.Id.Value));
        var detail = Assert.IsType<DopingDetailViewModel>(editor.Detail);
        var undoDepth = entry.Session.Document.UndoStack.Length;
        var oxygen = LatticeTestSupport.OxygenExchange(entry.Project);
        var cerium = LatticeTestSupport.CeriumExchange(entry.Project);

        detail.Name = "Oxygen-led compensation";
        detail.PriorityText = "5";
        detail.PrimaryPicker.Selected = detail.PrimaryPicker.FilteredOptions.Single(
            option => option.Value == oxygen.Id);
        detail.DependentPicker.Selected = detail.DependentPicker.FilteredOptions.Single(
            option => option.Value == cerium.Id);

        Assert.True(detail.ApplyCommand.CanExecute(null));
        var applied = detail.Commit();

        Assert.True(applied.HasChange, $"outcome={applied.Outcome} message={applied.Message} error={detail.ErrorMessage}");
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
        var updated = entry.Project.Find(doping.Id)!;
        Assert.Equal("Oxygen-led compensation", updated.Name);
        Assert.Equal(5, updated.Priority);
        Assert.Equal(oxygen.Id, updated.PrimaryExchangeId);
        Assert.Equal(cerium.Id, updated.DependentExchangeId);
        Assert.True(updated.ChargeCompensation);
        Assert.Equal(doping.Id.Value, editor.Table.SelectedRow?.ObjectId);
    }

    [Fact]
    public async Task PriorityChangeReordersOnlyAfterApplyAndPreservesSelection()
    {
        var entry = await Mocassin.App.Tests.TestSupport.ProjectFixtures.LoadAsync(
            "samples",
            "lattice",
            "ceria-hydration.mocprj");
        using var editor = DopingTestSupport.Editor(entry);
        var first = entry.Project.Dopings.OrderBy(static doping => doping.Priority).First();
        var second = entry.Project.Dopings.OrderBy(static doping => doping.Priority).Last();
        Assert.True(editor.RequestSelection(first.Id.Value));
        var detail = Assert.IsType<DopingDetailViewModel>(editor.Detail);

        detail.PriorityText = "5";

        Assert.Equal(
            [first.Id.Value, second.Id.Value],
            editor.Table.Rows.Select(static row => row.ObjectId).ToArray());
        Assert.True(detail.ApplyCommand.CanExecute(null));
        detail.ApplyCommand.Execute(null);

        Assert.Equal(
            [second.Id.Value, first.Id.Value],
            editor.Table.Rows.Select(static row => row.ObjectId).ToArray());
        Assert.Equal(first.Id.Value, editor.Table.SelectedRow?.ObjectId);
    }

    [Fact]
    public async Task MoveUpAndMoveDownRenumberPrioritiesAsOneUndoEntryAndPreserveSelection()
    {
        var entry = await Mocassin.App.Tests.TestSupport.ProjectFixtures.LoadAsync(
            "samples",
            "lattice",
            "ceria-hydration.mocprj");
        using var editor = DopingTestSupport.Editor(entry);
        var ordered = entry.Project.Dopings.OrderBy(static doping => doping.Priority).ToArray();
        var second = ordered[1];
        Assert.True(editor.RequestSelection(second.Id.Value));
        var undoDepth = entry.Session.Document.UndoStack.Length;

        Assert.True(editor.MoveUpCommand.CanExecute(null));
        editor.MoveUpCommand.Execute(null);

        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
        Assert.Equal(second.Id.Value, editor.Table.SelectedRow?.ObjectId);
        Assert.Equal(
            [second.Id.Value, ordered[0].Id.Value],
            entry.Project.Dopings.OrderBy(static doping => doping.Priority).Select(static doping => doping.Id.Value));
        Assert.Equal([0, 1], entry.Project.Dopings.OrderBy(static doping => doping.Priority).Select(static doping => doping.Priority));

        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal(
            [ordered[0].Id.Value, second.Id.Value],
            entry.Project.Dopings.OrderBy(static doping => doping.Priority).Select(static doping => doping.Id.Value));
    }

    [Fact]
    public async Task SequenceListsDopingsInPriorityOrderWithTheRequiredCompensationRatio()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var editor = DopingTestSupport.Editor(entry);
        var auxiliary = Assert.IsType<DopingEditorAuxiliaryViewModel>(editor.Auxiliary);
        var row = Assert.Single(auxiliary.Sequence.Rows);

        Assert.Equal("0", row.PriorityText);
        Assert.Equal("Reduce ceria", row.Name);
        Assert.Contains("0.5", row.RatioText, StringComparison.Ordinal);
        Assert.Contains("2 primary : 1 dependent", row.RatioText, StringComparison.Ordinal);
        Assert.Equal("not previewed", row.AppliedText);
    }

    [Fact]
    public async Task DeleteOfAnUnreferencedDopingIsOneUndoEntry()
    {
        var entry = await Mocassin.App.Tests.TestSupport.ProjectFixtures.LoadAsync(
            "samples",
            "lattice",
            "ceria-hydration.mocprj");
        using var editor = DopingTestSupport.Editor(entry);
        var doping = entry.Project.Dopings.OrderBy(static value => value.Priority).First();
        Assert.True(editor.RequestSelection(doping.Id.Value));
        var undoDepth = entry.Session.Document.UndoStack.Length;

        Assert.True(editor.RemoveCommand.CanExecute(null));
        editor.RemoveCommand.Execute(null);

        Assert.Single(entry.Project.Dopings);
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
        Assert.DoesNotContain(entry.Project.Dopings, candidate => candidate.Id == doping.Id);
    }
}
