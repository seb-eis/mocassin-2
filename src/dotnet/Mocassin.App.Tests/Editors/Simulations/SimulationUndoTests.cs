// SPDX-License-Identifier: MIT

using Mocassin.Core.Ids;
using Mocassin.Core.Model.Simulations;
using Mocassin.Core.Model.Transitions;

namespace Mocassin.App.Tests.Editors.Simulations;

/// <summary>
/// Pins one undo entry per simulation action, selection/detail preservation, and transition order restore.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class SimulationUndoTests
{
    [Fact]
    public async Task AddUpdateDefaultsDuplicateRemoveUndoRedoKeepOneEntryEach()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        using var editor = SimulationTestSupport.Editor(entry);
        var startUndo = entry.Session.Document.UndoStack.Length;

        var newDetail = SimulationTestSupport.NewForm(editor);
        newDetail.Name = "Undo run";
        newDetail.ApplyCommand.Execute(null);
        Assert.Equal(startUndo + 1, entry.Session.Document.UndoStack.Length);
        Assert.Single(entry.Project.Model.Simulations);
        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Empty(entry.Project.Model.Simulations);
        Assert.True(entry.Session.EditCoordinator.Redo());
        Assert.Single(entry.Project.Model.Simulations);

        var simulation = entry.Project.Model.Simulations.Single();
        var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);
        detail.TemperatureText = "900";
        detail.ApplyCommand.Execute(null);
        Assert.Equal(startUndo + 2, entry.Session.Document.UndoStack.Length);
        Assert.Equal(900d, entry.Project.Model.Simulations.Single().TemperatureK);
        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal(1000d, entry.Project.Model.Simulations.Single().TemperatureK);
        Assert.True(entry.Session.EditCoordinator.Redo());
        Assert.Equal(900d, entry.Project.Model.Simulations.Single().TemperatureK);

        detail = Assert.IsType<Mocassin.App.ViewModels.Editors.Simulations.SimulationDetailViewModel>(editor.Detail);
        detail.RestoreDefaultsCommand.Execute(null);
        detail.ApplyCommand.Execute(null);
        Assert.Equal(startUndo + 3, entry.Session.Document.UndoStack.Length);
        Assert.Equal(1000d, entry.Project.Model.Simulations.Single().TemperatureK);

        editor.DuplicateCommand.Execute(null);
        Assert.Equal(startUndo + 4, entry.Session.Document.UndoStack.Length);
        Assert.Equal(2, entry.Project.Model.Simulations.Length);
        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Single(entry.Project.Model.Simulations);
        Assert.True(entry.Session.EditCoordinator.Redo());
        Assert.Equal(2, entry.Project.Model.Simulations.Length);

        var selected = entry.Project.Model.Simulations.First();
        Assert.True(editor.RequestSelection(selected.Id.Value));
        Assert.True(editor.RemoveCommand.CanExecute(null));
        editor.RemoveCommand.Execute(null);
        Assert.Equal(startUndo + 5, entry.Session.Document.UndoStack.Length);
        Assert.Single(entry.Project.Model.Simulations);
        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal(2, entry.Project.Model.Simulations.Length);
    }

    [Fact]
    public async Task EditingPreservesSelectionAndOpenDetail()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        var simulation = SimulationTestSupport.Kinetic(entry.Project, "Preserve");
        var session = await SimulationTestSupport.RevalidatedSessionAsync(
            SimulationTestSupport.WithSimulation(entry.Project, simulation),
            entry.Path);
        using var editor = SimulationTestSupport.Editor(session);
        var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);

        detail.Name = "Preserved";
        detail.ApplyCommand.Execute(null);

        Assert.Equal(simulation.Id.Value, editor.Table.SelectedRow?.ObjectId);
        Assert.Same(detail, editor.Detail);
        Assert.Equal("Preserved", detail.Name);
    }

    [Fact]
    public async Task UndoRedoRestoresTransitionsOrderAndPreviewStaleness()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        var project = SimulationTestSupport.WithKineticTransitions(entry.Project, 2);
        var transitions = project.KineticTransitions;
        var t0 = TransitionRef.From(transitions[0].Id);
        var t1 = TransitionRef.From(transitions[1].Id);
        var simulation = new KineticSimulation
        {
            Id = SimulationId.New(),
            Name = "Transitions undo",
            TransitionIds = [t1, t0],
        };
        var session = await SimulationTestSupport.RevalidatedSessionAsync(
            SimulationTestSupport.WithSimulation(project, simulation),
            entry.Path);
        var fake = await SimulationTestSupport.SuccessfulFakeSourceAsync();
        using var editor = SimulationTestSupport.Editor(session, fake);
        var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);
        await detail.Preview.CompileCommand.ExecuteAsync(null);
        Assert.True(detail.Preview.HasCompiled, detail.Preview.StatusText);

        var optionT1 = detail.TransitionOptions.Single(option => option.Reference == t1);
        optionT1.IsChecked = false;
        optionT1.IsChecked = true;
        detail.ApplyCommand.Execute(null);
        Assert.Equal([t0, t1], session.Project.Model.Simulations.Single().TransitionIds.ToArray());
        Assert.True(detail.Preview.IsStale);

        Assert.True(session.EditCoordinator.Undo());
        Assert.Equal([t1, t0], session.Project.Model.Simulations.Single().TransitionIds.ToArray());
        detail = Assert.IsType<Mocassin.App.ViewModels.Editors.Simulations.SimulationDetailViewModel>(editor.Detail);
        Assert.Equal([t1, t0], detail.StagedTransitions);
        Assert.True(session.EditCoordinator.Redo());
        Assert.Equal([t0, t1], session.Project.Model.Simulations.Single().TransitionIds.ToArray());
    }
}
