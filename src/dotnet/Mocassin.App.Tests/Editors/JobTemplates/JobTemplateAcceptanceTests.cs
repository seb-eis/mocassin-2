// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.Editors.Simulations;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.JobTemplates;
using Mocassin.App.ViewModels.Editors.Usage;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Jobs;
using Mocassin.Core.Project;

namespace Mocassin.App.Tests.Editors.JobTemplates;

[Trait("Tier", "PR-fast")]
public sealed class JobTemplateAcceptanceTests
{
    [Fact]
    public async Task CeriaSweepTemplateEditsDopingSweepOptimizerSeedAndPreviewsCorrectCountsAndChargeBalance()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Template(template.Id)));
        await editor.CompileAsync();
        await editor.RefreshPreviewNowAsync();
        var originalFingerprint = editor.ExpansionPreview.SeedFingerprint;
        Assert.Equal("6", editor.ExpansionPreview.TotalJobsText);

        var collection = template.Collections!.Value[0];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Collection(collection.Id)));
        var collectionDetail = Assert.IsType<JobTemplateCollectionDetailViewModel>(editor.Detail);
        collectionDetail.RngSeed = "acceptance-seed";
        collectionDetail.JobCountText = "3";
        collectionDetail.SelectedOptimizer = collectionDetail.Optimizers[0];
        collectionDetail.RemoveOptimizerCommand.Execute(null);
        collectionDetail.SelectedOptimizerSite = collectionDetail.SiteOptions.First();
        collectionDetail.SelectedOptimizerParticle = collectionDetail.ParticleOptions.First();
        collectionDetail.AddOptimizerCommand.Execute(null);
        Assert.True(collectionDetail.CanApply);
        collectionDetail.ApplyActionCommand.Execute(null);
        Assert.NotNull(editor.Compilation);

        var editedCollection = entry.Project.JobTemplates[0].Collections!.Value[0];
        var config = editedCollection.Configs!.Value[0];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Config(config.Id)));
        var configDetail = Assert.IsType<JobTemplateConfigDetailViewModel>(editor.Detail);
        configDetail.Dopings[0].FractionText = "0.03";
        configDetail.ApplyActionCommand.Execute(null);

        await editor.RefreshPreviewNowAsync();
        Assert.Equal("8", editor.ExpansionPreview.TotalJobsText);
        Assert.Equal("1–8", editor.ExpansionPreview.JobIdRangeText);
        Assert.NotEqual(originalFingerprint, editor.ExpansionPreview.SeedFingerprint);
        Assert.Equal(4, editor.ExpansionPreview.ConfigRows.Count);
        var preview = editor.ExpansionPreview.Preview;
        Assert.NotNull(preview);
        var firstConfig = preview!.Build.Collections[0].Configs[0];
        Assert.Equal(0.03, Assert.Single(firstConfig.Dopings).RequestedFraction);
        Assert.False(string.IsNullOrWhiteSpace(editor.ExpansionPreview.ConfigRows[0].Charge));
        Assert.False(string.IsNullOrWhiteSpace(editor.ExpansionPreview.ConfigRows[0].Neutrality));
    }

    [Fact]
    public async Task CreateFromSimulationEditSaveReloadUndoAndDeleteCompleteFlow()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var simulation = entry.Project.Model.Simulations[0];
        var simulationEditor = SimulationTestSupport.Editor(entry);
        try
        {
            var detail = SimulationTestSupport.SelectSimulation(simulationEditor, simulation.Id);
            ModelPath? navigated = null;
            simulationEditor.NavigationRequested += (_, path) => navigated = path;
            await detail.Preview.CreateJobTemplateCommand.ExecuteAsync(null);
            Assert.NotNull(navigated);
            var createdId = JobTemplateId.Create(navigated!.ObjectId);
            var created = entry.Project.JobTemplates.Single(candidate => candidate.Id == createdId);
            Assert.Equal($"{simulation.Name} jobs", created.Name);

            var savedText = ProjectJson.Serialize(entry.Project, indented: false);
            var reloaded = ProjectJson.Deserialize(savedText);
            var session = JobTemplateTestSupport.Standalone(reloaded, entry.Path);
            await session.ValidationCoordinator.RevalidateAsync();
            using var editor = JobTemplateTestSupport.Editor(session);
            Assert.True(editor.SelectNode(JobTemplateNodeRef.Template(createdId)));
            var templateDetail = Assert.IsType<JobTemplateTemplateDetailViewModel>(editor.Detail);
            templateDetail.EditNameText = "Renamed after reload";
            templateDetail.ApplyActionCommand.Execute(null);
            Assert.Equal("Renamed after reload", session.Project.JobTemplates.Single(t => t.Id == createdId).Name);

            editor.RequestRemove();
            Assert.True(editor.HasPendingRemove);
            editor.ConfirmRemoveCommand.Execute(null);
            Assert.DoesNotContain(session.Project.JobTemplates, candidate => candidate.Id == createdId);
            var usage = ModelUsageIndex.Create(session.Project)
                .GetDependents(ModelObjectRef.Simulation(simulation.Id))
                .Where(static candidate => candidate.Kind == ModelUsageKind.JobTemplate)
                .ToArray();
            Assert.DoesNotContain(usage, entry2 => entry2.Reference.ObjectId == createdId.Value);
            Assert.Contains(session.Project.Model.Simulations, candidate => candidate.Id == simulation.Id);
        }
        finally
        {
            simulationEditor.Dispose();
        }
    }

    [Fact]
    public async Task ModelChangedStalePreviewRecompileAndPendingApplyFlow()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        var config = template.Collections!.Value[0].Configs!.Value[0];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Config(config.Id)));
        await editor.CompileAsync();
        var detail = Assert.IsType<JobTemplateConfigDetailViewModel>(editor.Detail);
        Assert.Contains("Compile to preview", detail.PreviewStatus, StringComparison.OrdinalIgnoreCase);
        detail.RefreshPreview();
        Assert.Equal("864", detail.TotalPositionsText);
        detail.LatticeA = "8";
        Assert.Equal("Pending apply", detail.PreviewPendingApplyText);
        detail.ApplyActionCommand.Execute(null);
        await editor.RefreshPreviewNowAsync();
        Assert.True(editor.ExpansionPreview.HasPreview, string.Join(" | ", editor.ExpansionPreview.DiagnosticRows.Select(static row => row.Text)));
        Assert.Contains(editor.ExpansionPreview.ConfigRows, row => row.Positions > 0 && row.Lattice == "8×8×8");

        entry.Session.EditCoordinator.Apply(
            "Rename structure",
            (projectEditor, project) => projectEditor.SetStructureName(project, "Changed structure"));
        Assert.Null(editor.Compilation);
        Assert.True(editor.ModelChangedBannerVisible);
        Assert.Contains("model changed", editor.ModelChangedBannerText, StringComparison.OrdinalIgnoreCase);
        await editor.CompileAsync();
        Assert.NotNull(editor.Compilation);
        await editor.RefreshPreviewNowAsync();
        Assert.NotNull(editor.ExpansionPreview.Preview);
        Assert.False(editor.ModelChangedBannerVisible);
    }

    [Fact]
    public async Task BuildThisTemplateBoundaryUsageAndProblemsNavigation()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var template = entry.Project.JobTemplates[0];
        var parameterization = new ParameterizationTemplate(
            ParameterizationId.New(),
            "Params",
            new string('a', 64),
            DateTimeOffset.UtcNow);
        var build = new BuildTemplate(BuildTemplateId.New(), "Acceptance build", template.Id, parameterization.Id, "out");
        var project = entry.Project with
        {
            Parameterizations = [parameterization],
            BuildTemplates = [build],
        };
        var session = JobTemplateTestSupport.Standalone(project, entry.Path);
        await session.ValidationCoordinator.RevalidateAsync();
        var shortcut = new RecordingBuildTemplateShortcut();
        using var editor = JobTemplateTestSupport.Editor(session, shortcut: shortcut);
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Template(template.Id)));
        await editor.CompileAsync();
        await editor.RefreshPreviewNowAsync();
        Assert.True(editor.ExpansionPreview.BuildThisTemplateEnabled);
        Assert.True(editor.ExpansionPreview.BuildTemplateCommand.CanExecute(null));
        Assert.Equal("Opens the Build workspace for this job template.", editor.ExpansionPreview.BuildThisTemplateExplanation);
        var hash = ProjectHasher.ComputeDocument(session.Project);
        await editor.ExpansionPreview.BuildTemplateCommand.ExecuteAsync(null);
        Assert.Equal(template.Id, shortcut.LastRequested);
        Assert.Equal(hash, ProjectHasher.ComputeDocument(session.Project));

        var usage = Assert.Single(editor.UsageEntriesForTemplate(template.Id));
        Assert.Equal(ModelUsageKind.BuildTemplate, usage.Kind);
        Assert.Equal("Acceptance build", usage.DisplayName);
        Assert.True(usage.IsBlocking);
        Assert.True(usage.IsNavigable);
        editor.RequestRemove();
        Assert.True(editor.HasBlockedDelete);
        Assert.Contains("Acceptance build", editor.BlockedDeleteMessage!);
        Assert.Contains(session.Project.JobTemplates, candidate => candidate.Id == template.Id);

        var invalidProject = entry.Project with
        {
            JobTemplates = [new JobTemplate(JobTemplateId.New(), "Invalid") { Collections = [] }],
        };
        var invalidSession = JobTemplateTestSupport.Standalone(invalidProject, entry.Path);
        await invalidSession.ValidationCoordinator.RevalidateAsync();
        var opened = false;
        using var invalidEditor = JobTemplateTestSupport.Editor(invalidSession, openProblems: () => opened = true);
        Assert.True(invalidEditor.IsRecoveryMode);
        invalidEditor.DiagnosticSummary.OpenProblemsCommand.Execute(null);
        Assert.True(opened);
        Assert.Contains("1 error", invalidEditor.DiagnosticSummary.SummaryText);
        Assert.Contains(
            invalidSession.ValidationCoordinator.Diagnostics,
            diagnostic => diagnostic.Code == "JOB001");
    }

    internal sealed class RecordingBuildTemplateShortcut : IBuildTemplateShortcut
    {
        public bool IsAvailable => true;
        public JobTemplateId? LastRequested { get; private set; }
        public Task<bool> RequestAsync(JobTemplateId templateId)
        {
            LastRequested = templateId;
            return Task.FromResult(true);
        }
    }
}
