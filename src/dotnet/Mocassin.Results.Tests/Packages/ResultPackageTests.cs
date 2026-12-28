// SPDX-License-Identifier: MIT

using Microsoft.Data.Sqlite;
using Mocassin.Results.Diagnostics;
using Mocassin.Results.Packages;
using Mocassin.Results.Tests.Packages.TestSupport;

namespace Mocassin.Results.Tests.Packages;

/// <summary>
/// Verifies read-only package/results opening, binding, model cache, and disposal.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ResultPackageTests
{
    [Fact]
    public async Task OpensReadOnlyWithDefaultResultsPathAndReadsModelWithoutMutation()
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path, jobCount: 2);
        var packageHash = ResultsTestSupport.HexSha256(await File.ReadAllBytesAsync(built.Path));
        var packageBefore = await File.ReadAllBytesAsync(built.Path);
        var resultsPath = Path.ChangeExtension(built.Path, ".msr");
        await ResultsTestSupport.CreateStoreAsync(
            resultsPath,
            packageHash,
            rows: [StoreRow.Completed(1), StoreRow.Completed(2)]);

        await using var package = await ResultPackage.OpenAsync(built.Path);
        Assert.Equal(Path.GetFullPath(built.Path), package.PackagePath);
        Assert.Equal(Path.GetFullPath(resultsPath), package.ResultsPath);
        Assert.Equal(Path.GetFullPath(temp.Path), package.JobsRoot);
        Assert.Equal(packageHash, package.Package.Sha256);
        Assert.Equal(1, package.Package.FormatVersion);
        Assert.Equal(2, package.Package.JobCount);
        Assert.Equal(2, package.Package.MaxJobId);
        Assert.Equal(2, package.Results.ResultCount);
        Assert.Equal(packageHash, package.Results.PackageSignature);

        var jobs = new List<JobInfo>();
        await foreach (var job in package.QueryJobsAsync(JobQuery.All))
        {
            jobs.Add(job);
        }

        Assert.Equal([1, 2], jobs.Select(static job => job.JobId));
        Assert.All(jobs, job => Assert.NotNull(job.Result));
        var model = await package.LoadModelAsync(jobs[0].ModelSignature);
        Assert.Equal(jobs[0].ModelSignature, model.Signature);
        Assert.Equal(built.Applied.ModelSignature, model.ModelSignature);
        Assert.Equal(built.Applied.CompiledModel.Structure.Positions.Length, model.PositionCount);
        Assert.Equal(model.PositionCount, model.Positions.Length);
        Assert.True(model.HasFractionalPositions);
        Assert.All(model.Positions, static position =>
        {
            Assert.NotNull(position.Fractional);
            Assert.True(position.Fractional.Value.IsFinite);
            Assert.Equal(4, position.Vector4.Length);
            Assert.Equal(new[] { 0, 0, 0, position.Vector4[3] }, position.Vector4.ToArray());
        });

        var again = await package.LoadModelAsync(jobs[0].ModelSignature);
        Assert.Same(model, again);

        Assert.Equal(packageBefore, await File.ReadAllBytesAsync(built.Path));
        Assert.False(File.Exists(built.Path + "-wal"));
        Assert.False(File.Exists(built.Path + "-shm"));
        Assert.False(File.Exists(resultsPath + "-wal"));
        Assert.False(File.Exists(resultsPath + "-shm"));
    }

    [Fact]
    public async Task OpenDoesNotDecodePayloadsAndCorruptPayloadFailsOnlyOnLoadModel()
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path, jobCount: 1);
        var resultsPath = Path.ChangeExtension(built.Path, ".msr");
        var packageHash = ResultsTestSupport.HexSha256(await File.ReadAllBytesAsync(built.Path));
        await ResultsTestSupport.CreateStoreAsync(resultsPath, packageHash, rows: [StoreRow.Completed(1)]);

        await using (var connection = await PackageTestSupport.OpenReadWriteAsync(built.Path))
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "UPDATE models SET payload = $payload;";
            command.Parameters.Add("$payload", SqliteType.Blob).Value = new byte[] { 1, 2, 3, 4 };
            await command.ExecuteNonQueryAsync();
        }

        var corruptedHash = ResultsTestSupport.HexSha256(await File.ReadAllBytesAsync(built.Path));
        await ResultsTestSupport.CreateStoreAsync(resultsPath, corruptedHash, rows: [StoreRow.Completed(1)]);
        await using var package = await ResultPackage.OpenAsync(built.Path);
        var jobs = new List<JobInfo>();
        await foreach (var job in package.QueryJobsAsync(JobQuery.All))
        {
            jobs.Add(job);
        }

        Assert.Single(jobs);
        var exception = await Assert.ThrowsAsync<ResultsException>(() => package.LoadModelAsync(jobs[0].ModelSignature));
        Assert.StartsWith("PKG", exception.Code, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RejectsBindingMismatchAndMalformedStore()
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path, jobCount: 1);
        var resultsPath = Path.ChangeExtension(built.Path, ".msr");
        await ResultsTestSupport.CreateStoreAsync(resultsPath, new string('0', 64), rows: [StoreRow.Completed(1)]);
        var mismatch = await Assert.ThrowsAsync<ResultsException>(() => ResultPackage.OpenAsync(built.Path));
        Assert.Equal("RES006", mismatch.Code);

        await ResultsTestSupport.CreateStoreAsync(resultsPath, ResultsTestSupport.HexSha256(await File.ReadAllBytesAsync(built.Path)), 2, [StoreRow.Completed(1)]);
        var formatMismatch = await Assert.ThrowsAsync<ResultsException>(() => ResultPackage.OpenAsync(built.Path));
        Assert.Equal("RES006", formatMismatch.Code);

        File.Delete(resultsPath);
        var missing = await Assert.ThrowsAsync<ResultsException>(() => ResultPackage.OpenAsync(built.Path));
        Assert.Equal("RES005", missing.Code);

        await File.WriteAllTextAsync(resultsPath, "not a sqlite results store");
        var corrupt = await Assert.ThrowsAsync<ResultsException>(() => ResultPackage.OpenAsync(built.Path));
        Assert.Equal("RES005", corrupt.Code);

        await File.WriteAllTextAsync(resultsPath + "-wal", "sidecar");
        await ResultsTestSupport.CreateStoreAsync(resultsPath, ResultsTestSupport.HexSha256(await File.ReadAllBytesAsync(built.Path)), rows: [StoreRow.Completed(1)]);
        await File.WriteAllTextAsync(resultsPath + "-wal", "sidecar");
        var sidecar = await Assert.ThrowsAsync<ResultsException>(() => ResultPackage.OpenAsync(built.Path));
        Assert.Equal("RES005", sidecar.Code);
        File.Delete(resultsPath + "-wal");
    }

    [Fact]
    public async Task RejectsMalformedPackageWithPkgCodes()
    {
        using var temp = new TemporaryDirectory();
        var missing = await Assert.ThrowsAsync<ResultsException>(() =>
            ResultPackage.OpenAsync(Path.Combine(temp.Path, "missing.msl")));
        Assert.StartsWith("PKG", missing.Code, StringComparison.Ordinal);

        var text = Path.Combine(temp.Path, "text.msl");
        await File.WriteAllTextAsync(text, "not a package");
        var invalid = await Assert.ThrowsAsync<ResultsException>(() => ResultPackage.OpenAsync(text));
        Assert.StartsWith("PKG", invalid.Code, StringComparison.Ordinal);

        var built = await PackageTestSupport.BuildAsync(temp.Path, jobCount: 1);
        var resultsPath = Path.ChangeExtension(built.Path, ".msr");
        await ResultsTestSupport.CreateStoreAsync(
            resultsPath,
            ResultsTestSupport.HexSha256(await File.ReadAllBytesAsync(built.Path)),
            rows: [StoreRow.Completed(1)]);
        await File.WriteAllTextAsync(built.Path + "-wal", "sidecar");
        var sidecar = await Assert.ThrowsAsync<ResultsException>(() => ResultPackage.OpenAsync(built.Path));
        Assert.StartsWith("PKG", sidecar.Code, StringComparison.Ordinal);
        File.Delete(built.Path + "-wal");
    }

    [Theory]
    [InlineData("TRUNCATE")]
    [InlineData("PERSIST")]
    public async Task NonDeleteJournalPackageIsRejectedWithoutMutation(string mode)
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path, jobCount: 1);
        await ResultsTestSupport.PutNonDeleteJournalModeAsync(built.Path, mode);
        var journalPath = built.Path + "-journal";
        Assert.True(File.Exists(journalPath));
        var bytesBefore = await File.ReadAllBytesAsync(built.Path);
        var journalBefore = await File.ReadAllBytesAsync(journalPath);
        var entriesBefore = Directory.EnumerateFileSystemEntries(temp.Path).Order(StringComparer.Ordinal).ToArray();

        var exception = await Assert.ThrowsAsync<ResultsException>(() => ResultPackage.OpenAsync(built.Path));
        Assert.Equal("PKG008", exception.Code);
        Assert.Equal(bytesBefore, await File.ReadAllBytesAsync(built.Path));
        Assert.Equal(journalBefore, await File.ReadAllBytesAsync(journalPath));
        Assert.Equal(
            entriesBefore,
            Directory.EnumerateFileSystemEntries(temp.Path).Order(StringComparer.Ordinal).ToArray());
    }

    [Theory]
    [InlineData("TRUNCATE")]
    [InlineData("PERSIST")]
    public async Task NonDeleteJournalResultsStoreIsRejectedWithoutMutation(string mode)
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path, jobCount: 1);
        var resultsPath = Path.ChangeExtension(built.Path, ".msr");
        await ResultsTestSupport.CreateStoreAsync(
            resultsPath,
            ResultsTestSupport.HexSha256(await File.ReadAllBytesAsync(built.Path)),
            rows: [StoreRow.Completed(1)]);
        await ResultsTestSupport.PutNonDeleteJournalModeAsync(resultsPath, mode);
        var journalPath = resultsPath + "-journal";
        Assert.True(File.Exists(journalPath));
        var bytesBefore = await File.ReadAllBytesAsync(resultsPath);
        var journalBefore = await File.ReadAllBytesAsync(journalPath);
        var entriesBefore = Directory.EnumerateFileSystemEntries(temp.Path).Order(StringComparer.Ordinal).ToArray();

        var exception = await Assert.ThrowsAsync<ResultsException>(() => ResultPackage.OpenAsync(built.Path, resultsPath));
        Assert.Equal("RES005", exception.Code);
        Assert.Equal(bytesBefore, await File.ReadAllBytesAsync(resultsPath));
        Assert.Equal(journalBefore, await File.ReadAllBytesAsync(journalPath));
        Assert.Equal(
            entriesBefore,
            Directory.EnumerateFileSystemEntries(temp.Path).Order(StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public async Task WalModePackageWithoutSidecarsIsRejectedWithoutCreatingSidecars()
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path, jobCount: 1);
        await SetWalModeAsync(built.Path);
        Assert.False(File.Exists(built.Path + "-wal"));
        Assert.False(File.Exists(built.Path + "-shm"));
        var bytesBefore = await File.ReadAllBytesAsync(built.Path);
        var entriesBefore = Directory.EnumerateFileSystemEntries(temp.Path).Order(StringComparer.Ordinal).ToArray();

        var exception = await Assert.ThrowsAsync<ResultsException>(() => ResultPackage.OpenAsync(built.Path));
        Assert.Equal("PKG008", exception.Code);
        Assert.Equal(bytesBefore, await File.ReadAllBytesAsync(built.Path));
        Assert.False(File.Exists(built.Path + "-wal"));
        Assert.False(File.Exists(built.Path + "-shm"));
        Assert.Equal(
            entriesBefore,
            Directory.EnumerateFileSystemEntries(temp.Path).Order(StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public async Task WalModeResultsStoreWithoutSidecarsIsRejectedWithoutCreatingSidecars()
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path, jobCount: 1);
        var resultsPath = Path.ChangeExtension(built.Path, ".msr");
        await ResultsTestSupport.CreateStoreAsync(
            resultsPath,
            ResultsTestSupport.HexSha256(await File.ReadAllBytesAsync(built.Path)),
            rows: [StoreRow.Completed(1)]);
        await SetWalModeAsync(resultsPath);
        Assert.False(File.Exists(resultsPath + "-wal"));
        Assert.False(File.Exists(resultsPath + "-shm"));
        var bytesBefore = await File.ReadAllBytesAsync(resultsPath);
        var entriesBefore = Directory.EnumerateFileSystemEntries(temp.Path).Order(StringComparer.Ordinal).ToArray();

        var exception = await Assert.ThrowsAsync<ResultsException>(() => ResultPackage.OpenAsync(built.Path, resultsPath));
        Assert.Equal("RES005", exception.Code);
        Assert.Equal(bytesBefore, await File.ReadAllBytesAsync(resultsPath));
        Assert.False(File.Exists(resultsPath + "-wal"));
        Assert.False(File.Exists(resultsPath + "-shm"));
        Assert.Equal(
            entriesBefore,
            Directory.EnumerateFileSystemEntries(temp.Path).Order(StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public async Task RejectsOperationsAfterDispose()
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path, jobCount: 1);
        var resultsPath = Path.ChangeExtension(built.Path, ".msr");
        await ResultsTestSupport.CreateStoreAsync(
            resultsPath,
            ResultsTestSupport.HexSha256(await File.ReadAllBytesAsync(built.Path)),
            rows: [StoreRow.Completed(1)]);
        var package = await ResultPackage.OpenAsync(built.Path);
        await package.DisposeAsync();
        await package.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() =>
            package.LoadJobAsync(1));
        await Assert.ThrowsAsync<ObjectDisposedException>(() =>
            package.LoadModelAsync("signature"));
        await Assert.ThrowsAsync<ObjectDisposedException>(async () =>
        {
            await foreach (var _ in package.QueryJobsAsync(JobQuery.All))
            {
            }
        });
    }

    [Fact]
    public async Task OptionsOverloadUsesPackageRootJobsAndStateOptions()
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path, jobCount: 1);
        var resultsPath = Path.Combine(temp.Path, "custom.msr");
        await ResultsTestSupport.CreateStoreAsync(
            resultsPath,
            ResultsTestSupport.HexSha256(await File.ReadAllBytesAsync(built.Path)),
            rows: [StoreRow.Completed(1)]);
        await using var package = await ResultPackage.OpenAsync(new ResultPackageOptions
        {
            PackagePath = built.Path,
            ResultsPath = resultsPath,
            JobsRoot = temp.Path,
        }, CancellationToken.None);
        Assert.Equal(Path.GetFullPath(resultsPath), package.ResultsPath);
        Assert.Equal(Path.GetFullPath(temp.Path), package.JobsRoot);
    }
    private static async Task SetWalModeAsync(string path)
    {
        await using var connection = await PackageTestSupport.OpenReadWriteAsync(path);
        await using (var pragma = connection.CreateCommand())
        {
            pragma.CommandText = "PRAGMA journal_mode = WAL;";
            _ = await pragma.ExecuteScalarAsync();
        }

        await using (var checkpoint = connection.CreateCommand())
        {
            checkpoint.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
            await checkpoint.ExecuteNonQueryAsync();
        }
    }

}
