// SPDX-License-Identifier: MIT

using Mocassin.Results.Context;
using Mocassin.Results.Diagnostics;
using Mocassin.Results.Evaluation;
using Mocassin.Results.Packages;
using Mocassin.Results.Tests.Packages.TestSupport;

namespace Mocassin.Results.Tests.Evaluation;

/// <summary>
/// Verifies all selected jobs are evaluated, failures retain job order, and cancellation stops.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class EvaluationFailureOrderTests
{
    [Fact]
    public async Task FailuresFirstAndLastStillEvaluateMiddleAndPreserveOrderedOutcomes()
    {
        using var temp = new TemporaryDirectory();
        var (package, jobs, resultsPath) = await CreateThreeJobPackageAsync(
            temp.Path,
            validJobIds: [2]);
        _ = jobs;
        var evaluation = new ParticleCountEvaluation(package, JobQuery.All);
        var run = await evaluation.RunWithOutcomesAsync();
        Assert.Equal(3, run.SelectedCount);
        Assert.Equal([2], run.Results.Select(static result => result.JobId));
        Assert.Equal([1, 3], run.Failures.Select(static failure => failure.JobId));
        Assert.All(run.Failures, static failure => Assert.Equal("RES010", failure.Error.Code));
        Assert.Equal([1, 3], evaluation.Failures.Select(static failure => failure.JobId));
        Assert.Equal([2], evaluation.Result.Select(static result => result.JobId));

        var throwing = new ParticleCountEvaluation(package, JobQuery.All);
        var exception = await Assert.ThrowsAsync<ResultsException>(() => throwing.RunAsync());
        Assert.Equal("RES010", exception.Code);
        Assert.Equal(1, exception.JobId);
        Assert.Equal([2], throwing.Result.Select(static result => result.JobId));
        Assert.Equal([1, 3], throwing.Failures.Select(static failure => failure.JobId));

        var yielded = new List<EvaluationItem<ParticleCountResult>>();
        await foreach (var item in new ParticleCountEvaluation(package, JobQuery.All).EvaluateJobsAsync())
        {
            yielded.Add(item);
        }

        Assert.Equal([1, 2, 3], yielded.Select(static item => item.JobId));
        Assert.False(yielded[0].IsSuccess);
        Assert.True(yielded[1].IsSuccess);
        Assert.False(yielded[2].IsSuccess);
        Assert.Equal(2, yielded[1].Result!.JobId);
        Assert.NotNull(resultsPath);
    }

    [Fact]
    public async Task FailureInMiddleStillEvaluatesLaterJobsAndHandlesOtherPatterns()
    {
        using var temp = new TemporaryDirectory();
        var (package, _, _) = await CreateThreeJobPackageAsync(temp.Path, validJobIds: [1, 3]);
        var run = await new ParticleCountEvaluation(package, JobQuery.All).RunWithOutcomesAsync();
        Assert.Equal([1, 3], run.Results.Select(static result => result.JobId));
        Assert.Equal([2], run.Failures.Select(static failure => failure.JobId));

        using var temp2 = new TemporaryDirectory();
        var (package2, _, _) = await CreateThreeJobPackageAsync(temp2.Path, validJobIds: [1, 2]);
        var run2 = await new ParticleCountEvaluation(package2, JobQuery.All).RunWithOutcomesAsync();
        Assert.Equal([1, 2], run2.Results.Select(static result => result.JobId));
        Assert.Equal([3], run2.Failures.Select(static failure => failure.JobId));
    }

    [Fact]
    public async Task HostileStatesFailPerJobAsRes002WithoutAbortingOtherJobs()
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path, 3);
        var contextPath = Path.Combine(temp.Path, "context.msr");
        var (model, jobs) = await ResultsTestSupport.ReadPackageContextAsync(built.Path, contextPath);
        var valid = ResultsTestSupport.SerializeDocument(ResultsTestSupport.MakeKmcState(jobs[0], model));
        var huge = ResultsTestSupport.SerializeDocument(ResultsTestSupport.MakeKmcState(
            jobs[1],
            model,
            configure: doc => doc.Metadata.LatticeSize = [uint.MaxValue, uint.MaxValue, uint.MaxValue]));
        var nil = ResultsTestSupport.SerializeDocument(ResultsTestSupport.MakeKmcState(
            jobs[2],
            model,
            configure: doc => doc.Counters[0] = null!));
        var resultsPath = Path.Combine(temp.Path, "hostile-evaluation.msr");
        await ResultsTestSupport.CreateStoreAsync(
            resultsPath,
            ResultsTestSupport.HexSha256(await File.ReadAllBytesAsync(built.Path)),
            rows:
            [
                new StoreRow(jobs[0].JobId, RunState: valid, RunStateSha256: ResultsTestSupport.HexSha256(valid)),
                new StoreRow(jobs[1].JobId, RunState: huge, RunStateSha256: ResultsTestSupport.HexSha256(huge)),
                new StoreRow(jobs[2].JobId, RunState: nil, RunStateSha256: ResultsTestSupport.HexSha256(nil)),
            ]);
        await using var package = await ResultPackage.OpenAsync(built.Path, resultsPath);
        var run = await new ParticleCountEvaluation(package, JobQuery.All).RunWithOutcomesAsync();

        Assert.Equal(3, run.SelectedCount);
        Assert.Equal([jobs[0].JobId], run.Results.Select(static result => result.JobId));
        Assert.Equal([jobs[1].JobId, jobs[2].JobId], run.Failures.Select(static failure => failure.JobId));
        Assert.All(run.Failures, static failure => Assert.Equal("RES002", failure.Error.Code));
        foreach (var job in jobs.Skip(1))
        {
            var exception = await Assert.ThrowsAsync<ResultsException>(() => package.LoadJobAsync(job.JobId));
            Assert.Equal("RES002", exception.Code);
            Assert.Equal(job.JobId, exception.JobId);
        }
    }

    [Fact]
    public async Task MalformedPreScanStateFailsPerJobAsRes001WithoutAbortingOtherJobs()
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path, 2);
        var contextPath = Path.Combine(temp.Path, "context.msr");
        var (model, jobs) = await ResultsTestSupport.ReadPackageContextAsync(built.Path, contextPath);
        var valid = ResultsTestSupport.SerializeDocument(ResultsTestSupport.MakeKmcState(jobs[0], model));
        var malformed = new byte[] { 0x82, 0xA1, (byte)'a', 0xA1, (byte)'b' };
        var resultsPath = Path.Combine(temp.Path, "malformed-evaluation.msr");
        await ResultsTestSupport.CreateStoreAsync(
            resultsPath,
            ResultsTestSupport.HexSha256(await File.ReadAllBytesAsync(built.Path)),
            rows:
            [
                new StoreRow(jobs[0].JobId, RunState: valid, RunStateSha256: ResultsTestSupport.HexSha256(valid)),
                new StoreRow(
                    jobs[1].JobId,
                    RunState: malformed,
                    RunStateSha256: ResultsTestSupport.HexSha256(malformed)),
            ]);
        await using var package = await ResultPackage.OpenAsync(built.Path, resultsPath);
        var run = await new ParticleCountEvaluation(package, JobQuery.All).RunWithOutcomesAsync();

        Assert.Equal(2, run.SelectedCount);
        Assert.Equal([jobs[0].JobId], run.Results.Select(static result => result.JobId));
        var failure = Assert.Single(run.Failures);
        Assert.Equal(jobs[1].JobId, failure.JobId);
        Assert.Equal("RES001", failure.Error.Code);
        var exception = await Assert.ThrowsAsync<ResultsException>(() => package.LoadJobAsync(jobs[1].JobId));
        Assert.Equal("RES001", exception.Code);
        Assert.Equal(jobs[1].JobId, exception.JobId);
    }

    [Fact]
    public async Task CancellationStopsEnumerationAndIsNotAJobFailure()
    {
        using var temp = new TemporaryDirectory();
        var (package, _, _) = await CreateThreeJobPackageAsync(temp.Path, validJobIds: [1, 2, 3]);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new ParticleCountEvaluation(package, JobQuery.All).RunWithOutcomesAsync(cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in new ParticleCountEvaluation(package, JobQuery.All).EvaluateJobsAsync(cts.Token))
            {
            }
        });
    }

    [Fact]
    public async Task EvaluateJobsStreamDoesNotPopulateOrClearLegacyResultAndFailures()
    {
        using var temp = new TemporaryDirectory();
        var (package, _, _) = await CreateThreeJobPackageAsync(temp.Path, validJobIds: [1, 2, 3]);
        var evaluation = new ParticleCountEvaluation(package, JobQuery.All);
        Assert.Empty(evaluation.Result);
        Assert.Empty(evaluation.Failures);

        var streamed = new List<int>();
        await foreach (var item in evaluation.EvaluateJobsAsync())
        {
            Assert.True(item.IsSuccess);
            streamed.Add(item.JobId);
        }

        Assert.Equal([1, 2, 3], streamed);
        Assert.Empty(evaluation.Result);
        Assert.Empty(evaluation.Failures);

        await evaluation.RunWithOutcomesAsync();
        Assert.Equal([1, 2, 3], evaluation.Result.Select(static result => result.JobId));
        Assert.Empty(evaluation.Failures);

        await foreach (var _ in evaluation.EvaluateJobsAsync())
        {
        }

        Assert.Equal([1, 2, 3], evaluation.Result.Select(static result => result.JobId));
        Assert.Empty(evaluation.Failures);
    }

    [Fact]
    public async Task EvaluateJobsStopsEarlyAndCancelsWithinTheBoundedBuffer()
    {
        using var earlyTemp = new TemporaryDirectory();
        var (earlyPackage, _, _) = await CreateThreeJobPackageAsync(earlyTemp.Path, validJobIds: [1, 2, 3]);
        var early = new CountingParticleCountEvaluation(
            earlyPackage,
            JobQuery.All,
            new EvaluationOptions { MaxDegreeOfParallelism = 1 });
        await using (var enumerator = early.EvaluateJobsAsync().GetAsyncEnumerator())
        {
            Assert.True(await enumerator.MoveNextAsync());
            Assert.Equal(1, enumerator.Current.JobId);
            Assert.True(enumerator.Current.IsSuccess);
        }

        Assert.InRange(early.EvaluateCount, 1, 2);
        var full = new CountingParticleCountEvaluation(
            earlyPackage,
            JobQuery.All,
            new EvaluationOptions { MaxDegreeOfParallelism = 1 });
        await foreach (var _ in full.EvaluateJobsAsync())
        {
        }

        Assert.Equal(3, full.EvaluateCount);

        using var cancelTemp = new TemporaryDirectory();
        var (cancelPackage, _, _) = await CreateThreeJobPackageAsync(cancelTemp.Path, validJobIds: [1, 2, 3]);
        var cancel = new CountingParticleCountEvaluation(
            cancelPackage,
            JobQuery.All,
            new EvaluationOptions { MaxDegreeOfParallelism = 1 });
        using var cts = new CancellationTokenSource();
        await using var cancelEnumerator = cancel.EvaluateJobsAsync(cts.Token).GetAsyncEnumerator();
        Assert.True(await cancelEnumerator.MoveNextAsync());
        Assert.Equal(1, cancelEnumerator.Current.JobId);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelEnumerator.MoveNextAsync().AsTask());
        Assert.InRange(cancel.EvaluateCount, 1, 2);
    }

    private sealed class CountingParticleCountEvaluation(
        ResultPackage package,
        JobQuery query,
        EvaluationOptions options) : JobEvaluation<ParticleCountResult>(package, query, options)
    {
        public int EvaluateCount { get; private set; }

        protected override ParticleCountResult Evaluate(JobContext job)
        {
            EvaluateCount++;
            return new ParticleCountResult(job.Info.JobId, [], 1);
        }
    }

    private static async Task<(ResultPackage Package, List<JobInfo> Jobs, string ResultsPath)> CreateThreeJobPackageAsync(
        string directory,
        IReadOnlyList<int> validJobIds)
    {
        var built = await PackageTestSupport.BuildAsync(directory, 3);
        var contextPath = Path.Combine(directory, "context.msr");
        var (model, jobs) = await ResultsTestSupport.ReadPackageContextAsync(built.Path, contextPath);
        var rows = new List<StoreRow>();
        foreach (var job in jobs)
        {
            if (!validJobIds.Contains(job.JobId))
            {
                continue;
            }

            var bytes = ResultsTestSupport.SerializeDocument(ResultsTestSupport.MakeKmcState(job, model));
            rows.Add(new StoreRow(
                job.JobId,
                RunState: bytes,
                RunStateSha256: ResultsTestSupport.HexSha256(bytes)));
        }

        var resultsPath = Path.Combine(directory, "evaluation.msr");
        await ResultsTestSupport.CreateStoreAsync(
            resultsPath,
            ResultsTestSupport.HexSha256(await File.ReadAllBytesAsync(built.Path)),
            rows: [.. rows]);
        var package = await ResultPackage.OpenAsync(built.Path, resultsPath);
        return (package, jobs, resultsPath);
    }
}
