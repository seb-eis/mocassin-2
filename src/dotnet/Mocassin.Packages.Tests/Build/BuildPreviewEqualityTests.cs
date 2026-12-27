// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Model.Jobs;
using Mocassin.Packages.Build;
using Mocassin.Packages.Jobs;
using Mocassin.Packages.Jobs.Preview;
using Mocassin.Packages.Tests.Parameterization;

namespace Mocassin.Packages.Tests.Build;

[Trait("Tier", "PR-fast")]
public sealed class BuildPreviewEqualityTests
{
    [Fact]
    public async Task PreviewPayloadMatchesTheStep10ObservableValues()
    {
        using var test = await TestProject.CreateAsync();

        var result = await BuildPipelineTestFactory.Create().BuildToCompletionAsync(new BuildRequest
        {
            ProjectPath = test.Path,
            Preview = true,
        });

        Assert.Equal(BuildStatus.Succeeded, result.Status);
        var preview = result.Preview!;
        Assert.Equal("Ceria temperature and doping sweep", preview.JobTemplateName);
        Assert.Equal(6, preview.TotalJobs);
        Assert.Equal(1, preview.FirstJobId);
        Assert.Equal(6, preview.LastJobId);
        Assert.Equal(64, preview.SeedFingerprint.Length);
        Assert.Equal(2, preview.Collections.Length);
        Assert.True(preview.Elapsed >= TimeSpan.Zero);

        var collection = preview.Collections[0];
        Assert.Equal("kmc", collection.Kind);
        Assert.True(collection.UseDualDofCorrection);
        Assert.Equal(4, collection.JobCount);
        Assert.Equal(2, collection.ConfigCount);
        var optimizer = Assert.Single(collection.Optimizers);
        Assert.Equal(1, optimizer.TargetCount);
        Assert.Equal(0, optimizer.RemovedStartOptions);
        var config = collection.Configs[0];
        Assert.Equal(6, config.CellA);
        Assert.Equal(6, config.CellB);
        Assert.Equal(6, config.CellC);
        Assert.Equal(864, config.PositionCount);
        Assert.True(config.IsChargeNeutral);
        var doping = config.Dopings[0];
        Assert.Equal(0.01, doping.RequestedFraction);
        Assert.Equal(2, doping.AppliedPrimary);
        Assert.Equal(1, doping.AppliedDependent);
    }

    [Fact]
    public async Task PartialPreviewFiltersTheCollectionsAndKeepsTheExpandedCount()
    {
        using var test = await TestProject.CreateAsync();

        var result = await BuildPipelineTestFactory.Create().BuildToCompletionAsync(new BuildRequest
        {
            ProjectPath = test.Path,
            Preview = true,
            JobSelection = "2,5",
        });

        Assert.Equal(BuildStatus.Succeeded, result.Status);
        Assert.Equal(2, result.Preview!.TotalJobs);
        Assert.Equal(2, result.Preview.FirstJobId);
        Assert.Equal(5, result.Preview.LastJobId);
        var project = ParameterizationTestSupport.LoadProject("samples/jobs/ceria-temperature-sweep.mocprj");
        var template = project.JobTemplates[0];
        var allSeeds = ExpandSeeds(project, template);
        var partial = ImmutableArray.Create(allSeeds[1], allSeeds[4]);
        Assert.Equal(JobSeedFingerprint.Compute(partial), result.Preview.SeedFingerprint);
        Assert.NotEqual(result.Preview.SeedFingerprint, JobSeedFingerprint.Compute(allSeeds));
        Assert.Equal(2, result.Preview.Collections.Length);
        Assert.Equal(1, result.Preview.Collections[0].JobCount);
        Assert.Equal(1, result.Preview.Collections[1].JobCount);
        Assert.Equal(6, result.JobSelection!.ExpandedCount);
        Assert.Equal(2, result.JobSelection.SelectedCount);
        Assert.Equal("2,5", result.JobSelection.Expression);
    }


    [Fact]
    public async Task BuildPreviewCarriesFirstLastJobIdAndSeedFingerprintForFullAndPartialSelection()
    {
        using var test = await TestProject.CreateAsync();
        var full = await BuildPipelineTestFactory.Create().BuildToCompletionAsync(new BuildRequest
        {
            ProjectPath = test.Path,
            Preview = true,
        });
        var partial = await BuildPipelineTestFactory.Create().BuildToCompletionAsync(new BuildRequest
        {
            ProjectPath = test.Path,
            Preview = true,
            JobSelection = "3,6",
        });

        Assert.Equal((1, 6), (full.Preview!.FirstJobId, full.Preview.LastJobId));
        Assert.Equal((3, 6), (partial.Preview!.FirstJobId, partial.Preview.LastJobId));
        var project = ParameterizationTestSupport.LoadProject("samples/jobs/ceria-temperature-sweep.mocprj");
        var seeds = ExpandSeeds(project, project.JobTemplates[0]);
        Assert.Equal(JobSeedFingerprint.Compute(seeds), full.Preview.SeedFingerprint);
        Assert.Equal(JobSeedFingerprint.Compute([seeds[2], seeds[5]]), partial.Preview.SeedFingerprint);
        Assert.NotEqual(full.Preview.SeedFingerprint, partial.Preview.SeedFingerprint);
    }

    [Fact]
    public async Task PreviewBuilderCountsDopingsChargesAndFingerprintMatchTheJobTemplateWorkspacePreview()
    {
        using var test = await TestProject.CreateAsync();
        var result = await BuildPipelineTestFactory.Create().BuildToCompletionAsync(new BuildRequest
        {
            ProjectPath = test.Path,
            Preview = true,
        });
        var service = new Mocassin.Packages.Jobs.Preview.JobTemplateWorkspaceService();
        var compilation = service.Compile(test.Project);
        var workspace = service.TryCreatePreview(
            test.Project,
            compilation,
            test.Project.JobTemplates[0],
            CancellationToken.None,
            out _);

        Assert.NotNull(workspace);
        var build = result.Preview!;
        Assert.Equal(workspace!.Build.SeedFingerprint, build.SeedFingerprint);
        Assert.Equal(workspace.Build.TotalJobs, build.TotalJobs);
        for (var collectionIndex = 0; collectionIndex < build.Collections.Length; collectionIndex++)
        {
            var expectedCollection = workspace.Build.Collections[collectionIndex];
            var actualCollection = build.Collections[collectionIndex];
            Assert.Equal(expectedCollection.JobCount, actualCollection.JobCount);
            for (var configIndex = 0; configIndex < actualCollection.Configs.Length; configIndex++)
            {
                var expectedConfig = expectedCollection.Configs[configIndex];
                var actualConfig = actualCollection.Configs[configIndex];
                Assert.Equal(expectedConfig.PositionCount, actualConfig.PositionCount);
                Assert.Equal(expectedConfig.TotalChargeBefore, actualConfig.TotalChargeBefore);
                Assert.Equal(expectedConfig.TotalChargeAfter, actualConfig.TotalChargeAfter);
                Assert.Equal(expectedConfig.IsChargeNeutral, actualConfig.IsChargeNeutral);
                Assert.Equal(
                    expectedConfig.Dopings.Select(static d => (d.DopingId, d.RequestedFraction, d.AppliedPrimary, d.AppliedDependent)),
                    actualConfig.Dopings.Select(static d => (d.DopingId, d.RequestedFraction, d.AppliedPrimary, d.AppliedDependent)));
            }
        }
    }

    private static ImmutableArray<JobDescriptor> ExpandSeeds(Mocassin.Core.Project.Project project, JobTemplate template)
    {
        var compile = new Mocassin.Compilation.Compiler.ModelCompiler().Compile(project);
        Assert.True(compile.IsSuccess);
        var expanded = JobTemplateExpander.Expand(project, compile.Model!, template);
        Assert.True(expanded.IsSuccess);
        return expanded.Jobs;
    }

    [Fact]
    public async Task APreviewNeverCreatesAPackageEvenWhenATargetPathIsSupplied()
    {
        using var test = await TestProject.CreateAsync();
        var target = System.IO.Path.Combine(test.Directory, "ignored.msl");

        var result = await BuildPipelineTestFactory.Create().BuildToCompletionAsync(new BuildRequest
        {
            ProjectPath = test.Path,
            Preview = true,
            TargetPath = target,
        });

        Assert.Equal(BuildStatus.Succeeded, result.Status);
        Assert.Null(result.Package);
        Assert.False(File.Exists(target));
    }
}
