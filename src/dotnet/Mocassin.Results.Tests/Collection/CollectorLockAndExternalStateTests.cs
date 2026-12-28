// SPDX-License-Identifier: MIT

using Mocassin.Results.Collection;
using Mocassin.Results.Diagnostics;
using Mocassin.Results.Packages;
using Mocassin.Results.Store.Internal;
using Mocassin.Results.Tests.Packages.TestSupport;

namespace Mocassin.Results.Tests.Collection;

/// <summary>
/// Verifies exclusive lock lifetime, fsync ordering, and external-state failure semantics.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class CollectorLockAndExternalStateTests
{
    [Fact]
    public async Task LockIsExclusiveReleasedOnSuccessAndNeverDeleted()
    {
        using var temp = new TemporaryDirectory();
        var (built, model, jobs) = await SetupAsync(temp.Path);
        var root = Path.Combine(temp.Path, "jobs");
        Directory.CreateDirectory(root);
        await WriteJobAsync(root, jobs[0], model, jobs.Max(static job => job.JobId), runState: true);
        var resultsPath = Path.Combine(temp.Path, "locked.msr");
        var lockPath = resultsPath + ".lock";
        using (var held = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            var exception = await Assert.ThrowsAsync<ResultsException>(() => new ResultCollector().CollectAsync(
                new CollectRequest { PackagePath = built.Path, Directory = root, ResultsPath = resultsPath }));
            Assert.Equal("RES007", exception.Code);
            Assert.True(File.Exists(lockPath));
            Assert.False(File.Exists(resultsPath));
        }

        var summary = await new ResultCollector().CollectAsync(new CollectRequest
        {
            PackagePath = built.Path,
            Directory = root,
            ResultsPath = resultsPath,
        });
        Assert.Equal(1, summary.Collected);
        Assert.True(File.Exists(lockPath));
        using var reacquired = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    [Fact]
    public async Task FsyncAndLockOrderAreEnforcedOnNewAndExistingStores()
    {
        using var temp = new TemporaryDirectory();
        var (built, model, jobs) = await SetupAsync(temp.Path);
        var root = Path.Combine(temp.Path, "jobs");
        Directory.CreateDirectory(root);
        await WriteJobAsync(root, jobs[0], model, jobs.Max(static job => job.JobId), runState: true);
        var resultsPath = Path.Combine(temp.Path, "fsync.msr");
        var lockPath = resultsPath + ".lock";
        var fs = new WrappedFileSystem();
        fs.OnFlushFile = path =>
        {
            try
            {
                using var probe = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                fs.Calls.Add("lock-not-held:" + path);
            }
            catch (IOException)
            {
                fs.Calls.Add("lock-held:" + path);
            }
        };
        var collector = new ResultCollector(fs, TimeProvider.System);
        var first = await collector.CollectAsync(new CollectRequest
        {
            PackagePath = built.Path,
            Directory = root,
            ResultsPath = resultsPath,
        });
        Assert.Equal(1, first.Collected);
        Assert.Contains(fs.Calls, call => call.StartsWith("move:", StringComparison.Ordinal));
        Assert.Contains(fs.Calls, call => call.StartsWith("flush-file:", StringComparison.Ordinal));
        Assert.Contains(fs.Calls, call => call.StartsWith("lock-held:", StringComparison.Ordinal));
        Assert.DoesNotContain(fs.Calls, call => call.StartsWith("lock-not-held:", StringComparison.Ordinal));
        Assert.Contains(fs.Calls, call => call.StartsWith("flush-dir:", StringComparison.Ordinal));

        fs.Calls.Clear();
        await WriteJobAsync(root, jobs[0], model, jobs.Max(static job => job.JobId), runState: true, wallTimeS: 3.5);
        var second = await collector.CollectAsync(new CollectRequest
        {
            PackagePath = built.Path,
            Directory = root,
            ResultsPath = resultsPath,
            Force = true,
        });
        Assert.Equal(1, second.Collected);
        Assert.Contains(fs.Calls, call => call == "flush-file:" + resultsPath);
        Assert.Contains(fs.Calls, call => call.StartsWith("flush-dir:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task NewStoreWriteFailureLeavesNoTargetOrTemporaryFileAndReleasesLock()
    {
        using var temp = new TemporaryDirectory();
        var (built, model, jobs) = await SetupAsync(temp.Path);
        var root = Path.Combine(temp.Path, "jobs");
        Directory.CreateDirectory(root);
        await WriteJobAsync(root, jobs[0], model, jobs.Max(static job => job.JobId), runState: true);
        var resultsPath = Path.Combine(temp.Path, "failed.msr");
        var fs = new WrappedFileSystem { FailMove = true };
        var exception = await Assert.ThrowsAsync<ResultsException>(() => new ResultCollector(fs, TimeProvider.System).CollectAsync(
            new CollectRequest { PackagePath = built.Path, Directory = root, ResultsPath = resultsPath }));
        Assert.Equal("RES005", exception.Code);
        Assert.False(File.Exists(resultsPath));
        Assert.Empty(Directory.EnumerateFiles(temp.Path, "failed.msr.tmp-*"));
        using var reacquired = new FileStream(resultsPath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    [Fact]
    public async Task ExternalStateCollisionFailsAndOrphanedFilesAreLeftUntouched()
    {
        using var temp = new TemporaryDirectory();
        var (built, model, jobs) = await SetupAsync(temp.Path);
        var root = Path.Combine(temp.Path, "jobs");
        Directory.CreateDirectory(root);
        var maxId = jobs.Max(static job => job.JobId);
        await WriteJobAsync(root, jobs[0], model, maxId, runState: true);
        var resultsPath = Path.Combine(temp.Path, "external-fail.msr");
        var collector = new ResultCollector();
        var summary = await collector.CollectAsync(new CollectRequest
        {
            PackagePath = built.Path,
            Directory = root,
            ResultsPath = resultsPath,
            ExternalStates = true,
        });
        Assert.Equal(1, summary.Collected);
        await using var package = await ResultPackage.OpenAsync(built.Path, resultsPath);
        var info = (await CollectJobs(package)).Single().Result!;
        var externalPath = Path.Combine(temp.Path, info.RunStatePath!);
        var original = await File.ReadAllBytesAsync(externalPath);
        await File.WriteAllBytesAsync(externalPath, [1, 2, 3]);
        var collision = await Assert.ThrowsAsync<ResultsException>(() => collector.CollectAsync(
            new CollectRequest
            {
                PackagePath = built.Path,
                Directory = root,
                ResultsPath = resultsPath,
                ExternalStates = true,
                Force = true,
            }));
        Assert.Equal("RES009", collision.Code);
        Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(externalPath));
        await File.WriteAllBytesAsync(externalPath, original);

        await WriteJobAsync(root, jobs[0], model, maxId, runState: true, seedHash: new string('b', 64));
        var changed = await collector.CollectAsync(new CollectRequest
        {
            PackagePath = built.Path,
            Directory = root,
            ResultsPath = resultsPath,
            ExternalStates = true,
            Force = true,
        });
        Assert.Equal(1, changed.Collected);
        await using var reopened = await ResultPackage.OpenAsync(built.Path, resultsPath);
        var changedInfo = (await CollectJobs(reopened)).Single().Result!;
        Assert.NotEqual(info.RunStatePath, changedInfo.RunStatePath);
        Assert.True(File.Exists(externalPath));
        Assert.True(File.Exists(Path.Combine(temp.Path, changedInfo.RunStatePath!)));
    }

    [Fact]
    public async Task CancellationReleasesLockAndLeavesNoPartialStore()
    {
        using var temp = new TemporaryDirectory();
        var (built, model, jobs) = await SetupAsync(temp.Path);
        var root = Path.Combine(temp.Path, "jobs");
        Directory.CreateDirectory(root);
        await WriteJobAsync(root, jobs[0], model, jobs.Max(static job => job.JobId), runState: true);
        var resultsPath = Path.Combine(temp.Path, "cancelled.msr");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ResultCollector().CollectAsync(
            new CollectRequest { PackagePath = built.Path, Directory = root, ResultsPath = resultsPath },
            cts.Token));
        Assert.False(File.Exists(resultsPath));
        using var reacquired = new FileStream(resultsPath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    [Fact]
    public async Task ExternalStateFsyncFailureLeavesNoTargetAndNoExternalFile()
    {
        using var temp = new TemporaryDirectory();
        var (built, model, jobs) = await SetupAsync(temp.Path);
        var root = Path.Combine(temp.Path, "jobs");
        Directory.CreateDirectory(root);
        await WriteJobAsync(root, jobs[0], model, jobs.Max(static job => job.JobId), runState: true);
        var resultsPath = Path.Combine(temp.Path, "external-failure.msr");
        var fs = new WrappedFileSystem { FailFlushFile = true };
        var exception = await Assert.ThrowsAsync<ResultsException>(() => new ResultCollector(fs, TimeProvider.System).CollectAsync(
            new CollectRequest
            {
                PackagePath = built.Path,
                Directory = root,
                ResultsPath = resultsPath,
                ExternalStates = true,
            }));
        Assert.Equal("RES005", exception.Code);
        Assert.False(File.Exists(resultsPath));
        var statesDirectory = Path.Combine(temp.Path, "external-failure.states");
        if (Directory.Exists(statesDirectory))
        {
            Assert.Empty(Directory.EnumerateFiles(statesDirectory));
        }
    }

    private static async Task<(BuiltPackage Built, Mocassin.Results.Context.ParameterizedModel Model, List<JobInfo> Jobs)> SetupAsync(
        string directory)
    {
        var built = await PackageTestSupport.BuildAsync(directory, 1);
        var contextPath = Path.Combine(directory, "context.msr");
        var (model, jobs) = await ResultsTestSupport.ReadPackageContextAsync(built.Path, contextPath);
        return (built, model, jobs);
    }

    private static async Task WriteJobAsync(
        string root,
        JobInfo job,
        Mocassin.Results.Context.ParameterizedModel model,
        int maxJobId,
        bool runState,
        double wallTimeS = 1.25,
        string? seedHash = null)
    {
        var prefix = ResultsTestSupport.Prefix(job.JobId, maxJobId);
        var directory = ResultsTestSupport.CreateJobFolder(root, job.JobId, maxJobId);
        var seed = seedHash ?? new string('a', 64);
        if (runState)
        {
            var state = ResultsTestSupport.SerializeDocument(
                ResultsTestSupport.MakeKmcState(job, model, seedHash: seed));
            await File.WriteAllBytesAsync(Path.Combine(directory, prefix + "-run.mcs"), state);
        }

        await ResultsTestSupport.WriteSolverJsonAsync(
            directory,
            prefix,
            job.JobId,
            0,
            "completed",
            runState ? prefix + "-run.mcs" : null,
            null,
            seed,
            wallTimeS: wallTimeS);
    }

    private static async Task<List<JobInfo>> CollectJobs(ResultPackage package)
    {
        var jobs = new List<JobInfo>();
        await foreach (var job in package.QueryJobsAsync(JobQuery.All))
        {
            jobs.Add(job);
        }

        return jobs;
    }

    private sealed class WrappedFileSystem : IResultsFileSystem
    {
        private readonly ResultsFileSystem inner = ResultsFileSystem.Default;

        public List<string> Calls { get; } = [];

        public bool FailMove { get; init; }

        public bool FailFlushFile { get; init; }

        public Action<string>? OnFlushFile { get; set; }

        public bool FileExists(string path) => inner.FileExists(path);

        public void EnsureDirectory(string directory) => inner.EnsureDirectory(directory);

        public void WriteAllBytes(string path, byte[] bytes)
        {
            Calls.Add("write:" + path);
            inner.WriteAllBytes(path, bytes);
        }

        public void Delete(string path)
        {
            Calls.Add("delete:" + path);
            inner.Delete(path);
        }

        public void Move(string source, string destination, bool overwrite)
        {
            Calls.Add("move:" + source + "->" + destination);
            if (FailMove)
            {
                throw new IOException("injected move failure");
            }

            inner.Move(source, destination, overwrite);
        }

        public void FlushFile(string path)
        {
            Calls.Add("flush-file:" + path);
            OnFlushFile?.Invoke(path);
            if (FailFlushFile)
            {
                throw new IOException("injected flush failure");
            }

            inner.FlushFile(path);
        }

        public void FlushDirectory(string directory)
        {
            Calls.Add("flush-dir:" + directory);
            inner.FlushDirectory(directory);
        }
    }
}
