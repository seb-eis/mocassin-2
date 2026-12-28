// SPDX-License-Identifier: MIT

using Mocassin.Core.Model.Simulations;
using Mocassin.Results.Evaluation;
using Mocassin.Results.Packages;
using Mocassin.Results.Store;

namespace Mocassin.Results.Tests.Evaluation;

/// <summary>
/// Evaluates the real solver-produced <c>package-v1</c> fixtures through the public Results API.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class RealSolverStateAcceptanceTests
{
    private static string PackagePath => RepositoryPaths.Combine("tests", "contracts", "package-v1.msl");
    private static string ResultsPath => RepositoryPaths.Combine("tests", "contracts", "package-v1.msr");
    private static string JobsRoot => RepositoryPaths.Combine("tests", "contracts", "job-folder");

    [Fact]
    public async Task RealSolverStatesEvaluateExpectedSummariesAndMmcfeVariants()
    {
        await using var package = await ResultPackage.OpenAsync((new ResultPackageOptions
        {
            PackagePath = PackagePath,
            ResultsPath = ResultsPath,
            JobsRoot = JobsRoot,
        }), CancellationToken.None);
        var jobs = new List<JobInfo>();
        await foreach (var job in package.QueryJobsAsync(JobQuery.All))
        {
            jobs.Add(job);
        }

        Assert.Equal([1, 2, 3, 4], jobs.Select(static job => job.JobId));
        Assert.All(jobs, static job => Assert.Equal(ResultStatus.Completed, job.Result!.Status));

        await using var kmc = await package.LoadJobAsync(1);
        Assert.NotNull(kmc.PrimaryState);
        Assert.Null(kmc.PreRunState);
        Assert.Equal(SimulationKind.Kmc, kmc.Info.Kind);
        Assert.True(kmc.Geometry.SupercellVolumeM3 > 0);
        var counts = Assert.Single(await new ParticleCountEvaluation(
            package,
            new JobQuery { JobIds = [1] }).RunAsync());
        Assert.Equal(
            checked(kmc.Info.LatticeA * kmc.Info.LatticeB * kmc.Info.LatticeC * kmc.Model.PositionCount),
            counts.Total);
        Assert.Equal(kmc.Info.LatticeA * kmc.Info.LatticeB * kmc.Info.LatticeC, Assert.Single(await new LatticeMetaEvaluation(
            package,
            new JobQuery { JobIds = [1] }).RunAsync()).UnitCellCount);
        var kmcDisplacements = Assert.Single(await new DisplacementEvaluation(
            package,
            new JobQuery { JobIds = [1] }).RunAsync());
        Assert.NotEmpty(kmcDisplacements.Species);
        var mobility = Assert.Single(await new MobilityEvaluation(
            package,
            new JobQuery { JobIds = [1] }).RunAsync());
        Assert.NotEmpty(mobility.Species);
        var transition = Assert.Single(await new TransitionMobilityEvaluation(
            package,
            new JobQuery { JobIds = [1] }).RunAsync());
        Assert.NotEmpty(transition.Trackers);
        var correlation = Assert.Single(await new CorrelationEvaluation(
            package,
            new JobQuery { JobIds = [1] }).RunAsync());
        Assert.NotEmpty(correlation.Ensembles);
        var onsager = Assert.Single(await new OnsagerEvaluation(
            package,
            new JobQuery { JobIds = [1] }).RunAsync());
        Assert.Equal(correlation.Ensembles.Length, onsager.L.Length);
        var staticResult = Assert.Single(await new StaticTrackingEvaluation(
            package,
            new JobQuery { JobIds = [1] }).RunAsync());
        Assert.NotEmpty(staticResult.Entries);
        Assert.Equal(staticResult.Entries.OrderBy(static entry => entry.TrackerIndex), staticResult.Entries);
        var coordination = Assert.Single(await new CellSiteCoordinationEvaluation(
            package,
            new JobQuery { JobIds = [1] },
            new EvaluationOptions { Coordination = new CoordinationOptions { MaxDistanceAngstrom = 4.0 } }).RunAsync());
        Assert.NotEmpty(coordination.Centers);

        await using var mmc = await package.LoadJobAsync(2);
        Assert.NotNull(mmc.PrimaryState);
        Assert.Equal(SimulationKind.Mmc, mmc.Info.Kind);
        Assert.Equal(0.0, mmc.PrimaryState!.Metadata.SimulatedTimeS);
        var mmcDiffusion = Assert.Single(await new DiffusionEvaluation(
            package,
            new JobQuery { JobIds = [2] }).RunAsync());
        Assert.All(mmcDiffusion.Species, static entry => Assert.Null(entry.DTracer));
        Assert.Null(mmcDiffusion.Total.DTracer);
        var mmcStatic = Assert.Single(await new StaticTrackingEvaluation(
            package,
            new JobQuery { JobIds = [2] }).RunAsync());
        Assert.Empty(mmcStatic.Entries);
        var mmcJump = Assert.Single(await new JumpStatisticsEvaluation(
            package,
            new JobQuery { JobIds = [2] }).RunAsync());
        Assert.Empty(mmcJump.Trackers);
        var mmcMeta = Assert.Single(await new LatticeMetaEvaluation(
            package,
            new JobQuery { JobIds = [2] }).RunAsync());
        Assert.Equal(0.0, mmcMeta.SimulatedTimeS);

        await using var stateLess = await package.LoadJobAsync(3);
        Assert.Null(stateLess.PrimaryState);
        var variants = await new MmcfeEvaluation(package, new JobQuery { JobIds = [3, 4] }).RunAsync();
        Assert.Equal(2, variants.Count);
        foreach (var result in variants)
        {
            var variant = Assert.Single(result.Variants);
            Assert.Equal(2, variant.AlphaSamples);
            Assert.Equal(
                checked(jobs[result.JobId - 1].LatticeA * jobs[result.JobId - 1].LatticeB * jobs[result.JobId - 1].LatticeC),
                variant.UnitCellCount);
            Assert.NotNull(variant.FreeEnergyEvPerCell);
            Assert.NotEmpty(variant.EnergyCurve);
        }
    }
}
