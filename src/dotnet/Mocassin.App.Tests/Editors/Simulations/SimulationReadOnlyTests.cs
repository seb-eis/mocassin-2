// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Projects;

namespace Mocassin.App.Tests.Editors.Simulations;

/// <summary>
/// Pins the read-only simulation path: every edit path is disabled, forced edits return ReadOnly, and the
/// advisory preview remains available.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class SimulationReadOnlyTests
{
    [Fact]
    public async Task ReadOnlyDisablesEverySimulationEditPathButKeepsAdvisoryPreviewAvailable()
    {
        var entry = await SimulationTestSupport.LoadJobSampleAsync();
        var simulation = entry.Project.Model.Simulations.Single();
        var session = ProjectSession.CreateStandalone(entry.Project, entry.Path, isReadOnly: true);
        using var editor = SimulationTestSupport.Editor(session);
        var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);

        Assert.True(editor.IsReadOnly);
        Assert.False(editor.AddCommand.CanExecute(null));
        Assert.False(editor.RemoveCommand.CanExecute(null));
        Assert.False(editor.DuplicateCommand.CanExecute(null));
        Assert.False(detail.CanEditForm);
        Assert.False(detail.ApplyCommand.CanExecute(null));
        Assert.False(detail.RevertCommand.CanExecute(null));
        Assert.False(detail.RestoreDefaultsCommand.CanExecute(null));
        Assert.False(detail.SelectAllTransitionsCommand.CanExecute(null));
        Assert.False(detail.SelectNoneTransitionsCommand.CanExecute(null));
        Assert.False(detail.CreateJobTemplateCommand.CanExecute(null));
        Assert.False(detail.Preview.CreateJobTemplateCommand.CanExecute(null));

        var before = detail.StagedTransitions.ToArray();
        detail.TransitionOptions[0].IsChecked = !detail.TransitionOptions[0].IsChecked;
        Assert.Equal(before, detail.StagedTransitions);

        Assert.True(detail.Preview.CompileCommand.CanExecute(null));
        await detail.Preview.CompileCommand.ExecuteAsync(null);
        Assert.True(detail.Preview.HasCompiled);
        Assert.Equal(12, detail.Preview.JobCountDefault);
    }

    [Fact]
    public async Task ForcedApplyAndCreateTemplateReturnReadOnlyAndLeaveUndoUntouched()
    {
        var entry = await SimulationTestSupport.LoadJobSampleAsync();
        var simulation = entry.Project.Model.Simulations.Single();
        var session = ProjectSession.CreateStandalone(entry.Project, entry.Path, isReadOnly: true);
        var undoDepth = session.Document.UndoStack.Length;
        using var editor = SimulationTestSupport.Editor(session);
        var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);
        detail.Name = "Forbidden";

        var result = detail.Commit();
        Assert.Equal(EditApplyOutcome.ReadOnly, result.Outcome);
        Assert.Equal(undoDepth, session.Document.UndoStack.Length);
        Assert.False(session.Document.IsDirty);

        var templateResult = session.EditCoordinator.Apply(
            "Create job template",
            (projectEditor, project) => projectEditor.AddJobTemplate(
                project,
                SimulationTestSupport.MinimalTemplate(simulation, "Forbidden template")));
        Assert.Equal(EditApplyOutcome.ReadOnly, templateResult.Outcome);
        Assert.Equal(undoDepth, session.Document.UndoStack.Length);
        Assert.Single(session.Project.JobTemplates);
    }
}
