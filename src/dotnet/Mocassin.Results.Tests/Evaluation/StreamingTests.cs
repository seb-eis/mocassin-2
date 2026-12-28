// SPDX-License-Identifier: MIT

using Mocassin.Results.Evaluation;
using Mocassin.Results.Packages;
using Mocassin.Results.State;
using Mocassin.Results.Tests.Packages.TestSupport;

namespace Mocassin.Results.Tests.Evaluation;

/// <summary>
/// Verifies bounded-parallel evaluation, ordered streaming, many-job scale, and lazy state blobs.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class StreamingTests
{
    [Fact]
    public async Task BoundedParallelEvaluationOrdersResultsAndDisposesContexts()
    {
        await using var package = await ResultPackage.OpenAsync(
            new ResultPackageOptions
            {
                PackagePath = RepositoryPaths.Combine("tests", "contracts", "package-v1.msl"),
                ResultsPath = RepositoryPaths.Combine("tests", "contracts", "package-v1.msr"),
                JobsRoot = RepositoryPaths.Combine("tests", "contracts", "job-folder"),
            },
            CancellationToken.None);
        var query = new JobQuery { JobIds = [1, 2] };
        var run = await new ParticleCountEvaluation(
            package,
            query,
            new EvaluationOptions { MaxDegreeOfParallelism = 1 }).RunWithOutcomesAsync();
        Assert.Equal(2, run.SelectedCount);
        Assert.Equal([1, 2], run.Results.Select(static result => result.JobId));
        Assert.Empty(run.Failures);
        Assert.All(run.Results, static result => Assert.True(result.Total > 0));
    }

    [Fact]
    public async Task ThousandStateLessJobsStreamInOrderAndCancelBetweenItems()
    {
        using var temp = new TemporaryDirectory();
        const int jobCount = 1000;
        var built = await PackageTestSupport.BuildAsync(temp.Path, 1);
        await ResultsTestSupport.DuplicateJobRowsAsync(built.Path, jobCount);
        var resultsPath = Path.Combine(temp.Path, "stream.msr");
        await ResultsTestSupport.CreateStoreAsync(
            resultsPath,
            ResultsTestSupport.HexSha256(await File.ReadAllBytesAsync(built.Path)),
            rows: [.. Enumerable.Range(1, jobCount).Select(static id => StoreRow.Completed(id))]);
        await using var package = await ResultPackage.OpenAsync(built.Path, resultsPath);
        var evaluation = new LatticeMetaEvaluation(
            package,
            JobQuery.All,
            new EvaluationOptions { MaxDegreeOfParallelism = 2 });
        var ids = new List<int>();
        await foreach (var item in evaluation.EvaluateJobsAsync())
        {
            Assert.True(item.IsSuccess);
            Assert.NotNull(item.Result);
            ids.Add(item.JobId);
        }

        Assert.Equal(Enumerable.Range(1, jobCount), ids);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            using var cts = new CancellationTokenSource();
            await foreach (var item in new LatticeMetaEvaluation(
                               package,
                               JobQuery.All,
                               new EvaluationOptions { MaxDegreeOfParallelism = 2 })
                           .EvaluateJobsAsync(cts.Token))
            {
                Assert.Equal(1, item.JobId);
                cts.Cancel();
            }
        });
    }

    [Fact]
    public async Task ThousandJobMetadataQueryNeverLoadsCorruptOrOversizeStateBlobs()
    {
        using var temp = new TemporaryDirectory();
        const int jobCount = 1000;
        var built = await PackageTestSupport.BuildAsync(temp.Path, 1);
        await ResultsTestSupport.DuplicateJobRowsAsync(built.Path, jobCount);
        var corrupt = new byte[1024];
        var oversized = new byte[4096];
        var rows = new List<StoreRow>(jobCount)
        {
            StoreRow.Completed(1),
        };
        for (var jobId = 2; jobId <= jobCount; jobId++)
        {
            if (jobId <= 500)
            {
                rows.Add(new StoreRow(
                    jobId,
                    RunState: corrupt,
                    RunStateSha256: new string('0', 64)));
            }
            else
            {
                rows.Add(new StoreRow(
                    jobId,
                    RunState: oversized,
                    RunStateSha256: ResultsTestSupport.HexSha256(oversized)));
            }
        }

        var resultsPath = Path.Combine(temp.Path, "lazy.msr");
        await ResultsTestSupport.CreateStoreAsync(
            resultsPath,
            ResultsTestSupport.HexSha256(await File.ReadAllBytesAsync(built.Path)),
            rows: [.. rows]);
        await using var package = await ResultPackage.OpenAsync(
            new ResultPackageOptions
            {
                PackagePath = built.Path,
                ResultsPath = resultsPath,
                StateReaderOptions = new McsReaderOptions
                {
                    MaxEncodedBytes = 2048,
                    MaxSingleArrayBytes = 2048,
                },
            },
            CancellationToken.None);
        var metadata = new List<JobInfo>();
        await foreach (var job in package.QueryJobsAsync(JobQuery.All))
        {
            metadata.Add(job);
        }

        Assert.Equal(jobCount, metadata.Count);
        Assert.Equal(1024, metadata.Single(static job => job.JobId == 2).Result!.RunStateLength);
        Assert.Equal(4096, metadata.Single(static job => job.JobId == 501).Result!.RunStateLength);

        var selected = Assert.Single(await new LatticeMetaEvaluation(
            package,
            new JobQuery { JobIds = [1] },
            new EvaluationOptions { MaxDegreeOfParallelism = 1 }).RunAsync());
        Assert.Equal(1, selected.JobId);

        var corruptFailure = await new ParticleCountEvaluation(
            package,
            new JobQuery { JobIds = [2] }).RunWithOutcomesAsync();
        Assert.Equal("RES004", Assert.Single(corruptFailure.Failures).Error.Code);
        var oversizedFailure = await new ParticleCountEvaluation(
            package,
            new JobQuery { JobIds = [501] }).RunWithOutcomesAsync();
        Assert.Equal("RES001", Assert.Single(oversizedFailure.Failures).Error.Code);
    }
}
