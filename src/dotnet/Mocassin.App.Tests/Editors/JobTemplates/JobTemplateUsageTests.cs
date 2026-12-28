// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Usage;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;

namespace Mocassin.App.Tests.Editors.JobTemplates;

[Trait("Tier", "PR-fast")]
public sealed class JobTemplateUsageTests
{
    [Fact]
    public async Task SimulationUsageIsBlockingNavigableAndUsesPluralCollectionProperty()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var simulation = entry.Project.Model.Simulations[0];
        var template = entry.Project.JobTemplates[0];
        var index = ModelUsageIndex.Create(entry.Project);
        var usages = index.GetDependents(ModelObjectRef.Simulation(simulation.Id))
            .Where(candidate => candidate.Kind == ModelUsageKind.JobTemplate)
            .ToArray();
        Assert.NotEmpty(usages);
        Assert.All(usages, usage =>
        {
            Assert.True(usage.IsBlocking);
            Assert.True(usage.IsNavigable);
            Assert.Contains("collections/", usage.Property);
            Assert.Equal(template.Id.Value, usage.Reference.ObjectId);
        });
    }

    [Fact]
    public async Task DopingUsageIsBlockingNavigableAndUsesPluralConfigProperty()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var doping = entry.Project.Model.Dopings[0];
        var index = ModelUsageIndex.Create(entry.Project);
        var usages = index.GetDependents(ModelObjectRef.Doping(doping.Id))
            .Where(candidate => candidate.Kind == ModelUsageKind.JobTemplate)
            .ToArray();
        Assert.NotEmpty(usages);
        Assert.All(usages, usage =>
        {
            Assert.True(usage.IsBlocking);
            Assert.True(usage.IsNavigable);
            Assert.Contains("configs/", usage.Property);
        });
    }

    [Fact]
    public async Task OptimizerUsageBlocksSiteAndParticleDeleteAndNavigatesToCollection()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var template = entry.Project.JobTemplates[0];
        var optimizer = template.Collections!.Value[0].Optimizers!.Value[0];
        var index = ModelUsageIndex.Create(entry.Project);
        var siteUsage = index.GetDependents(ModelObjectRef.CellSite(optimizer.SiteId))
            .First(candidate => candidate.Kind == ModelUsageKind.JobTemplate);
        var particleUsage = index.GetDependents(ModelObjectRef.Particle(optimizer.ParticleId))
            .First(candidate => candidate.Kind == ModelUsageKind.JobTemplate);
        Assert.True(siteUsage.IsBlocking);
        Assert.True(siteUsage.IsNavigable);
        Assert.Contains("selectionOptimizers", siteUsage.Property);
        Assert.True(particleUsage.IsBlocking);
        Assert.Contains("selectionOptimizers", particleUsage.Property);
    }

    [Fact]
    public async Task BuildTemplateUsageBlocksJobTemplateDeleteAndIsNavigable()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var template = entry.Project.JobTemplates[0];
        var parameterization = new ParameterizationTemplate(
            ParameterizationId.New(),
            "P",
            new string('a', 64),
            DateTimeOffset.UtcNow);
        var build = new BuildTemplate(BuildTemplateId.New(), "Build", template.Id, parameterization.Id, "out");
        var project = entry.Project with { BuildTemplates = [build] };
        var index = ModelUsageIndex.Create(project);
        var usage = index.GetDependents(ModelObjectRef.JobTemplate(template.Id))
            .Single(candidate => candidate.Kind == ModelUsageKind.BuildTemplate);
        Assert.True(usage.IsBlocking);
        Assert.True(usage.IsNavigable);
        Assert.Null(usage.Property);
        Assert.Equal("Build", usage.DisplayName);
    }

    [Fact]
    public async Task TransitiveUsageReachesJobTemplatesThroughSimulation()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var transition = entry.Project.KineticTransitions[0];
        var index = ModelUsageIndex.Create(entry.Project);
        var dependents = index.GetTransitiveDependents(ModelObjectRef.KineticTransition(transition.Id));
        Assert.Contains(dependents, entry => entry.Kind == ModelUsageKind.JobTemplate);
    }
}
