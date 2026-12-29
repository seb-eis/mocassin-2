// SPDX-License-Identifier: MIT

using Mocassin.Contracts.State;
using Mocassin.Results.Collection;
using Mocassin.Results.Diagnostics;
using Mocassin.Results.Packages;
using Mocassin.Results.Store;
using Mocassin.Results.Tests.Packages.TestSupport;

namespace Mocassin.Results.Tests.Collection;

/// <summary>
/// Verifies collection layout integration, outcome taxonomy, state rules, idempotency, and external states.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class CollectorTests
{
    [Fact]
    public async Task StatusMappingAndMutuallyExclusiveOutcomesAreRecorded()
    {
        using var temp = new TemporaryDirectory();
        var (built, model, jobs) = await SetupAsync(temp.Path, 6);
        var root = Path.Combine(temp.Path, "jobs");
        Directory.CreateDirectory(root);
        var maxId = jobs.Max(static job => job.JobId);
        await WriteJobAsync(root, jobs[0], model, maxId, 0, "completed", runState: true, stdout: "boot\nFinal => Summary : ERR_CODE=0 ABORT_REASON=completed\n");
        await WriteJobAsync(root, jobs[1], model, maxId, 18, "equilibrium", runState: true);
        await WriteJobAsync(root, jobs[2], model, maxId, 15, "cancelled", runState: true);
        await WriteJobAsync(root, jobs[3], model, maxId, 14, "timeLimit", runState: true);
        await WriteJobAsync(root, jobs[4], model, maxId, 17, "error", runState: false, error: "solver error");
        await WriteJobAsync(root, jobs[5], model, maxId, 0, "running", runState: false, declaredRunFile: null);

        var resultsPath = Path.Combine(temp.Path, "collected.msr");
        var summary = await new ResultCollector().CollectAsync(new CollectRequest
        {
            PackagePath = built.Path,
            Directory = root,
            ResultsPath = resultsPath,
        });

        Assert.Equal(4, summary.Collected);
        Assert.Equal(1, summary.Failed);
        Assert.Equal(1, summary.Skipped);
        Assert.Equal(0, summary.Missing);
        Assert.Equal(0, summary.Invalid);
        Assert.Equal(0, summary.ExitCode);
        Assert.Equal(
            [CollectOutcome.Collected, CollectOutcome.Collected, CollectOutcome.Collected, CollectOutcome.Collected, CollectOutcome.Failed, CollectOutcome.Skipped],
            summary.Jobs.Select(static job => job.Outcome));
        Assert.Equal(ResultStatus.Completed, summary.Jobs[0].Status);
        Assert.Equal(ResultStatus.Completed, summary.Jobs[1].Status);
        Assert.Equal(ResultStatus.Cancelled, summary.Jobs[2].Status);
        Assert.Equal(ResultStatus.Aborted, summary.Jobs[3].Status);
        Assert.Equal(ResultStatus.Failed, summary.Jobs[4].Status);
        Assert.Null(summary.Jobs[5].Status);
        Assert.Contains(summary.Diagnostics, diagnostic => diagnostic.Severity == Mocassin.Core.Diagnostics.DiagnosticSeverity.Info && diagnostic.Message.Contains("non-terminal", StringComparison.Ordinal));

        await using var package = await ResultPackage.OpenAsync(built.Path, resultsPath);
        var infos = new List<JobInfo>();
        await foreach (var job in package.QueryJobsAsync(JobQuery.All))
        {
            infos.Add(job);
        }

        Assert.Equal([1, 2, 3, 4, 5], infos.Where(static job => job.Result is not null).Select(static job => job.JobId));
        Assert.Null(infos.Single(static job => job.JobId == 6).Result);
        var first = infos.Single(static job => job.JobId == 1).Result!;
        Assert.Equal(ResultStatus.Completed, first.Status);
        Assert.Equal(0, first.ExitCode);
        Assert.Equal(
            DateTimeOffset.Parse("2026-11-15T12:00:00Z", System.Globalization.CultureInfo.InvariantCulture),
            first.CompletedUtc);
        Assert.Equal(1.25, first.WallTimeS);
        Assert.Null(first.StartedUtc);
        Assert.Equal("embedded", first.RunStateStorage);
        Assert.NotNull(first.RunStateSha256);
        Assert.NotNull(first.RunStateLength);
        Assert.Contains("Final => Summary", await ReadStdoutAsync(resultsPath, 1), StringComparison.Ordinal);

        Assert.Equal(18, infos.Single(static job => job.JobId == 2).Result!.ExitCode);
        Assert.Equal(ResultStatus.Cancelled, infos.Single(static job => job.JobId == 3).Result!.Status);
        Assert.Equal(ResultStatus.Aborted, infos.Single(static job => job.JobId == 4).Result!.Status);
        var failed = infos.Single(static job => job.JobId == 5).Result!;
        Assert.Equal(ResultStatus.Failed, failed.Status);
        Assert.Equal(17, failed.ExitCode);
        Assert.Equal("solver error", failed.ErrorMessage);
        Assert.Null(failed.RunStateSha256);

        await using var loaded = await package.LoadJobAsync(1);
        Assert.NotNull(loaded.PrimaryState);
    }

    [Fact]
    public async Task InconsistentStatusesAreInvalidAndAllInvalidExitsOne()
    {
        using var temp = new TemporaryDirectory();
        var (built, model, jobs) = await SetupAsync(temp.Path, 5);
        var root = Path.Combine(temp.Path, "jobs");
        Directory.CreateDirectory(root);
        var maxId = jobs.Max(static job => job.JobId);
        await WriteJobAsync(root, jobs[0], model, maxId, 0, "error", runState: false, declaredRunFile: null);
        await WriteJobAsync(root, jobs[1], model, maxId, 18, "cancelled", runState: false, declaredRunFile: null);
        await WriteJobAsync(root, jobs[2], model, maxId, 14, "completed", runState: false, declaredRunFile: null);
        await WriteJobAsync(root, jobs[3], model, maxId, 15, "error", runState: false, declaredRunFile: null);
        await WriteJobAsync(root, jobs[4], model, maxId, 1, "running", runState: false, declaredRunFile: null);
        var resultsPath = Path.Combine(temp.Path, "invalid.msr");
        var summary = await new ResultCollector().CollectAsync(new CollectRequest
        {
            PackagePath = built.Path,
            Directory = root,
            ResultsPath = resultsPath,
        });
        Assert.Equal(0, summary.Collected);
        Assert.Equal(0, summary.Failed);
        Assert.Equal(0, summary.Skipped);
        Assert.Equal(0, summary.Missing);
        Assert.Equal(5, summary.Invalid);
        Assert.Equal(1, summary.ExitCode);
        Assert.Equal(5, summary.Diagnostics.Count(static diagnostic => diagnostic.Code == "RES008"));
        Assert.False(File.Exists(resultsPath));
    }

    [Fact]
    public async Task MissingLegacyHintAndHardCrashSynthesisUseLastSummaryAndBoundedStderr()
    {
        using var temp = new TemporaryDirectory();
        var (built, model, jobs) = await SetupAsync(temp.Path, 3);
        var root = Path.Combine(temp.Path, "jobs");
        Directory.CreateDirectory(root);
        var maxId = jobs.Max(static job => job.JobId);
        Directory.CreateDirectory(Path.Combine(root, "Job00001"));
        var folder2 = ResultsTestSupport.CreateJobFolder(root, 2, maxId);
        var prefix2 = ResultsTestSupport.Prefix(2, maxId);
        var state2 = ResultsTestSupport.SerializeDocument(ResultsTestSupport.MakeKmcState(jobs[1], model));
        await File.WriteAllBytesAsync(Path.Combine(folder2, prefix2 + "-run.mcs"), state2);
        await File.WriteAllTextAsync(
            Path.Combine(folder2, prefix2 + "-stdout.log"),
            "start\nFinal => Summary : ERR_CODE=7 ABORT_REASON=error\nmore\nFinal => Summary : ERR_CODE=10 ABORT_REASON=error\n");
        await File.WriteAllTextAsync(Path.Combine(folder2, prefix2 + "-stderr.log"), "stderr detail\n");
        await WriteJobAsync(root, jobs[2], model, maxId, 0, "completed", runState: false, declaredRunFile: null);

        var resultsPath = Path.Combine(temp.Path, "mixed.msr");
        var summary = await new ResultCollector().CollectAsync(new CollectRequest
        {
            PackagePath = built.Path,
            Directory = root,
            ResultsPath = resultsPath,
        });
        Assert.Equal(1, summary.Missing);
        Assert.Equal(1, summary.Failed);
        Assert.Equal(1, summary.Collected);
        Assert.Equal(5, summary.ExitCode);
        var missing = summary.Jobs.Single(static job => job.JobId == 1);
        Assert.Equal(CollectOutcome.Missing, missing.Outcome);
        Assert.Contains("Legacy Job%05d", missing.Message, StringComparison.Ordinal);
        Assert.Contains(summary.Diagnostics, diagnostic => diagnostic.Code == "RES008" && diagnostic.Message.Contains("Job 1", StringComparison.Ordinal));

        await using var package = await ResultPackage.OpenAsync(built.Path, resultsPath);
        var job2 = await package.LoadJobAsync(2);
        Assert.Equal(ResultStatus.Failed, job2.Info.Result!.Status);
        Assert.Equal(10, job2.Info.Result!.ExitCode);
        Assert.Null(job2.Info.Result!.CompletedUtc);
        Assert.Null(job2.Info.Result!.WallTimeS);
        Assert.Contains("solver.json is missing", job2.Info.Result!.ErrorMessage!, StringComparison.Ordinal);
        Assert.Contains("ABORT_REASON=error", job2.Info.Result!.ErrorMessage!, StringComparison.Ordinal);
        Assert.Contains("stderr detail", job2.Info.Result!.ErrorMessage!, StringComparison.Ordinal);
        await job2.DisposeAsync();
        Assert.Contains("Final => Summary : ERR_CODE=10", await ReadStdoutAsync(resultsPath, 2), StringComparison.Ordinal);
    }

    [Fact]
    public async Task MissingStateIsAcceptedOnlyWithDeclaredNullOrNoSavingFlag()
    {
        using var temp = new TemporaryDirectory();
        var (built, model, jobs) = await SetupAsync(temp.Path, 3);
        var root = Path.Combine(temp.Path, "jobs");
        Directory.CreateDirectory(root);
        var maxId = jobs.Max(static job => job.JobId);
        await WriteJobAsync(root, jobs[0], model, maxId, 0, "completed", runState: false, declaredRunFile: null);
        await WriteJobAsync(root, jobs[1], model, maxId, 0, "completed", runState: false, declaredRunFile: ResultsTestSupport.Prefix(2, maxId) + "-run.mcs");
        await WriteJobAsync(root, jobs[2], model, maxId, 0, "completed", runState: false, declaredRunFile: null);
        var resultsPath = Path.Combine(temp.Path, "state-rules.msr");
        var summary = await new ResultCollector().CollectAsync(new CollectRequest
        {
            PackagePath = built.Path,
            Directory = root,
            ResultsPath = resultsPath,
        });
        Assert.Equal(CollectOutcome.Collected, summary.Jobs.Single(static job => job.JobId == 1).Outcome);
        Assert.Equal(CollectOutcome.Invalid, summary.Jobs.Single(static job => job.JobId == 2).Outcome);
        Assert.Equal(CollectOutcome.Collected, summary.Jobs.Single(static job => job.JobId == 3).Outcome);
        Assert.Equal(5, summary.ExitCode);

        var packageCopy = Path.Combine(temp.Path, "nosaving.msl");
        File.Copy(built.Path, packageCopy);
        await using (var connection = await PackageTestSupport.OpenReadWriteAsync(packageCopy))
        {
            await PackageTestSupport.ExecuteAsync(connection, "UPDATE jobs SET flags = flags | 1 WHERE job_id = 2;");
        }

        // Rebind the package copy's jobs-model signature is unchanged; collection hashes its exact bytes.
        var resultsCopy = Path.Combine(temp.Path, "nosaving.msr");
        var summaryNoSaving = await new ResultCollector().CollectAsync(new CollectRequest
        {
            PackagePath = packageCopy,
            Directory = root,
            ResultsPath = resultsCopy,
        });
        Assert.Equal(CollectOutcome.Collected, summaryNoSaving.Jobs.Single(static job => job.JobId == 2).Outcome);
        await using var package = await ResultPackage.OpenAsync(packageCopy, resultsCopy);
        var info = (await CollectJobs(package)).Single(static job => job.JobId == 2).Result!;
        Assert.Equal(ResultStatus.Completed, info.Status);
        Assert.Null(info.RunStateSha256);
        Assert.Null(info.RunStateLength);
    }

    [Fact]
    public async Task HostileStatesBecomePerJobInvalidWithRes002InsteadOfAbortingCollection()
    {
        using var temp = new TemporaryDirectory();
        var (built, model, jobs) = await SetupAsync(temp.Path, 3);
        var root = Path.Combine(temp.Path, "jobs");
        Directory.CreateDirectory(root);
        var maxId = jobs.Max(static job => job.JobId);
        await WriteJobAsync(root, jobs[0], model, maxId, 0, "completed", runState: true, stdout: "ok\n");

        var hostile = new (JobInfo Job, Action<McsDocument> Configure)[]
        {
            (jobs[1], doc => doc.Metadata.LatticeSize = [uint.MaxValue, uint.MaxValue, uint.MaxValue]),
            (jobs[2], doc => doc.Counters[0] = null!),
        };
        foreach (var (job, configure) in hostile)
        {
            var prefix = ResultsTestSupport.Prefix(job.JobId, maxId);
            var directory = ResultsTestSupport.CreateJobFolder(root, job.JobId, maxId);
            var state = ResultsTestSupport.SerializeDocument(
                ResultsTestSupport.MakeKmcState(job, model, configure: configure));
            await File.WriteAllBytesAsync(Path.Combine(directory, prefix + "-run.mcs"), state);
            await ResultsTestSupport.WriteSolverJsonAsync(
                directory,
                prefix,
                job.JobId,
                0,
                "completed",
                prefix + "-run.mcs",
                null,
                new string('a', 64));
        }

        var resultsPath = Path.Combine(temp.Path, "hostile.msr");
        var summary = await new ResultCollector().CollectAsync(new CollectRequest
        {
            PackagePath = built.Path,
            Directory = root,
            ResultsPath = resultsPath,
        });

        Assert.Equal(1, summary.Collected);
        Assert.Equal(2, summary.Invalid);
        Assert.Equal(5, summary.ExitCode);
        Assert.Equal(CollectOutcome.Collected, summary.Jobs.Single(job => job.JobId == jobs[0].JobId).Outcome);
        foreach (var (job, _) in hostile)
        {
            var outcome = summary.Jobs.Single(item => item.JobId == job.JobId);
            Assert.Equal(CollectOutcome.Invalid, outcome.Outcome);
            Assert.Contains($"Job {job.JobId}", outcome.Message, StringComparison.Ordinal);
        }

        Assert.Equal(2, summary.Diagnostics.Count(diagnostic => diagnostic.Code == "RES002"));
    }

    [Fact]
    public async Task MalformedPreScanStateIsInvalidRes001InsteadOfAbortingCollection()
    {
        using var temp = new TemporaryDirectory();
        var (built, model, jobs) = await SetupAsync(temp.Path, 2);
        var root = Path.Combine(temp.Path, "jobs");
        Directory.CreateDirectory(root);
        var maxId = jobs.Max(static job => job.JobId);
        await WriteJobAsync(root, jobs[0], model, maxId, 0, "completed", runState: true, stdout: "ok\n");
        var malformed = new byte[] { 0x82, 0xA1, (byte)'a', 0xA1, (byte)'b' };
        var prefix = ResultsTestSupport.Prefix(jobs[1].JobId, maxId);
        var directory = ResultsTestSupport.CreateJobFolder(root, jobs[1].JobId, maxId);
        await File.WriteAllBytesAsync(Path.Combine(directory, prefix + "-run.mcs"), malformed);
        await ResultsTestSupport.WriteSolverJsonAsync(
            directory,
            prefix,
            jobs[1].JobId,
            0,
            "completed",
            prefix + "-run.mcs",
            null,
            new string('a', 64));

        var resultsPath = Path.Combine(temp.Path, "malformed.msr");
        var summary = await new ResultCollector().CollectAsync(new CollectRequest
        {
            PackagePath = built.Path,
            Directory = root,
            ResultsPath = resultsPath,
        });

        Assert.Equal(1, summary.Collected);
        Assert.Equal(1, summary.Invalid);
        Assert.Equal(5, summary.ExitCode);
        Assert.Equal(CollectOutcome.Collected, summary.Jobs.Single(job => job.JobId == jobs[0].JobId).Outcome);
        var invalid = summary.Jobs.Single(job => job.JobId == jobs[1].JobId);
        Assert.Equal(CollectOutcome.Invalid, invalid.Outcome);
        Assert.Contains($"Job {jobs[1].JobId}", invalid.Message, StringComparison.Ordinal);
        Assert.Equal(1, summary.Diagnostics.Count(diagnostic => diagnostic.Code == "RES001"));
    }

    [Fact]
    public async Task IdempotencyForceDryRunJobsAndNeverMutatesInputs()
    {
        using var temp = new TemporaryDirectory();
        var (built, model, jobs) = await SetupAsync(temp.Path, 2);
        var root = Path.Combine(temp.Path, "jobs");
        Directory.CreateDirectory(root);
        var maxId = jobs.Max(static job => job.JobId);
        await WriteJobAsync(root, jobs[0], model, maxId, 0, "completed", runState: true);
        await WriteJobAsync(root, jobs[1], model, maxId, 0, "completed", runState: true);
        var beforePackage = await File.ReadAllBytesAsync(built.Path);
        var beforeFolder = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal).ToArray();
        var resultsPath = Path.Combine(temp.Path, "idempotent.msr");
        var collector = new ResultCollector();
        var first = await collector.CollectAsync(new CollectRequest
        {
            PackagePath = built.Path,
            Directory = root,
            ResultsPath = resultsPath,
        });
        Assert.Equal(2, first.Collected);
        await using var firstPackage = await ResultPackage.OpenAsync(built.Path, resultsPath);
        var firstJobs = (await CollectJobs(firstPackage)).ToArray();
        var second = await collector.CollectAsync(new CollectRequest
        {
            PackagePath = built.Path,
            Directory = root,
            ResultsPath = resultsPath,
        });
        Assert.Equal(2, second.Skipped);

        var folder1 = ResultsTestSupport.CreateJobFolder(root, 1, maxId);
        await ResultsTestSupport.WriteSolverJsonAsync(
            folder1,
            ResultsTestSupport.Prefix(1, maxId),
            1,
            0,
            "completed",
            ResultsTestSupport.Prefix(1, maxId) + "-run.mcs",
            null,
            new string('a', 64),
            wallTimeS: 4.5);
        var changed = await collector.CollectAsync(new CollectRequest
        {
            PackagePath = built.Path,
            Directory = root,
            ResultsPath = resultsPath,
        });
        Assert.Equal(CollectOutcome.Collected, changed.Jobs.Single(static job => job.JobId == 1).Outcome);
        Assert.Equal(CollectOutcome.Skipped, changed.Jobs.Single(static job => job.JobId == 2).Outcome);

        var forced = await collector.CollectAsync(new CollectRequest
        {
            PackagePath = built.Path,
            Directory = root,
            ResultsPath = resultsPath,
            Force = true,
        });
        Assert.Equal(2, forced.Collected);

        var dryPath = Path.Combine(temp.Path, "dry.msr");
        var dry = await collector.CollectAsync(new CollectRequest
        {
            PackagePath = built.Path,
            Directory = root,
            ResultsPath = dryPath,
            DryRun = true,
            ExternalStates = true,
        });
        Assert.Equal(2, dry.Collected);
        Assert.True(dry.DryRun);
        Assert.False(File.Exists(dryPath));
        var subsetPath = Path.Combine(temp.Path, "subset.msr");
        var subset = await collector.CollectAsync(new CollectRequest
        {
            PackagePath = built.Path,
            Directory = root,
            ResultsPath = subsetPath,
            JobIds = [2],
        });
        Assert.Single(subset.Jobs);
        Assert.Equal(2, subset.Jobs[0].JobId);
        Assert.Equal("2", subset.JobSelection);
        var unknown = await Assert.ThrowsAsync<ResultsException>(() => collector.CollectAsync(new CollectRequest
        {
            PackagePath = built.Path,
            Directory = root,
            ResultsPath = subsetPath,
            JobIds = [99],
        }));
        Assert.Equal("RES010", unknown.Code);

        Assert.Equal(beforePackage, await File.ReadAllBytesAsync(built.Path));
        var afterFolder = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(beforeFolder, afterFolder);
        Assert.Equal(2, firstJobs.Length);
    }

    [Fact]
    public async Task ExternalStatesAreContentAddressedAtomicAndForcedByCap()
    {
        using var temp = new TemporaryDirectory();
        var (built, model, jobs) = await SetupAsync(temp.Path, 1);
        var root = Path.Combine(temp.Path, "jobs");
        Directory.CreateDirectory(root);
        var maxId = jobs.Max(static job => job.JobId);
        await WriteJobAsync(root, jobs[0], model, maxId, 0, "completed", runState: true);
        var resultsPath = Path.Combine(temp.Path, "external.msr");
        var collector = new ResultCollector();
        var summary = await collector.CollectAsync(new CollectRequest
        {
            PackagePath = built.Path,
            Directory = root,
            ResultsPath = resultsPath,
            ExternalStates = true,
        });
        Assert.Equal(1, summary.Collected);
        await using (var package = await ResultPackage.OpenAsync(built.Path, resultsPath))
        {
            var result = (await CollectJobs(package)).Single().Result!;
            Assert.Equal("external", result.RunStateStorage);
            Assert.NotNull(result.RunStatePath);
            Assert.StartsWith("external.states/00000001-run-", result.RunStatePath, StringComparison.Ordinal);
            Assert.EndsWith(".mcs", result.RunStatePath, StringComparison.Ordinal);
            Assert.Null(result.RunStateLength);
            Assert.NotNull(result.RunStateSha256);
            var full = Path.Combine(temp.Path, result.RunStatePath!);
            Assert.True(File.Exists(full));
            Assert.Equal(result.RunStateSha256, ResultsTestSupport.HexSha256(await File.ReadAllBytesAsync(full)));
            await using var context = await package.LoadJobAsync(1);
            Assert.NotNull(context.PrimaryState);
        }

        var skipped = await collector.CollectAsync(new CollectRequest
        {
            PackagePath = built.Path,
            Directory = root,
            ResultsPath = resultsPath,
            ExternalStates = true,
        });
        Assert.Equal(1, skipped.Skipped);

        var embedded = await collector.CollectAsync(new CollectRequest
        {
            PackagePath = built.Path,
            Directory = root,
            ResultsPath = resultsPath,
            Force = true,
            ExternalStates = false,
        });
        Assert.Equal(1, embedded.Collected);
        await using (var package = await ResultPackage.OpenAsync(built.Path, resultsPath))
        {
            var result = (await CollectJobs(package)).Single().Result!;
            Assert.Equal("embedded", result.RunStateStorage);
            Assert.Null(result.RunStatePath);
            Assert.NotNull(result.RunStateLength);
        }

        var cappedPath = Path.Combine(temp.Path, "capped.msr");
        var capped = await collector.CollectAsync(new CollectRequest
        {
            PackagePath = built.Path,
            Directory = root,
            ResultsPath = cappedPath,
            Options = new CollectOptions { MaxEmbeddedStateBytes = 4 },
        });
        Assert.Equal(1, capped.Collected);
        await using (var package = await ResultPackage.OpenAsync(built.Path, cappedPath))
        {
            Assert.Equal("external", (await CollectJobs(package)).Single().Result!.RunStateStorage);
        }
    }

    [Fact]
    public async Task LogCapMakesJobInvalidAndInvalidUtf8IsReplaced()
    {
        using var temp = new TemporaryDirectory();
        var (built, model, jobs) = await SetupAsync(temp.Path, 2);
        var root = Path.Combine(temp.Path, "jobs");
        Directory.CreateDirectory(root);
        var maxId = jobs.Max(static job => job.JobId);
        await WriteJobAsync(root, jobs[0], model, maxId, 0, "completed", runState: false, declaredRunFile: null);
        await WriteJobAsync(root, jobs[1], model, maxId, 0, "completed", runState: false, declaredRunFile: null);
        var folder1 = ResultsTestSupport.CreateJobFolder(root, 1, maxId);
        var prefix1 = ResultsTestSupport.Prefix(1, maxId);
        await File.WriteAllBytesAsync(Path.Combine(folder1, prefix1 + "-stdout.log"), [0xFF, (byte)'a']);
        var folder2 = ResultsTestSupport.CreateJobFolder(root, 2, maxId);
        var prefix2 = ResultsTestSupport.Prefix(2, maxId);
        await File.WriteAllBytesAsync(Path.Combine(folder2, prefix2 + "-stdout.log"), new byte[11]);
        var resultsPath = Path.Combine(temp.Path, "logs.msr");
        var summary = await new ResultCollector().CollectAsync(new CollectRequest
        {
            PackagePath = built.Path,
            Directory = root,
            ResultsPath = resultsPath,
            Options = new CollectOptions { MaxLogBytes = 10 },
        });
        Assert.Equal(CollectOutcome.Invalid, summary.Jobs.Single(static job => job.JobId == 2).Outcome);
        Assert.Equal(CollectOutcome.Collected, summary.Jobs.Single(static job => job.JobId == 1).Outcome);
        var stdout = await ReadStdoutAsync(resultsPath, 1);
        Assert.Contains('\uFFFD', stdout);
    }

    [Fact]
    public async Task HardCrashMmcJobWithPreRunStateIsInvalid()
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path, 1);
        await using (var connection = await PackageTestSupport.OpenReadWriteAsync(built.Path))
        {
            await PackageTestSupport.ExecuteAsync(connection, "UPDATE jobs SET kind = 'mmc' WHERE job_id = 1;");
        }

        var contextPath = Path.Combine(temp.Path, "context.msr");
        await ResultsTestSupport.CreateStoreAsync(
            contextPath,
            ResultsTestSupport.HexSha256(await File.ReadAllBytesAsync(built.Path)),
            rows: [StoreRow.Completed(1)]);
        Mocassin.Results.Context.ParameterizedModel model;
        await using (var probe = await ResultPackage.OpenAsync(built.Path, contextPath))
        {
            model = await probe.LoadModelAsync((await CollectJobs(probe)).Single().ModelSignature);
        }

        var root = Path.Combine(temp.Path, "jobs");
        Directory.CreateDirectory(root);
        var folder = ResultsTestSupport.CreateJobFolder(root, 1, 1);
        var prefix = ResultsTestSupport.Prefix(1, 1);
        var jobInfo = new JobInfo(
            1, Mocassin.Core.Model.Simulations.SimulationKind.Mmc, "c", "x", 0, 0, 0,
            1.0, 0.0, 1, 100, 0, null, null, 1, 1, 1, string.Empty, 0,
            model.Signature, string.Empty, null);
        var prerun = ResultsTestSupport.SerializeDocument(
            ResultsTestSupport.MakeKmcState(jobInfo, model, phase: "prerun"));
        await File.WriteAllBytesAsync(Path.Combine(folder, prefix + "-prerun.mcs"), prerun);

        var summary = await new ResultCollector().CollectAsync(new CollectRequest
        {
            PackagePath = built.Path,
            Directory = root,
            ResultsPath = Path.Combine(temp.Path, "hardcrash.msr"),
        });
        var outcome = Assert.Single(summary.Jobs);
        Assert.Equal(CollectOutcome.Invalid, outcome.Outcome);
        Assert.Contains("MMC jobs cannot carry a pre-run state", outcome.Message, StringComparison.Ordinal);
        Assert.Contains(summary.Diagnostics, static diagnostic => diagnostic.Code == "RES003");
    }

    [Fact]
    public async Task ExistingStoreUpdateFailureRollsBackAndLeavesPriorStoreIntact()
    {
        using var temp = new TemporaryDirectory();
        var (built, model, jobs) = await SetupAsync(temp.Path, 2);
        var root = Path.Combine(temp.Path, "jobs");
        Directory.CreateDirectory(root);
        var maxId = jobs.Max(static job => job.JobId);
        await WriteJobAsync(root, jobs[0], model, maxId, 0, "completed", runState: true, stdout: "old-log");
        var resultsPath = Path.Combine(temp.Path, "rollback.msr");
        var collector = new ResultCollector();
        var initial = await collector.CollectAsync(new CollectRequest
        {
            PackagePath = built.Path,
            Directory = root,
            ResultsPath = resultsPath,
            JobIds = [1],
        });
        Assert.Equal(1, initial.Collected);
        DateTimeOffset? lastCollectedBefore;
        await using (var initialPackage = await ResultPackage.OpenAsync(built.Path, resultsPath))
        {
            lastCollectedBefore = initialPackage.Results.LastCollectedUtc;
            var firstInfo = await initialPackage.LoadJobAsync(1);
            Assert.Equal(1.25, firstInfo.Info.Result!.WallTimeS);
            await firstInfo.DisposeAsync();
        }

        await using (var connection = await PackageTestSupport.OpenReadWriteAsync(resultsPath))
        {
            await PackageTestSupport.ExecuteAsync(
                connection,
                """
                CREATE TRIGGER fail_job2 BEFORE INSERT ON results
                WHEN NEW.job_id = 2
                BEGIN
                    SELECT RAISE(ABORT, 'injected mid-update failure');
                END;
                """);
        }

        await WriteJobAsync(root, jobs[0], model, maxId, 0, "completed", runState: true, stdout: "new-log", wallTimeS: 9.5);
        await WriteJobAsync(root, jobs[1], model, maxId, 0, "completed", runState: true, stdout: "job2-log");
        var failure = await Assert.ThrowsAsync<ResultsException>(() => collector.CollectAsync(new CollectRequest
        {
            PackagePath = built.Path,
            Directory = root,
            ResultsPath = resultsPath,
            Force = true,
        }));
        Assert.Equal("RES005", failure.Code);

        await using var reopened = await ResultPackage.OpenAsync(built.Path, resultsPath);
        Assert.Equal(lastCollectedBefore, reopened.Results.LastCollectedUtc);
        await using var job1 = await reopened.LoadJobAsync(1);
        Assert.Equal(1.25, job1.Info.Result!.WallTimeS);
        Assert.Equal("old-log", await ReadStdoutAsync(resultsPath, 1));
        await Assert.ThrowsAsync<ResultsException>(() => reopened.LoadJobAsync(2));
    }

    [Fact]
    public async Task ManyJobCollectionBoundsBufferedRowsBytesAndExternalStates()
    {
        using var temp = new TemporaryDirectory();
        const int jobCount = 250;
        var built = await PackageTestSupport.BuildAsync(temp.Path, 1);
        await ResultsTestSupport.DuplicateJobRowsAsync(built.Path, jobCount);
        var contextPath = Path.Combine(temp.Path, "context.msr");
        var (model, jobs) = await ResultsTestSupport.ReadPackageContextAsync(built.Path, contextPath);
        var root = Path.Combine(temp.Path, "jobs");
        Directory.CreateDirectory(root);
        var maxId = jobs.Max(static job => job.JobId);
        var maxStateBytes = 0L;
        var totalStateBytes = 0L;
        const int logLength = 2048;
        const int expectedBatchRows = 100;
        foreach (var job in jobs)
        {
            var folder = ResultsTestSupport.CreateJobFolder(root, job.JobId, maxId);
            var prefix = ResultsTestSupport.Prefix(job.JobId, maxId);
            var state = ResultsTestSupport.SerializeDocument(ResultsTestSupport.MakeKmcState(job, model));
            maxStateBytes = Math.Max(maxStateBytes, state.LongLength);
            totalStateBytes += state.LongLength;
            await File.WriteAllBytesAsync(Path.Combine(folder, prefix + "-run.mcs"), state);
            await ResultsTestSupport.WriteSolverJsonAsync(
                folder,
                prefix,
                job.JobId,
                0,
                "completed",
                prefix + "-run.mcs",
                null,
                new string('a', 64));
            await File.WriteAllTextAsync(Path.Combine(folder, prefix + "-stdout.log"), new string('l', logLength));
        }

        var embeddedPath = Path.Combine(temp.Path, "batched.msr");
        var embeddedCollector = new ResultCollector();
        var embedded = await embeddedCollector.CollectAsync(new CollectRequest
        {
            PackagePath = built.Path,
            Directory = root,
            ResultsPath = embeddedPath,
        });
        Assert.Equal(jobCount, embedded.Collected);
        Assert.True(embeddedCollector.PeakBufferedRows <= expectedBatchRows);
        Assert.True(embeddedCollector.PeakBufferedRows > 1);
        Assert.True(
            embeddedCollector.PeakBufferedStateBytes <= expectedBatchRows * maxStateBytes,
            $"{embeddedCollector.PeakBufferedStateBytes} > {expectedBatchRows * maxStateBytes}");
        Assert.True(
            embeddedCollector.PeakBufferedStateBytes < totalStateBytes,
            $"{embeddedCollector.PeakBufferedStateBytes} >= {totalStateBytes}");
        Assert.True(
            embeddedCollector.PeakBufferedLogChars <= (long)expectedBatchRows * logLength);

        var externalPath = Path.Combine(temp.Path, "external-batched.msr");
        var externalCollector = new ResultCollector();
        var external = await externalCollector.CollectAsync(new CollectRequest
        {
            PackagePath = built.Path,
            Directory = root,
            ResultsPath = externalPath,
            ExternalStates = true,
        });
        Assert.Equal(jobCount, external.Collected);
        Assert.True(externalCollector.PeakBufferedRows <= expectedBatchRows);
        Assert.Equal(0, externalCollector.PeakBufferedStateBytes);
        Assert.True(externalCollector.PeakBufferedLogChars <= (long)expectedBatchRows * logLength);
        Assert.True(Directory.EnumerateFiles(Path.Combine(temp.Path, "external-batched.states")).Count() == jobCount);
    }

    private static async Task<(BuiltPackage Built, Mocassin.Results.Context.ParameterizedModel Model, List<JobInfo> Jobs)> SetupAsync(
        string directory,
        int jobCount)
    {
        var built = await PackageTestSupport.BuildAsync(directory, jobCount);
        var contextPath = Path.Combine(directory, "context.msr");
        var (model, jobs) = await ResultsTestSupport.ReadPackageContextAsync(built.Path, contextPath);
        return (built, model, jobs);
    }

    private static async Task WriteJobAsync(
        string root,
        JobInfo job,
        Mocassin.Results.Context.ParameterizedModel model,
        int packageMaxJobId,
        int exitCode,
        string abortReason,
        bool runState,
        string? error = null,
        string? stdout = null,
        string? declaredRunFile = null,
        double wallTimeS = 1.25)
    {
        var prefix = ResultsTestSupport.Prefix(job.JobId, packageMaxJobId);
        var directory = ResultsTestSupport.CreateJobFolder(root, job.JobId, packageMaxJobId);
        var seed = new string('a', 64);
        var runName = declaredRunFile;
        if (runState && runName is null)
        {
            runName = prefix + "-run.mcs";
            var state = ResultsTestSupport.SerializeDocument(
                ResultsTestSupport.MakeKmcState(job, model, seedHash: seed));
            await File.WriteAllBytesAsync(Path.Combine(directory, prefix + "-run.mcs"), state);
        }

        await ResultsTestSupport.WriteSolverJsonAsync(
            directory,
            prefix,
            job.JobId,
            exitCode,
            abortReason,
            runName,
            null,
            seed,
            wallTimeS: wallTimeS,
            error: error);
        if (stdout is not null)
        {
            await File.WriteAllTextAsync(Path.Combine(directory, prefix + "-stdout.log"), stdout);
        }
    }

    private static async Task<string> ReadStdoutAsync(string resultsPath, int jobId)
    {
        Microsoft.Data.Sqlite.SqliteConnection connection = new(
            new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
            {
                DataSource = resultsPath,
                Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly,
                Pooling = false,
            }.ToString());
        await using (connection)
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT stdout FROM results WHERE job_id = $job;";
            command.Parameters.AddWithValue("$job", jobId);
            var value = await command.ExecuteScalarAsync();
            return value is DBNull or null ? string.Empty : (string)value;
        }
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
}
