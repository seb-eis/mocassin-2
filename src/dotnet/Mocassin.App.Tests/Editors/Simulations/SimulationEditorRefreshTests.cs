// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editing;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Simulations;
using Mocassin.Core.Model.Transitions;

namespace Mocassin.App.Tests.Editors.Simulations;

/// <summary>
/// Pins the cross-editor dependency banner, option refresh, preview staleness, and validation-note hook.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class SimulationEditorRefreshTests
{
    [Fact]
    public async Task TransitionSiteOrParticleChangeShowsDependencyBannerAndRefreshesTransitionRows()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        var simulation = SimulationTestSupport.Kinetic(entry.Project, "Dependency");
        var project = SimulationTestSupport.WithSimulation(entry.Project, simulation);
        var session = await SimulationTestSupport.RevalidatedSessionAsync(project, entry.Path);
        var fake = await SimulationTestSupport.SuccessfulFakeSourceAsync();
        using var editor = SimulationTestSupport.Editor(session, fake);
        var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);
        await detail.Preview.CompileCommand.ExecuteAsync(null);
        Assert.True(detail.Preview.HasCompiled, detail.Preview.StatusText + " " + string.Join(",", detail.Preview.Diagnostics.Select(row => row.Code + ":" + row.Message)));

        var transition = session.Project.KineticTransitions[0];
        var result = session.EditCoordinator.Apply(
            "Rename transition",
            (projectEditor, current) => projectEditor.UpdateKineticTransition(
                current,
                transition with { Name = "O migration renamed" }));
        Assert.Equal(EditApplyOutcome.Applied, result.Outcome);

        Assert.True(detail.HasDependencyChangedMessage);
        Assert.Contains("A transition, site, or particle definition", detail.DependencyChangedMessage, StringComparison.Ordinal);
        Assert.Contains(detail.TransitionOptions, option => option.Name == "O migration renamed");
        Assert.True(detail.Preview.IsStale);
        Assert.False(detail.Preview.HasCompiled);
    }

    [Fact]
    public async Task ForeignSimulationEditRefreshesOptionsAndMarksPreviewStale()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        var project = SimulationTestSupport.WithKineticTransitions(entry.Project, 2);
        var transitions = project.KineticTransitions;
        var selected = new KineticSimulation
        {
            Id = SimulationId.New(),
            Name = "Selected",
            TransitionIds = [TransitionRef.From(transitions[0].Id)],
        };
        var foreign = new KineticSimulation
        {
            Id = SimulationId.New(),
            Name = "Foreign",
            TransitionIds = [TransitionRef.From(transitions[1].Id)],
        };
        project = SimulationTestSupport.WithSimulations(project, [selected, foreign]);
        var session = await SimulationTestSupport.RevalidatedSessionAsync(project, entry.Path);
        var fake = await SimulationTestSupport.SuccessfulFakeSourceAsync();
        using var editor = SimulationTestSupport.Editor(session, fake);
        var detail = SimulationTestSupport.SelectSimulation(editor, selected.Id);
        await detail.Preview.CompileCommand.ExecuteAsync(null);
        Assert.True(detail.Preview.HasCompiled, detail.Preview.StatusText + " " + string.Join(",", detail.Preview.Diagnostics.Select(row => row.Code + ":" + row.Message)));
        Assert.Equal(1, detail.TransitionOptions[0].UsageCount);

        var result = session.EditCoordinator.Apply(
            "Edit foreign simulation",
            (projectEditor, current) => projectEditor.UpdateSimulation(
                current,
                foreign with { TransitionIds = [TransitionRef.From(transitions[0].Id)] }));
        Assert.Equal(EditApplyOutcome.Applied, result.Outcome);

        Assert.False(detail.HasDependencyChangedMessage);
        Assert.True(detail.Preview.IsStale);
        Assert.False(detail.Preview.HasCompiled);
        Assert.Equal(2, detail.TransitionOptions[0].UsageCount);
        Assert.Equal(selected.Id.Value, editor.Table.SelectedRow?.ObjectId);
    }

    [Fact]
    public async Task SavedDoesNotRebuildOrInvalidateTheCompiledPreview()
    {
        var entry = await SimulationTestSupport.LoadJobSampleAsync();
        var simulation = entry.Project.Model.Simulations.Single();
        using var editor = SimulationTestSupport.Editor(entry);
        var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);
        await detail.Preview.CompileCommand.ExecuteAsync(null);
        Assert.True(detail.Preview.HasCompiled, detail.Preview.StatusText + " " + string.Join(",", detail.Preview.Diagnostics.Select(row => row.Code + ":" + row.Message)));
        var row = editor.Table.Rows.Single();

        entry.Session.Document.MarkSaved();
        entry.Session.EditCoordinator.NotifySaved();

        Assert.Same(detail, editor.Detail);
        Assert.Same(row, editor.Table.Rows.Single());
        Assert.True(detail.Preview.HasCompiled, detail.Preview.StatusText + " " + string.Join(",", detail.Preview.Diagnostics.Select(row => row.Code + ":" + row.Message)));
        Assert.False(detail.Preview.IsStale);
        Assert.Equal("Compiled.", detail.Preview.StatusText);
    }

    [Fact]
    public async Task ValidationChangeRefreshesSim003Sim038AndSim039Notes()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        var empty = SimulationTestSupport.Kinetic(entry.Project, "No transitions") with
        {
            TransitionIds = [],
        };
        var session = SimulationTestSupport.CreateStandalone(
            SimulationTestSupport.WithSimulation(entry.Project, empty),
            entry.Path);
        using (var editor = SimulationTestSupport.Editor(session))
        {
            var detail = SimulationTestSupport.SelectSimulation(editor, empty.Id);
            Assert.Empty(detail.Sim003Message);
            await session.ValidationCoordinator.RevalidateAsync();
            Assert.Contains("SIM003", detail.Sim003Message, StringComparison.Ordinal);
        }

        var modifiedStateChanges = entry.Project.StateChanges
            .Select(candidate => candidate.Id == entry.Project.StateChanges[0].Id
                ? candidate with { DonorParticleId = ParticleId.Void }
                : candidate)
            .ToArray();
        var noMobile = SimulationTestSupport.Kinetic(entry.Project, "No mobile");
        var project = SimulationTestSupport.WithSimulation(
            entry.Project with
            {
                Model = entry.Project.Model with { StateChanges = [.. modifiedStateChanges] },
            },
            noMobile);
        var noMobileSession = SimulationTestSupport.CreateStandalone(project, entry.Path);
        using (var editor = SimulationTestSupport.Editor(noMobileSession))
        {
            var detail = SimulationTestSupport.SelectSimulation(editor, noMobile.Id);
            await noMobileSession.ValidationCoordinator.RevalidateAsync();
            Assert.Contains("SIM039", detail.Sim039Message, StringComparison.Ordinal);
            detail.RefreshValidationNotes(
            [
                new Diagnostic(
                    "SIM038",
                    DiagnosticSeverity.Warning,
                    "No mobile start particle.",
                    new ModelPath("simulation", noMobile.Id.Value, "transitionIds")),
            ]);
            Assert.Contains("SIM038", detail.Sim038Message, StringComparison.Ordinal);
        }
    }
}
