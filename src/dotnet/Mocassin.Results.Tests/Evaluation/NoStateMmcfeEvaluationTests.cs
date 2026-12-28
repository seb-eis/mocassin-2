// SPDX-License-Identifier: MIT

using Mocassin.Results.Evaluation;
using Mocassin.Results.Packages;
using Mocassin.Results.Tests.Evaluation.TestSupport;
using Mocassin.Results.Tests.Packages.TestSupport;

namespace Mocassin.Results.Tests.Evaluation;

/// <summary>
/// Verifies state-less evaluation behavior for NoSaving/--no-state jobs.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class NoStateMmcfeEvaluationTests
{
    private const double KbEv = 8.617333262e-5;

    [Fact]
    public async Task StateLessJobSupportsLatticeMetaAndMmcfeAndFailsStateRequiredQueriesWithRes010()
    {
        using var temp = new TemporaryDirectory();
        await using var sample = await EvaluationSample.CreateAsync(temp.Path, state: false);
        Assert.Null(sample.Context.PrimaryState);
        var jobTemperature = sample.Info.TemperatureK;
        var alphaMax = 2.0 * Math.Log(2.0) * KbEv * jobTemperature;
        var rows = BuildRows(jobTemperature, alphaMax);
        var dbPath = MmcfeDbFixture.DatabasePath(
            sample.Package.JobsRoot,
            sample.Info.JobId,
            sample.Package.Package.MaxJobId);
        await MmcfeDbFixture.WriteAsync(dbPath, sample.Info.JobId, "total", rows, 0.0, alphaMax, 2);
        var query = new JobQuery { JobIds = [sample.Info.JobId] };

        var lattice = Assert.Single(await new LatticeMetaEvaluation(sample.Package, query).RunAsync());
        Assert.Null(lattice.SimulatedTimeS);

        var mmcfe = Assert.Single(await new MmcfeEvaluation(sample.Package, query).RunAsync());
        Assert.Single(mmcfe.Variants);

        var evaluations = new object[]
        {
            new ParticleCountEvaluation(sample.Package, query),
            new EnsembleMetaEvaluation(sample.Package, query),
            new DisplacementEvaluation(sample.Package, query),
            new SquaredDisplacementEvaluation(sample.Package, query),
            new DiffusionEvaluation(sample.Package, query),
            new MobilityEvaluation(sample.Package, query),
            new TransitionMobilityEvaluation(sample.Package, query),
            new CorrelationEvaluation(sample.Package, query),
            new OnsagerEvaluation(sample.Package, query),
            new StaticTrackingEvaluation(sample.Package, query),
            new JumpStatisticsEvaluation(sample.Package, query),
            new CellSiteCoordinationEvaluation(sample.Package, query),
        };
        foreach (var evaluation in evaluations)
        {
            var failures = await RunFailuresAsync(evaluation);
            var failure = Assert.Single(failures);
            Assert.Equal(sample.Info.JobId, failure.JobId);
            Assert.Equal("RES010", failure.Error.Code);
        }
    }

    private static async Task<List<EvaluationFailure>> RunFailuresAsync(object evaluation)
    {
        var method = evaluation.GetType().GetMethod("RunWithOutcomesAsync")!;
        var task = (Task)method.Invoke(evaluation, [CancellationToken.None])!;
        await task.ConfigureAwait(false);
        var result = task.GetType().GetProperty("Result")!.GetValue(task)!;
        var results = (System.Collections.IEnumerable)result.GetType().GetProperty("Results")!.GetValue(result)!;
        var resultCount = 0;
        foreach (var _ in results)
        {
            resultCount++;
        }

        Assert.Equal(0, resultCount);
        var failures = (System.Collections.IEnumerable)result.GetType().GetProperty("Failures")!.GetValue(result)!;
        var failureList = new List<EvaluationFailure>();
        foreach (var failure in failures)
        {
            failureList.Add((EvaluationFailure)failure);
        }

        return failureList;
    }

    [Fact]
    public async Task RealNoStateAndNoSavingJobsEvaluateAndFailStateRequiredQueries()
    {
        await using var package = await ResultPackage.OpenAsync(
            new ResultPackageOptions
            {
                PackagePath = RepositoryPaths.Combine("tests", "contracts", "package-v1.msl"),
                ResultsPath = RepositoryPaths.Combine("tests", "contracts", "package-v1.msr"),
                JobsRoot = RepositoryPaths.Combine("tests", "contracts", "job-folder"),
            },
            CancellationToken.None);
        foreach (var jobId in new[] { 3, 4 })
        {
            await using var context = await package.LoadJobAsync(jobId);
            Assert.Null(context.PrimaryState);
            var query = new JobQuery { JobIds = [jobId] };
            var lattice = Assert.Single(await new LatticeMetaEvaluation(package, query).RunAsync());
            Assert.Null(lattice.SimulatedTimeS);
            var mmcfe = Assert.Single(await new MmcfeEvaluation(package, query).RunAsync());
            Assert.NotEmpty(mmcfe.Variants);
            var failed = await new ParticleCountEvaluation(package, query).RunWithOutcomesAsync();
            Assert.Equal("RES010", Assert.Single(failed.Failures).Error.Code);
        }

        var failures = await new ParticleCountEvaluation(
            package,
            new JobQuery { JobIds = [3, 4] }).RunWithOutcomesAsync();
        Assert.Equal([3, 4], failures.Failures.Select(static failure => failure.JobId));
        Assert.All(failures.Failures, static failure => Assert.Equal("RES010", failure.Error.Code));
        Assert.Empty(failures.Results);
    }

    private static List<MmcfeAlphaRow> BuildRows(double jobTemperature, double alphaMax)
    {
        var rows = new List<MmcfeAlphaRow>();
        var kt = KbEv * jobTemperature;
        for (var index = 0; index <= 2; index++)
        {
            var alpha = index == 2 ? alphaMax : alphaMax * index / 2.0;
            var histogram = new ulong[] { 200, (ulong)(100 / (1 << index)) };
            var logDos = new double[histogram.Length];
            for (var bin = 0; bin < histogram.Length; bin++)
            {
                logDos[bin] = Math.Log(histogram[bin]) + alpha * bin / kt;
            }

            rows.Add(new MmcfeAlphaRow(index, alpha, 0.0, 2.0, histogram, logDos));
        }

        return rows;
    }
}
