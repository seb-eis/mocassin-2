// SPDX-License-Identifier: MIT

using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Mocassin.Packages.Build;
using Mocassin.Results.Packages;
using Mocassin.Results.Tests.Packages.TestSupport;

namespace Mocassin.Results.Tests.Packages;

[Trait("Tier", "PR-fast")]
public sealed class PackageJobReaderTests
{
    [Fact]
    public async Task ReadJobsReturnsAscendingRowsMatchingInspectionCountsAndFields()
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path, jobCount: 6);
        var inspection = await new MslPackageInspector().InspectAsync(built.Path);

        var page = await new MslPackageJobReader().ReadJobsAsync(built.Path, 0, 100);

        Assert.Equal(0, page.Offset);
        Assert.Equal(inspection.JobCount, page.TotalCount);
        Assert.Equal(6, page.Jobs.Length);
        Assert.Equal([1, 2, 3, 4, 5, 6], page.Jobs.Select(static job => job.JobId).ToArray());
        Assert.All(page.Jobs, static job =>
        {
            Assert.Equal("kmc", job.Kind);
            Assert.False(string.IsNullOrWhiteSpace(job.CollectionName));
            Assert.False(string.IsNullOrWhiteSpace(job.ConfigName));
            Assert.True(job.TemperatureK > 0);
            Assert.True(job.LatticeA > 0);
            Assert.True(job.LatticeB > 0);
            Assert.True(job.LatticeC > 0);
            Assert.NotNull(job.DopingInfo);
        });
    }

    [Fact]
    public async Task ReadJobsPagesCoverAllRowsWithBoundedPageSize()
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path, jobCount: 5);
        var reader = new MslPackageJobReader();

        var first = await reader.ReadJobsAsync(built.Path, 0, 2);
        var second = await reader.ReadJobsAsync(built.Path, 2, 2);
        var third = await reader.ReadJobsAsync(built.Path, 4, 2);

        Assert.Equal([1, 2], first.Jobs.Select(static job => job.JobId).ToArray());
        Assert.Equal([3, 4], second.Jobs.Select(static job => job.JobId).ToArray());
        Assert.Equal([5], third.Jobs.Select(static job => job.JobId).ToArray());
        Assert.Equal(5, third.TotalCount);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => reader.ReadJobsAsync(built.Path, 0, 0));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => reader.ReadJobsAsync(built.Path, 0, 1001));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => reader.ReadJobsAsync(built.Path, -1, 10));
    }

    [Fact]
    public async Task ReadJobsOnPartialPackagePreservesFullExpansionGaps()
    {
        using var temp = new TemporaryDirectory();
        var projectPath = RepositoryPaths.Combine(PackageTestSupport.Sample);
        var target = Path.Combine(temp.Path, "partial.msl");
        var result = await new BuildPipeline().BuildToCompletionAsync(new BuildRequest
        {
            ProjectPath = projectPath,
            TargetPath = target,
            JobSelection = "2,5",
        });
        Assert.Equal(BuildStatus.Succeeded, result.Status);

        var page = await new MslPackageJobReader().ReadJobsAsync(target, 0, 200);

        Assert.Equal(2, page.TotalCount);
        Assert.Equal([2, 5], page.Jobs.Select(static job => job.JobId).ToArray());
    }

    [Fact]
    public async Task ReadJobsBeyondEndReturnsEmptyPageWithTotal()
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path, jobCount: 2);

        var page = await new MslPackageJobReader().ReadJobsAsync(built.Path, 10, 200);

        Assert.Equal(10, page.Offset);
        Assert.Equal(2, page.TotalCount);
        Assert.Empty(page.Jobs);
    }

    [Fact]
    public async Task ReadJobsOpensReadOnlyCreatesNoSidecarsAndDoesNotMutateFile()
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path, jobCount: 3);
        var before = Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(built.Path)));

        await new MslPackageJobReader().ReadJobsAsync(built.Path, 0, 200);

        var after = Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(built.Path)));
        Assert.Equal(before, after);
        Assert.False(File.Exists(built.Path + "-wal"));
        Assert.False(File.Exists(built.Path + "-shm"));
    }

    [Fact]
    public async Task ReadJobsRejectsMissingInvalidOrUnsupportedPackageWithoutUnboundedAllocation()
    {
        using var temp = new TemporaryDirectory();
        var reader = new MslPackageJobReader();
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            reader.ReadJobsAsync(Path.Combine(temp.Path, "missing.msl"), 0, 10));

        var text = Path.Combine(temp.Path, "text.msl");
        await File.WriteAllTextAsync(text, "not a sqlite database");
        await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadJobsAsync(text, 0, 10));

        var sqlite = Path.Combine(temp.Path, "other.msl");
        await using (var connection = new SqliteConnection(
                         new SqliteConnectionStringBuilder { DataSource = sqlite, Pooling = false }.ToString()))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE jobs(job_id INTEGER);";
            await command.ExecuteNonQueryAsync();
        }

        await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadJobsAsync(sqlite, 0, 10));
    }
}
