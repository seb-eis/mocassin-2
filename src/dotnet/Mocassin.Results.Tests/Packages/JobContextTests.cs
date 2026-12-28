// SPDX-License-Identifier: MIT

using Mocassin.Results.Diagnostics;
using Mocassin.Results.Packages;
using Mocassin.Results.Store;
using Mocassin.Results.Tests.Packages.TestSupport;

namespace Mocassin.Results.Tests.Packages;

/// <summary>
/// Verifies job context loading, state binding, hashing, external states, and disposal.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class JobContextTests
{
    [Fact]
    public async Task LoadsEmbeddedAndPreRunStatesAndSharesModel()
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path, jobCount: 2);
        var (package, model, states) = await PrepareAsync(built, temp.Path, 2);
        var run = ResultsTestSupport.SerializeDocument(ResultsTestSupport.MakeKmcState(states[0], model));
        var pre = ResultsTestSupport.SerializeDocument(ResultsTestSupport.MakeKmcState(states[0], model, phase: "prerun"));
        var run2 = ResultsTestSupport.SerializeDocument(ResultsTestSupport.MakeKmcState(states[1], model, seedHash: new string('b', 64)));
        await package.DisposeAsync();
        await ResultsTestSupport.CreateStoreAsync(
            package.ResultsPath,
            ResultsTestSupport.HexSha256(await File.ReadAllBytesAsync(built.Path)),
            rows:
            [
                StoreRow.Completed(1, run, pre),
                StoreRow.Completed(2, run2),
            ]);

        await using var opened = await ResultPackage.OpenAsync(built.Path);
        await using var context1 = await opened.LoadJobAsync(1);
        await using var context2 = await opened.LoadJobAsync(2);
        Assert.NotNull(context1.PrimaryState);
        Assert.NotNull(context1.PreRunState);
        Assert.NotNull(context2.PrimaryState);
        Assert.Null(context2.PreRunState);
        Assert.Equal("run", context1.PrimaryState!.Metadata.Phase);
        Assert.Equal("prerun", context1.PreRunState!.Metadata.Phase);
        Assert.Same(context1.Model, context2.Model);
        Assert.Equal(context1.Info.ModelSignature, context1.Model.Signature);
        Assert.Equal(built.Applied.ModelSignature, context1.Model.ModelSignature);
        Assert.NotNull(context1.Simulation);
        Assert.Equal(context1.Info.Kind, context1.Simulation.Kind);
        Assert.NotNull(context1.Simulation.JobSettings);
        Assert.NotNull(context1.Geometry.SupercellVolumeM3);
        Assert.True(context1.Geometry.SupercellVolumeM3 > 0);

        var primary = context1.PrimaryState!;
        context1.Dispose();
        context1.Dispose();
        Assert.Throws<ObjectDisposedException>(() => _ = context1.PrimaryState);
        Assert.Throws<ObjectDisposedException>(() => _ = context1.Info);
        Assert.Throws<ObjectDisposedException>(() => _ = context1.Model);
        Assert.Throws<ObjectDisposedException>(() => _ = primary.Metadata);
    }

    [Fact]
    public async Task AbsentStateReturnsNullStateWithoutRes010()
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path, jobCount: 2);
        var (package, model, states) = await PrepareAsync(built, temp.Path, 2);
        await package.DisposeAsync();
        var pre = ResultsTestSupport.SerializeDocument(ResultsTestSupport.MakeKmcState(states[1], model, phase: "prerun"));
        await ResultsTestSupport.CreateStoreAsync(
            package.ResultsPath,
            ResultsTestSupport.HexSha256(await File.ReadAllBytesAsync(built.Path)),
            rows:
            [
                StoreRow.Completed(1),
                new StoreRow(2, PreRunState: pre, PreRunStateSha256: ResultsTestSupport.HexSha256(pre)),
            ]);
        await using var opened = await ResultPackage.OpenAsync(built.Path);
        await using var context1 = await opened.LoadJobAsync(1);
        Assert.Null(context1.PrimaryState);
        Assert.Null(context1.PreRunState);
        await using var context2 = await opened.LoadJobAsync(2);
        Assert.Null(context2.PrimaryState);
        Assert.NotNull(context2.PreRunState);
        Assert.Equal("prerun", context2.PreRunState!.Metadata.Phase);
    }

    [Fact]
    public async Task EmbeddedHashErrorsAreRes004()
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path, jobCount: 1);
        var (package, model, states) = await PrepareAsync(built, temp.Path, 1);
        await package.DisposeAsync();
        var run = ResultsTestSupport.SerializeDocument(ResultsTestSupport.MakeKmcState(states[0], model));
        var cases = new[]
        {
            new StoreRow(1, RunState: run, RunStateSha256: new string('0', 64)),
            new StoreRow(1, RunState: run, RunStateSha256: null),
            new StoreRow(1, RunState: null, RunStateSha256: new string('0', 64)),
        };
        foreach (var row in cases)
        {
            await ResultsTestSupport.CreateStoreAsync(
                package.ResultsPath,
                ResultsTestSupport.HexSha256(await File.ReadAllBytesAsync(built.Path)),
                rows: [row]);
            await using var opened = await ResultPackage.OpenAsync(built.Path);
            var exception = await Assert.ThrowsAsync<ResultsException>(() => opened.LoadJobAsync(1));
            Assert.Equal("RES004", exception.Code);
        }
    }

    [Fact]
    public async Task ExternalStatesResolveHashAndRejectEscapeMissingAndMismatch()
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path, jobCount: 1);
        var (package, model, states) = await PrepareAsync(built, temp.Path, 1);
        await package.DisposeAsync();
        var runBytes = ResultsTestSupport.SerializeDocument(ResultsTestSupport.MakeKmcState(states[0], model));
        var runHash = ResultsTestSupport.HexSha256(runBytes);
        var statesDir = Path.Combine(temp.Path, Path.GetFileNameWithoutExtension(package.ResultsPath) + ".states");
        Directory.CreateDirectory(statesDir);
        var relative = "state.states/1-run-" + runHash + ".mcs";
        var full = Path.Combine(temp.Path, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await File.WriteAllBytesAsync(full, runBytes);
        await ResultsTestSupport.CreateStoreAsync(
            package.ResultsPath,
            ResultsTestSupport.HexSha256(await File.ReadAllBytesAsync(built.Path)),
            rows:
            [
                new StoreRow(
                    1,
                    RunStateStorage: "external",
                    RunStatePath: relative,
                    RunStateSha256: runHash),
            ]);
        await using (var opened = await ResultPackage.OpenAsync(built.Path))
        {
            await using var context = await opened.LoadJobAsync(1);
            Assert.NotNull(context.PrimaryState);
            Assert.Equal(1u, context.PrimaryState!.Metadata.JobId);
        }

        var badCases = new[]
        {
            new StoreRow(1, RunStateStorage: "external", RunStatePath: "../escape.mcs", RunStateSha256: runHash),
            new StoreRow(1, RunStateStorage: "external", RunStatePath: Path.GetFullPath(full), RunStateSha256: runHash),
            new StoreRow(1, RunStateStorage: "external", RunStatePath: "state.states/missing.mcs", RunStateSha256: runHash),
            new StoreRow(1, RunStateStorage: "external", RunStatePath: relative, RunStateSha256: new string('0', 64)),
            new StoreRow(1, RunStateStorage: "external", RunStatePath: null, RunStateSha256: runHash),
        };
        foreach (var row in badCases)
        {
            await ResultsTestSupport.CreateStoreAsync(
                package.ResultsPath,
                ResultsTestSupport.HexSha256(await File.ReadAllBytesAsync(built.Path)),
                rows: [row]);
            await using var opened = await ResultPackage.OpenAsync(built.Path);
            var exception = await Assert.ThrowsAsync<ResultsException>(() => opened.LoadJobAsync(1));
            Assert.Equal("RES009", exception.Code);
        }
    }

    [Fact]
    public async Task StateBindingMismatchesAreRes003()
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path, jobCount: 1);
        var (package, model, states) = await PrepareAsync(built, temp.Path, 1);
        await package.DisposeAsync();
        var info = states[0];

        var mutations = new List<(string Name, Func<byte[]> Run, byte[]? PreRun)>
        {
            ("jobId", () => Serialize(ResultsTestSupport.MakeKmcState(info, model, jobId: (uint)info.JobId + 1)), null),
            ("modelSignature", () => Serialize(ResultsTestSupport.MakeKmcState(info, model, modelSignature: new string('b', 64))), null),
            ("phase", () => Serialize(ResultsTestSupport.MakeKmcState(info, model, phase: "prerun")), null),
            ("kind", () => Serialize(ResultsTestSupport.MakeKmcState(info, model, mmc: true)), null),
            ("lattice", () =>
            {
                var doc = ResultsTestSupport.MakeKmcState(
                    info,
                    model,
                    latticeSize: [(uint)info.LatticeA + 1, (uint)info.LatticeB, (uint)info.LatticeC]);
                return Serialize(doc);
            }, null),
            ("cell", () =>
            {
                var doc = ResultsTestSupport.MakeKmcState(info, model);
                doc.Metadata.CellVectorsAngstrom[0][0] *= 2;
                return Serialize(doc);
            }, null),
            ("charges", () =>
            {
                var doc = ResultsTestSupport.MakeKmcState(info, model);
                doc.Metadata.ParticleCharges[1] += 1;
                return Serialize(doc);
            }, null),
            ("symbols", () =>
            {
                var doc = ResultsTestSupport.MakeKmcState(info, model);
                doc.Metadata.ParticleSymbols[1] = "X";
                return Serialize(doc);
            }, null),
            ("vacancy", () =>
            {
                var doc = ResultsTestSupport.MakeKmcState(info, model);
                doc.Metadata.ParticleVacancyFlags[1] = !doc.Metadata.ParticleVacancyFlags[1];
                return Serialize(doc);
            }, null),
            ("prerunOffsetsSeed", () => Serialize(ResultsTestSupport.MakeKmcState(info, model, seedHash: new string('a', 64))),
                Serialize(ResultsTestSupport.MakeKmcState(info, model, phase: "prerun", seedHash: new string('b', 64)))),
        };

        foreach (var (name, runFactory, preRun) in mutations)
        {
            var run = runFactory();
            await ResultsTestSupport.CreateStoreAsync(
                package.ResultsPath,
                ResultsTestSupport.HexSha256(await File.ReadAllBytesAsync(built.Path)),
                rows:
                [
                    new StoreRow(
                        1,
                        RunState: run,
                        RunStateSha256: ResultsTestSupport.HexSha256(run),
                        PreRunState: preRun,
                        PreRunStateSha256: preRun is null ? null : ResultsTestSupport.HexSha256(preRun)),
                ]);
            await using var opened = await ResultPackage.OpenAsync(built.Path);
            var exception = await Assert.ThrowsAsync<ResultsException>(() => opened.LoadJobAsync(1));
            Assert.True(exception.Code == "RES003", $"{name}: expected RES003 but got {exception.Code}: {exception.Message}");
            Assert.Equal(1, exception.JobId);
        }
    }

    [Fact]
    public async Task PreRunStateWithWrongPhaseFailsBinding()
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path, jobCount: 1);
        var (package, model, states) = await PrepareAsync(built, temp.Path, 1);
        await package.DisposeAsync();
        var run = ResultsTestSupport.SerializeDocument(ResultsTestSupport.MakeKmcState(states[0], model));
        var preRunWithRunPhase = ResultsTestSupport.SerializeDocument(ResultsTestSupport.MakeKmcState(states[0], model, phase: "run"));
        await ResultsTestSupport.CreateStoreAsync(
            package.ResultsPath,
            ResultsTestSupport.HexSha256(await File.ReadAllBytesAsync(built.Path)),
            rows:
            [
                new StoreRow(
                    1,
                    RunState: run,
                    RunStateSha256: ResultsTestSupport.HexSha256(run),
                    PreRunState: preRunWithRunPhase,
                    PreRunStateSha256: ResultsTestSupport.HexSha256(preRunWithRunPhase)),
            ]);
        await using var opened = await ResultPackage.OpenAsync(built.Path);
        var exception = await Assert.ThrowsAsync<ResultsException>(() => opened.LoadJobAsync(1));
        Assert.Equal("RES003", exception.Code);
    }

    private static byte[] Serialize(Mocassin.Contracts.State.McsDocument document) =>
        ResultsTestSupport.SerializeDocument(document);

    private static async Task<(ResultPackage Package, Mocassin.Results.Context.ParameterizedModel Model, List<JobInfo> States)> PrepareAsync(
        BuiltPackage built,
        string directory,
        int jobCount)
    {
        var resultsPath = Path.ChangeExtension(built.Path, ".msr");
        await ResultsTestSupport.CreateStoreAsync(
            resultsPath,
            ResultsTestSupport.HexSha256(await File.ReadAllBytesAsync(built.Path)),
            rows: [.. Enumerable.Range(1, jobCount).Select(static id => StoreRow.Completed(id))]);
        var package = await ResultPackage.OpenAsync(built.Path);
        var jobs = new List<JobInfo>();
        await foreach (var job in package.QueryJobsAsync(JobQuery.All))
        {
            jobs.Add(job);
        }

        var model = await package.LoadModelAsync(jobs[0].ModelSignature);
        return (package, model, jobs);
    }
}
