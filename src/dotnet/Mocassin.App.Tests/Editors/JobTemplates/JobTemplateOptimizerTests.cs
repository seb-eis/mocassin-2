// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors.JobTemplates;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;
using Mocassin.Core.Model.Simulations;

namespace Mocassin.App.Tests.Editors.JobTemplates;

[Trait("Tier", "PR-fast")]
public sealed class JobTemplateOptimizerTests
{
    [Fact]
    public async Task OptimizerRowsAddRemoveStageAndCommitOneUndo()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        var collection = template.Collections!.Value[1];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Collection(collection.Id)));
        var detail = Assert.IsType<JobTemplateCollectionDetailViewModel>(editor.Detail);
        var site = detail.SiteOptions.First();
        detail.SelectedOptimizerSite = site;
        detail.SelectedOptimizerParticle = detail.ParticleOptions.First();
        detail.AddOptimizerCommand.Execute(null);
        Assert.Single(detail.Optimizers);
        var undo = entry.Session.Document.UndoStack.Length;
        detail.ApplyActionCommand.Execute(null);
        Assert.Equal(undo + 1, entry.Session.Document.UndoStack.Length);
        Assert.Single(entry.Project.JobTemplates[0].Collections!.Value[1].Optimizers!.Value);
    }

    [Fact]
    public async Task OptimizerPickerRejectsDuplicatePairWithJob017()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        var collection = template.Collections!.Value[0];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Collection(collection.Id)));
        var detail = Assert.IsType<JobTemplateCollectionDetailViewModel>(editor.Detail);
        var existing = detail.Optimizers.Single();
        detail.SelectedOptimizerSite = detail.SiteOptions.Single(site => site.Id == existing.SiteId);
        detail.SelectedOptimizerParticle = detail.ParticleOptions.Single(p => p.Id == existing.ParticleId);
        detail.AddOptimizerCommand.Execute(null);
        Assert.Contains("JOB017", detail.LocalError);
        Assert.Single(detail.Optimizers);
    }


    [Fact]
    public async Task LoadedInvalidOptimizersShowJob009AndExplicitRemoveRepair()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var template = entry.Project.JobTemplates[0];
        var collection = template.Collections!.Value[0];
        var invalid = new SelectionOptimizer(CellSiteId.New(), ParticleId.New());
        var project = entry.Project with
        {
            JobTemplates =
            [
                template with
                {
                    Collections =
                    [
                        collection with { Optimizers = [invalid] },
                        .. template.Collections!.Value.Skip(1),
                    ],
                },
            ],
        };
        var session = JobTemplateTestSupport.Standalone(project, entry.Path);
        await session.ValidationCoordinator.RevalidateAsync();
        using var editor = JobTemplateTestSupport.Editor(session);
        Assert.True(editor.IsRecoveryMode);
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Collection(collection.Id)));
        var detail = Assert.IsType<JobTemplateCollectionDetailViewModel>(editor.Detail);
        Assert.Single(detail.Optimizers);
        detail.SelectedOptimizer = detail.Optimizers[0];
        detail.RemoveOptimizerCommand.Execute(null);
        Assert.Empty(detail.Optimizers);
        detail.ApplyActionCommand.Execute(null);
        Assert.True(editor.RecoverySessionHasChanges);
        await editor.ApplyRecoveryCommand.ExecuteAsync(null);
        Assert.False(editor.IsRecoveryMode);
        Assert.True(session.Project.JobTemplates[0].Collections!.Value[0].Optimizers!.Value.IsEmpty);
    }

    [Fact]
    public async Task MmcCollectionShowsOptimizerExplanationAndDisablesAdd()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var mmc = new MetropolisSimulation { Id = SimulationId.New(), Name = "MMC run", TransitionIds = [] };
        var template = entry.Project.JobTemplates[0];
        var collection = template.Collections!.Value[0];
        var project = entry.Project with
        {
            Model = entry.Project.Model with { Simulations = [.. entry.Project.Model.Simulations, mmc] },
            JobTemplates =
            [
                template with
                {
                    Collections =
                    [
                        collection with { SimulationId = mmc.Id, Optimizers = collection.Optimizers },
                        .. template.Collections!.Value.Skip(1),
                    ],
                },
            ],
        };
        var session = JobTemplateTestSupport.Standalone(project, entry.Path);
        await session.ValidationCoordinator.RevalidateAsync();
        using var editor = JobTemplateTestSupport.Editor(session);
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Collection(collection.Id)));
        var detail = Assert.IsType<JobTemplateCollectionDetailViewModel>(editor.Detail);
        Assert.True(detail.IsMmcCollection);
        Assert.Contains("MMC ignores", detail.MmcOptimizerNote, StringComparison.OrdinalIgnoreCase);
        detail.SelectedOptimizerSite = detail.SiteOptions.First();
        detail.SelectedOptimizerParticle = detail.ParticleOptions.First();
        Assert.False(detail.AddOptimizerCommand.CanExecute(null));
        var count = detail.Optimizers.Count;
        detail.AddOptimizerCommand.Execute(null);
        Assert.Equal(count, detail.Optimizers.Count);
        detail.SelectedOptimizer = detail.Optimizers.FirstOrDefault();
        if (detail.SelectedOptimizer is not null)
        {
            detail.RemoveOptimizerCommand.Execute(null);
            Assert.Equal(count - 1, detail.Optimizers.Count);
        }
    }

    [Fact]
    public async Task OptimizerPreviewShowsRemovedStartsAndDualDof()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        var collection = template.Collections!.Value[0];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Template(template.Id)));
        await editor.CompileAsync();
        await editor.RefreshPreviewNowAsync();
        Assert.NotNull(editor.ExpansionPreview.Preview);
        Assert.NotEmpty(editor.ExpansionPreview.OptimizerRows);
        Assert.True(editor.ExpansionPreview.OptimizerRows[0].TargetCount >= 1);
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Collection(collection.Id)));
        var detail = Assert.IsType<JobTemplateCollectionDetailViewModel>(editor.Detail);
        detail.RefreshOptimizerEffects();
        Assert.Contains("removed", detail.Optimizers[0].RemovedStartOptionsText);
    }
}
