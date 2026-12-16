// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Model.Simulations;
using Mocassin.Core.Model.Transitions;
using Mocassin.Core.Ids;

namespace Mocassin.App.Tests.Editors.Simulations;

/// <summary>
/// Pins the simulation editor operations: add, duplicate, apply, remove, inspect, and new-form revert.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class SimulationEditorTests
{
    [Fact]
    public async Task AddSelectsTheNewSimulationAndUndoRemovesIt()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        using var editor = SimulationTestSupport.Editor(entry);
        var startUndo = entry.Session.Document.UndoStack.Length;
        var detail = SimulationTestSupport.NewForm(editor);
        detail.Name = "Added";

        Assert.True(detail.ApplyCommand.CanExecute(null));
        detail.ApplyCommand.Execute(null);

        var simulation = Assert.Single(entry.Project.Model.Simulations);
        Assert.Equal(simulation.Id.Value, editor.Table.SelectedRow?.ObjectId);
        Assert.Equal(startUndo + 1, entry.Session.Document.UndoStack.Length);
        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Empty(entry.Project.Model.Simulations);
        Assert.Equal(startUndo, entry.Session.Document.UndoStack.Length);
    }

    [Fact]
    public async Task DuplicateCopiesSettingsAndTransitionOrderWithUniqueNameAndReverseOrderIsPreserved()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        var project = SimulationTestSupport.WithKineticTransitions(entry.Project, 3);
        var transitions = project.KineticTransitions;
        var source = new KineticSimulation
        {
            Id = SimulationId.New(),
            Name = "Source",
            TemperatureK = 800d,
            JobCount = 8,
            TransitionIds =
            [
                TransitionRef.From(transitions[2].Id),
                TransitionRef.From(transitions[0].Id),
                TransitionRef.From(transitions[1].Id),
            ],
        };
        var session = await SimulationTestSupport.RevalidatedSessionAsync(
            SimulationTestSupport.WithSimulation(project, source),
            entry.Path);
        using var editor = SimulationTestSupport.Editor(session);
        SimulationTestSupport.SelectSimulation(editor, source.Id);

        editor.DuplicateCommand.Execute(null);

        Assert.Equal(2, session.Project.Model.Simulations.Length);
        var copy = session.Project.Model.Simulations.Single(candidate => candidate.Id != source.Id);
        Assert.NotEqual(copy.Name, source.Name);
        Assert.Equal(800d, copy.TemperatureK);
        Assert.Equal(8, copy.JobCount);
        Assert.Equal(source.TransitionIds, copy.TransitionIds);
        Assert.Equal(copy.Id.Value, editor.Table.SelectedRow?.ObjectId);
    }

    [Fact]
    public async Task ApplyEditsCommonKmcAndMmcSettingsAndTransitionsAsOneUndoEntry()
    {
        var kmcEntry = await SimulationTestSupport.LoadKmcAsync();
        var kmc = SimulationTestSupport.Kinetic(kmcEntry.Project, "KMC edit");
        var kmcSession = await SimulationTestSupport.RevalidatedSessionAsync(
            SimulationTestSupport.WithSimulation(kmcEntry.Project, kmc),
            kmcEntry.Path);
        using (var editor = SimulationTestSupport.Editor(kmcSession))
        {
            var detail = SimulationTestSupport.SelectSimulation(editor, kmc.Id);
            var startUndo = kmcSession.Document.UndoStack.Length;
            detail.Name = "KMC edited";
            detail.TemperatureText = "900";
            detail.PreRunMcspText = "200";
            detail.TransitionOptions[0].IsChecked = false;
            detail.TransitionOptions[0].IsChecked = true;
            detail.ApplyCommand.Execute(null);
            var updated = Assert.IsType<KineticSimulation>(kmcSession.Project.Model.Simulations.Single());
            Assert.Equal("KMC edited", updated.Name);
            Assert.Equal(900d, updated.TemperatureK);
            Assert.Equal(200, updated.PreRunMcsp);
            Assert.Single(updated.TransitionIds);
            Assert.Equal(startUndo + 1, kmcSession.Document.UndoStack.Length);
        }

        var mmcEntry = await SimulationTestSupport.LoadMmcAsync();
        var mmc = SimulationTestSupport.Metropolis(mmcEntry.Project, "MMC edit");
        var mmcSession = await SimulationTestSupport.RevalidatedSessionAsync(
            SimulationTestSupport.WithSimulation(mmcEntry.Project, mmc),
            mmcEntry.Path);
        using (var editor = SimulationTestSupport.Editor(mmcSession))
        {
            var detail = SimulationTestSupport.SelectSimulation(editor, mmc.Id);
            var startUndo = mmcSession.Document.UndoStack.Length;
            detail.Name = "MMC edited";
            detail.BreakToleranceText = "0.05";
            detail.BreakSampleLengthText = "500";
            detail.ApplyCommand.Execute(null);
            var updated = Assert.IsType<MetropolisSimulation>(mmcSession.Project.Model.Simulations.Single());
            Assert.Equal("MMC edited", updated.Name);
            Assert.Equal(0.05d, updated.BreakTolerance);
            Assert.Equal(500, updated.BreakSampleLengthMcsp);
            Assert.Single(updated.TransitionIds);
            Assert.Equal(startUndo + 1, mmcSession.Document.UndoStack.Length);
        }
    }

    [Fact]
    public async Task RemoveOfUnreferencedSimulationIsOneUndoEntry()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        var simulation = SimulationTestSupport.Kinetic(entry.Project, "Removable");
        var session = await SimulationTestSupport.RevalidatedSessionAsync(
            SimulationTestSupport.WithSimulation(entry.Project, simulation),
            entry.Path);
        using var editor = SimulationTestSupport.Editor(session);
        SimulationTestSupport.SelectSimulation(editor, simulation.Id);
        var startUndo = session.Document.UndoStack.Length;

        Assert.True(editor.RemoveCommand.CanExecute(null));
        editor.RemoveCommand.Execute(null);

        Assert.Empty(session.Project.Model.Simulations);
        Assert.Equal(startUndo + 1, session.Document.UndoStack.Length);
        Assert.True(session.EditCoordinator.Undo());
        Assert.Single(session.Project.Model.Simulations);
    }

    [Fact]
    public async Task SelectionInspectorAndUsageSummariesShowKindSettingsAndDependents()
    {
        var entry = await SimulationTestSupport.LoadJobSampleAsync();
        var simulation = entry.Project.Model.Simulations.Single();
        using var editor = SimulationTestSupport.Editor(entry);
        SimulationTestSupport.SelectSimulation(editor, simulation.Id);

        var inspector = Assert.IsType<InspectorSummaryViewModel>(editor.CreateInspector());
        Assert.Contains(inspector.Details, line => line.Contains("Kind: KMC", StringComparison.Ordinal));
        Assert.Contains(inspector.Details, line => line.Contains("Temperature: 773", StringComparison.Ordinal));
        Assert.Contains(inspector.Details, line => line.Contains("Job templates: 1", StringComparison.Ordinal));
        Assert.Contains(inspector.Details, line => line.Contains("Assigned transitions: 1", StringComparison.Ordinal));
        Assert.Contains(
            inspector.Details,
            line => line.Contains("Ceria temperature and doping sweep", StringComparison.Ordinal));

        var row = editor.Table.SelectedRow!;
        Assert.Equal("KMC", row.Cells[1].Text);
        Assert.Equal("1", row.Cells[4].Text);
        Assert.Equal("1", row.Cells[6].Text);
    }

    [Fact]
    public async Task NewFormRevertLeavesProjectUndoAndSelectionUnchanged()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        using var editor = SimulationTestSupport.Editor(entry);
        var detail = SimulationTestSupport.NewForm(editor);
        var project = entry.Project;
        var undoDepth = entry.Session.Document.UndoStack.Length;
        detail.Name = "Draft";
        detail.TemperatureText = "500";

        detail.RevertCommand.Execute(null);

        Assert.Equal("Simulation 1", detail.Name);
        Assert.Equal("1000", detail.TemperatureText);
        Assert.True(detail.IsNew);
        Assert.Same(project, entry.Session.Project);
        Assert.Equal(undoDepth, entry.Session.Document.UndoStack.Length);
        Assert.Null(editor.Table.SelectedRow);
    }
}
