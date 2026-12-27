// SPDX-License-Identifier: MIT

using Microsoft.Extensions.DependencyInjection;
using Mocassin.App.Composition;
using Mocassin.App.Tests.Editors.JobTemplates;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Documents;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.JobTemplates;
using Mocassin.App.ViewModels.Editors.Simulations;
using Mocassin.App.ViewModels.Editors.Usage;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;
using Mocassin.Core.Project;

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
        var duplicate = new JobTemplate(JobTemplateId.New(), existingName)
        {
            Collections =
            [
                new JobCollection(
                    JobCollectionId.New(),
                    "Default",
                    simulation.Id,
                    Configs: [new JobConfig(JobConfigId.New(), "Default", new LatticeRequest(10, 10, 10), Dopings: [])]),
            ],
        };
        var project = entry.Project with { JobTemplates = [.. entry.Project.JobTemplates, duplicate] };
        var session = await SimulationTestSupport.RevalidatedSessionAsync(project, entry.Path);
        using var editor = SimulationTestSupport.Editor(session);
        var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);
        await detail.Preview.CreateJobTemplateCommand.ExecuteAsync(null);
        Assert.Contains(session.Project.JobTemplates, template => template.Name == existingName + " 2");

        editor.AddCommand.Execute(null);
        var newForm = Assert.IsType<SimulationDetailViewModel>(editor.Detail);
        Assert.False(newForm.Preview.CreateJobTemplateCommand.CanExecute(null));
        var readOnly = ProjectSession.CreateStandalone(
            entry.Project,
            entry.Path,
            isReadOnly: true);
        using var roEditor = SimulationTestSupport.Editor(readOnly);
        var roDetail = SimulationTestSupport.SelectSimulation(roEditor, simulation.Id);
        Assert.False(roDetail.Preview.CreateJobTemplateCommand.CanExecute(null));
    }

    [Fact]
    public async Task CreateJobTemplateDisabledForNewSimulationReadOnlyAndForcedCallsAreNoOps()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "simulations", "ceria-kmc.mocprj");
        var simulation = entry.Project.Model.Simulations.Single();
        using (var editor = SimulationTestSupport.Editor(entry))
        {
            var newForm = SimulationTestSupport.NewForm(editor);
            var hash = ProjectHasher.ComputeDocument(entry.Project);
            var undo = entry.Session.Document.UndoStack.Length;
            Assert.False(newForm.Preview.CreateJobTemplateCommand.CanExecute(null));
            Assert.False(newForm.CreateJobTemplateCommand.CanExecute(null));
            await newForm.Preview.CreateJobTemplateCommand.ExecuteAsync(null);
            await newForm.CreateJobTemplateCommand.ExecuteAsync(null);
            await newForm.CreateJobTemplateAsync();
            Assert.Equal(hash, ProjectHasher.ComputeDocument(entry.Project));
            Assert.Equal(undo, entry.Session.Document.UndoStack.Length);
            Assert.Empty(entry.Project.JobTemplates);
        }

        var readOnly = ProjectSession.CreateStandalone(entry.Project, entry.Path, isReadOnly: true);
        using var readOnlyEditor = SimulationTestSupport.Editor(readOnly);
        var detail = SimulationTestSupport.SelectSimulation(readOnlyEditor, simulation.Id);
        var readOnlyHash = ProjectHasher.ComputeDocument(readOnly.Project);
        var readOnlyUndo = readOnly.Document.UndoStack.Length;
        Assert.False(detail.Preview.CreateJobTemplateCommand.CanExecute(null));
        Assert.False(detail.CreateJobTemplateCommand.CanExecute(null));
        await detail.Preview.CreateJobTemplateCommand.ExecuteAsync(null);
        await detail.CreateJobTemplateCommand.ExecuteAsync(null);
        await detail.CreateJobTemplateAsync();
        Assert.Equal(readOnlyHash, ProjectHasher.ComputeDocument(readOnly.Project));
        Assert.Equal(readOnlyUndo, readOnly.Document.UndoStack.Length);
        Assert.False(readOnly.Document.IsDirty);
        Assert.Empty(readOnly.Project.JobTemplates);
    }

    [Fact]
    public async Task CreatedTemplateIsEditableAndDeletableAfterReopenAndSimulationStaysBlockedUntilRepair()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "simulations", "ceria-kmc.mocprj");
        var simulation = entry.Project.Model.Simulations.Single();
        JobTemplateId createdId;
        using (var editor = SimulationTestSupport.Editor(entry))
        {
            var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);
            await detail.Preview.CreateJobTemplateCommand.ExecuteAsync(null);
            createdId = entry.Project.JobTemplates.Single().Id;
        }

        var reopened = ProjectJson.Deserialize(ProjectJson.Serialize(entry.Project, indented: false));
        var session = JobTemplateTestSupport.Standalone(reopened, entry.Path);
        await session.ValidationCoordinator.RevalidateAsync();
        using var jobEditor = JobTemplateTestSupport.Editor(session);
        Assert.True(jobEditor.SelectNode(JobTemplateNodeRef.Template(createdId)));
        var templateDetail = Assert.IsType<JobTemplateTemplateDetailViewModel>(jobEditor.Detail);
        templateDetail.EditNameText = "Reopened and renamed";
        templateDetail.ApplyActionCommand.Execute(null);
        Assert.Equal("Reopened and renamed", session.Project.JobTemplates.Single().Name);

        var blocked = session.EditCoordinator.Apply(
            "Delete simulation",
            (core, project) => core.RemoveSimulation(project, simulation.Id));
        Assert.NotEqual(EditApplyOutcome.Applied, blocked.Outcome);
        Assert.Contains(session.Project.Model.Simulations, candidate => candidate.Id == simulation.Id);
        Assert.Contains(
            blocked.Edit?.Diagnostics ?? [],
            static diagnostic => diagnostic.Code == "JOB002" && diagnostic.Path?.Domain == "jobCollection");

        jobEditor.RequestRemove();
        Assert.True(jobEditor.HasPendingRemove);
        jobEditor.ConfirmRemoveCommand.Execute(null);
        Assert.Empty(session.Project.JobTemplates);
        var removed = session.EditCoordinator.Apply(
            "Delete simulation",
            (core, project) => core.RemoveSimulation(project, simulation.Id));
        Assert.Equal(EditApplyOutcome.Applied, removed.Outcome);
        Assert.DoesNotContain(session.Project.Model.Simulations, candidate => candidate.Id == simulation.Id);
    }

    [Fact]
    public Task SimulationUsageGoOpensTheJobTemplateEditor() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var workspace = new TempWorkspace();
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
                var window = host.Services.GetRequiredService<ShellWindow>();
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var shell = Assert.IsType<ShellViewModel>(window.DataContext);
                    var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
                    shell.Workspace.Add(entry);
                    var simulation = entry.Project.Model.Simulations.Single();
                    var template = entry.Project.JobTemplates.Single();
                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.Simulation, simulation.Id.Value, "name"),
                        NavigationIntent.FocusProperty));
                    var simulationDocument = Assert.IsType<ModelEditorDocumentViewModel>(shell.Documents.ActiveDocument);
                    var simulationEditor = Assert.IsType<SimulationEditorViewModel>(simulationDocument.Editor);
                    var usage = ModelUsageIndex.Create(entry.Project)
                        .GetDependents(ModelObjectRef.Simulation(simulation.Id))
                        .First(candidate => candidate.Kind == ModelUsageKind.JobTemplate);
                    Assert.True(usage.IsNavigable);
                    simulationEditor.OpenUsageCommand.Execute(usage);
                    HeadlessSession.Pump(window);
                    var active = Assert.IsType<JobTemplateEditorDocumentViewModel>(shell.Documents.ActiveDocument);
                    Assert.NotNull(active.JobTemplates.SelectedNode);
                    Assert.Equal(JobTemplateNodeKind.Collection, active.JobTemplates.SelectedNode!.Value.Kind);
                    Assert.Contains(usage.Property, new[]
                    {
                        $"collections/{template.Collections!.Value[0].Id.Value:D}",
                        $"collections/{template.Collections!.Value[1].Id.Value:D}",
                    });
                }
                finally
                {
                    window.Close();
                }
            });
}
