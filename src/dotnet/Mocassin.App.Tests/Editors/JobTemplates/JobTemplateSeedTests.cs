// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors.JobTemplates;

namespace Mocassin.App.Tests.Editors.JobTemplates;

[Trait("Tier", "PR-fast")]
public sealed class JobTemplateSeedTests
{
    [Fact]
    public async Task EmptySeedCanonicalizesToNullAndShowsInheritedSource()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        var collection = template.Collections!.Value[0];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Collection(collection.Id)));
        var detail = Assert.IsType<JobTemplateCollectionDetailViewModel>(editor.Detail);
        detail.RngSeed = string.Empty;
        detail.ApplyActionCommand.Execute(null);
        Assert.Null(entry.Project.JobTemplates[0].Collections!.Value[0].RngSeed);
        Assert.True(detail.SeedSourceText is "collection" or "simulation" or "project");
    }

    [Fact]
    public async Task DuplicateSeedCopiesEffectiveInheritedSeedIntoStagedFieldWithoutGeneratingRandomSeeds()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        var collection = template.Collections!.Value[1];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Collection(collection.Id)));
        var detail = Assert.IsType<JobTemplateCollectionDetailViewModel>(editor.Detail);
        if (detail.SeedSourceText == "collection")
        {
            detail.RngSeed = string.Empty;
        }

        detail.ApplyActionCommand.Execute(null);
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Collection(collection.Id)));
        detail = Assert.IsType<JobTemplateCollectionDetailViewModel>(editor.Detail);
        Assert.Null(entry.Project.JobTemplates[0].Collections!.Value[1].RngSeed);
        detail.DuplicateSeedCommand.Execute(null);
        var simulationSeed = entry.Project.Model.Simulations.FirstOrDefault()?.RngSeed;
        Assert.Equal(string.IsNullOrEmpty(simulationSeed) ? entry.Project.Metadata.MasterSeed : simulationSeed, detail.RngSeed);
        Assert.Contains("does not generate a random seed", JobTemplateCollectionDetailViewModel.DuplicateSeedHelpText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DuplicateSeedDisabledWhenExplicitCollectionSeedExists()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        var collection = template.Collections!.Value[0];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Collection(collection.Id)));
        var detail = Assert.IsType<JobTemplateCollectionDetailViewModel>(editor.Detail);
        detail.RngSeed = "explicit-seed";
        Assert.False(detail.DuplicateSeedCommand.CanExecute(null));
    }
}
