// SPDX-License-Identifier: MIT

using Mocassin.Core.Model.Simulations;
using Mocassin.Results.Packages;
using Mocassin.Results.Store;
using Mocassin.Results.Tests.Packages.TestSupport;

namespace Mocassin.Results.Tests.Packages;

/// <summary>
/// Verifies metadata-first job queries, filters, joins, and lazy state blobs.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class JobQueryTests
{
    [Fact]
    public async Task QueriesJoinResultMetadataAndApplyEveryFilter()
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path, jobCount: 6);
        var jobs = (await new MslPackageJobReader().ReadJobsAsync(built.Path, 0, 200)).Jobs;
        Assert.Equal(6, jobs.Length);
        var resultsPath = Path.ChangeExtension(built.Path, ".msr");
        await ResultsTestSupport.CreateStoreAsync(
            resultsPath,
            ResultsTestSupport.HexSha256(await File.ReadAllBytesAsync(built.Path)),
            rows:
            [
                new StoreRow(1, ResultStatus.Completed),
                new StoreRow(2, ResultStatus.Failed, ExitCode: 10, ErrorMessage: "boom"),
                new StoreRow(3, ResultStatus.Cancelled, ExitCode: 15),
                new StoreRow(99, ResultStatus.Completed),
            ]);

        await using var package = await ResultPackage.OpenAsync(built.Path);
        var all = await Collect(package.QueryJobsAsync(JobQuery.All));
        Assert.Equal([1, 2, 3, 4, 5, 6], all.Select(static job => job.JobId));
        Assert.Null(all[3].Result);
        Assert.Equal(ResultStatus.Completed, all[0].Result!.Status);
        Assert.Equal(ResultStatus.Failed, all[1].Result!.Status);

        var selected = await Collect(package.QueryJobsAsync(new JobQuery { JobIds = [2, 5] }));
        Assert.Equal([2, 5], selected.Select(static job => job.JobId));

        var kmc = await Collect(package.QueryJobsAsync(new JobQuery { Kind = SimulationKind.Kmc }));
        Assert.Equal(6, kmc.Count);
        var mmc = await Collect(package.QueryJobsAsync(new JobQuery { Kind = SimulationKind.Mmc }));
        Assert.Empty(mmc);

        var collection = await Collect(package.QueryJobsAsync(new JobQuery { CollectionName = jobs[0].CollectionName }));
        Assert.Contains(collection, job => job.JobId == jobs[0].JobId);
        Assert.All(collection, job => Assert.Equal(jobs[0].CollectionName, job.CollectionName));
        var config = await Collect(package.QueryJobsAsync(new JobQuery { ConfigName = jobs[0].ConfigName }));
        Assert.Contains(config, job => job.JobId == jobs[0].JobId);
        Assert.All(config, job => Assert.Equal(jobs[0].ConfigName, job.ConfigName));

        var minTemperature = jobs.Min(static job => job.TemperatureK);
        var maxTemperature = jobs.Max(static job => job.TemperatureK);
        var atMin = await Collect(package.QueryJobsAsync(new JobQuery
        {
            MinTemperatureK = minTemperature,
            MaxTemperatureK = minTemperature,
        }));
        Assert.NotEmpty(atMin);
        Assert.All(atMin, job => Assert.Equal(minTemperature, job.TemperatureK));
        var aboveMax = await Collect(package.QueryJobsAsync(new JobQuery { MinTemperatureK = maxTemperature + 1 }));
        Assert.Empty(aboveMax);

        var field = all[0].ElectricFieldVm;
        var fieldRows = await Collect(package.QueryJobsAsync(new JobQuery
        {
            MinElectricFieldVm = field,
            MaxElectricFieldVm = field,
        }));
        Assert.NotEmpty(fieldRows);
        Assert.All(fieldRows, job => Assert.Equal(field, job.ElectricFieldVm));

        var status = await Collect(package.QueryJobsAsync(new JobQuery { Status = ResultStatus.Failed }));
        Assert.Equal([2], status.Select(static job => job.JobId));
        var completed = await Collect(package.QueryJobsAsync(new JobQuery { Status = ResultStatus.Completed }));
        Assert.Equal([1], completed.Select(static job => job.JobId));

        var minMcsp = all.Min(static job => job.TargetMcsp);
        var mcsp = await Collect(package.QueryJobsAsync(new JobQuery { MinTargetMcsp = minMcsp, MaxTargetMcsp = minMcsp }));
        Assert.NotEmpty(mcsp);
        Assert.All(mcsp, job => Assert.Equal(minMcsp, job.TargetMcsp));
    }

    [Fact]
    public async Task MetadataQueryNeverLoadsStateBlob()
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path, jobCount: 1);
        var corrupt = new byte[1024];
        var resultsPath = Path.ChangeExtension(built.Path, ".msr");
        await ResultsTestSupport.CreateStoreAsync(
            resultsPath,
            ResultsTestSupport.HexSha256(await File.ReadAllBytesAsync(built.Path)),
            rows:
            [
                new StoreRow(
                    1,
                    RunState: corrupt,
                    RunStateSha256: new string('0', 64)),
            ]);

        await using var package = await ResultPackage.OpenAsync(built.Path);
        var jobs = await Collect(package.QueryJobsAsync(JobQuery.All));
        Assert.Single(jobs);
        Assert.Equal(corrupt.Length, jobs[0].Result!.RunStateLength);
        Assert.Equal(new string('0', 64), jobs[0].Result!.RunStateSha256);
        var exception = await Assert.ThrowsAsync<Mocassin.Results.Diagnostics.ResultsException>(() =>
            package.LoadJobAsync(1));
        Assert.Equal("RES004", exception.Code);
    }

    [Fact]
    public async Task MissingResultRowIsNotReturnedAndLoadJobReportsRes010()
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path, jobCount: 2);
        var resultsPath = Path.ChangeExtension(built.Path, ".msr");
        await ResultsTestSupport.CreateStoreAsync(
            resultsPath,
            ResultsTestSupport.HexSha256(await File.ReadAllBytesAsync(built.Path)),
            rows: [StoreRow.Completed(1)]);
        await using var package = await ResultPackage.OpenAsync(built.Path);
        var all = await Collect(package.QueryJobsAsync(JobQuery.All));
        Assert.Equal(2, all.Count);
        Assert.Null(all[1].Result);
        var exception = await Assert.ThrowsAsync<Mocassin.Results.Diagnostics.ResultsException>(() =>
            package.LoadJobAsync(2));
        Assert.Equal("RES010", exception.Code);
        Assert.Equal(2, exception.JobId);
    }

    [Fact]
    public async Task InvalidRangeAndCancellationFailCleanly()
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path, jobCount: 1);
        var resultsPath = Path.ChangeExtension(built.Path, ".msr");
        await ResultsTestSupport.CreateStoreAsync(
            resultsPath,
            ResultsTestSupport.HexSha256(await File.ReadAllBytesAsync(built.Path)),
            rows: [StoreRow.Completed(1)]);
        await using var package = await ResultPackage.OpenAsync(built.Path);
        await Assert.ThrowsAsync<ArgumentException>(() => Collect(package.QueryJobsAsync(
            new JobQuery { MinTemperatureK = 2, MaxTemperatureK = 1 })));
        await Assert.ThrowsAsync<ArgumentException>(() => Collect(package.QueryJobsAsync(
            new JobQuery { MinElectricFieldVm = 2, MaxElectricFieldVm = 1 })));
        await Assert.ThrowsAsync<ArgumentException>(() => Collect(package.QueryJobsAsync(
            new JobQuery { MinTargetMcsp = 2, MaxTargetMcsp = 1 })));

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Collect(package.QueryJobsAsync(JobQuery.All, cts.Token)));
    }

    private static async Task<List<JobInfo>> Collect(IAsyncEnumerable<JobInfo> source)
    {
        var result = new List<JobInfo>();
        await foreach (var item in source)
        {
            result.Add(item);
        }

        return result;
    }
}
