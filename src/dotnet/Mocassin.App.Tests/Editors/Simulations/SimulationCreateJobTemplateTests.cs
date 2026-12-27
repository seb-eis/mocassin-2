// SPDX-License-Identifier: MIT

using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;

namespace Mocassin.App.Tests.Editors.Simulations;

[Trait("Tier", "PR-fast")]
public sealed class SimulationCreateJobTemplateTests
{
    [Fact]
    public async Task CreateJobTemplateCreatesMinimalValidTemplateRaisesNavigationAndUndoes()
    {
        var entry = await SimulationTestSupport.LoadJobSampleAsync();
        var simulation = entry.Project.Model.Simulations.Single();
        using var editor = SimulationTestSupport.Editor(entry);
        var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);
        ModelPath? navigated = null;
        editor.NavigationRequested += (_, path) => navigated = path;
        var before = entry.Project.JobTemplates.Length;
        var undo = entry.Session.Document.UndoStack.Length;

        await detail.Preview.CreateJobTemplateCommand.ExecuteAsync(null);

        Assert.Equal(before + 1, entry.Project.JobTemplates.Length);
        var created = entry.Project.JobTemplates.Single(t => t.Name == "O migration 773 K jobs");
        Assert.Equal(undo + 1, entry.Session.Document.UndoStack.Length);
        Assert.NotNull(navigated);
        Assert.Equal("jobTemplate", navigated!.Domain);
        Assert.Equal(created.Id.Value, navigated.ObjectId);
        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal(before, entry.Project.JobTemplates.Length);
    }

    [Fact]
    public async Task CreateJobTemplateUsesUniqueNameAndDisablesForNewFormAndReadOnly()
    {
        var entry = await SimulationTestSupport.LoadJobSampleAsync();
        var simulation = entry.Project.Model.Simulations.Single();
        var existingName = $"{simulation.Name} jobs";
        var duplicate = new Mocassin.Core.Model.Jobs.JobTemplate(JobTemplateId.New(), existingName)
        {
            Collections =
            [
                new Mocassin.Core.Model.Jobs.JobCollection(
                    JobCollectionId.New(),
                    "Default",
                    simulation.Id,
                    Configs: [new Mocassin.Core.Model.Jobs.JobConfig(JobConfigId.New(), "Default", new Mocassin.Core.Model.Jobs.LatticeRequest(10, 10, 10), Dopings: [])]),
            ],
        };
        var project = entry.Project with { JobTemplates = [.. entry.Project.JobTemplates, duplicate] };
        var session = await SimulationTestSupport.RevalidatedSessionAsync(project, entry.Path);
        using var editor = SimulationTestSupport.Editor(session);
        var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);
        await detail.Preview.CreateJobTemplateCommand.ExecuteAsync(null);
        Assert.Contains(session.Project.JobTemplates, template => template.Name == existingName + " 2");

        editor.AddCommand.Execute(null);
        var newForm = Assert.IsType<Mocassin.App.ViewModels.Editors.Simulations.SimulationDetailViewModel>(editor.Detail);
        Assert.False(newForm.Preview.CreateJobTemplateCommand.CanExecute(null));
        var readOnly = Mocassin.App.ViewModels.Projects.ProjectSession.CreateStandalone(
            entry.Project,
            entry.Path,
            isReadOnly: true);
        using var roEditor = SimulationTestSupport.Editor(readOnly);
        var roDetail = SimulationTestSupport.SelectSimulation(roEditor, simulation.Id);
        Assert.False(roDetail.Preview.CreateJobTemplateCommand.CanExecute(null));
    }
}
