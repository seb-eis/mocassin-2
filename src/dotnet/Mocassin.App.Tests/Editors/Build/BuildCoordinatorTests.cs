// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors.Build.Execution;
using Mocassin.Results.Packages;

namespace Mocassin.App.Tests.Editors.Build;

[Trait("Tier", "PR-fast")]
public sealed class BuildCoordinatorTests
{
    [Fact]
    public async Task CoordinatorPostPublishCancellationSkipsVerifyAndKeepsHistoryVerificationSkipped()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var packagePath = harness.Temp.Combine("published.msl");
        await File.WriteAllBytesAsync(packagePath, [1, 2, 3]);
        var source = new ScriptedBuildOutcomeSource(
            harness.Source,
            Mocassin.Packages.Build.BuildStatus.Cancelled,
            packagePath,
            new PackageVerificationReport(
                true,
                [new PackageVerificationCheck("PKG001", true, "ok")],
                [],
                new PackageInspection(
                    1,
                    "1.0",
                    DateTimeOffset.UnixEpoch,
                    harness.Editor.Session.Id,
                    "test",
                    "all",
                    "1",
                    "1",
                    "0",
                    [],
                    0,
                    1,
                    [],
                    0,
                    0,
                    0,
                    0,
                    3,
                    0)));
        using var wrapped = BuildTestSupport.CreateHarness(harness, source);
        wrapped.Editor.OutputPath = harness.Temp.Combine("target.msl");
        await wrapped.Editor.BuildAsync();

        Assert.Equal(0, source.VerifyCalls);
        Assert.Equal("Cancelled (published)", wrapped.Editor.Result.OutcomeText);
        Assert.Equal("Skipped", wrapped.Editor.Result.VerificationStateText);
        Assert.Equal(BuildStageStatus.Completed, wrapped.Editor.Run.Stages[4].Status);
        Assert.Equal(BuildStageStatus.Skipped, wrapped.Editor.Run.Stages[5].Status);
        var entry = Assert.Single(wrapped.Editor.History.Entries).Entry;
        Assert.Equal(Mocassin.App.ViewModels.Settings.Build.BuildHistoryOutcome.Cancelled, entry.Outcome);
        Assert.Equal(Mocassin.App.ViewModels.Settings.Build.BuildHistoryVerification.Skipped, entry.Verification);
    }

    [Fact]
    public async Task CoordinatorVerificationCancellationShowsVerifyCancelledAndHistoryVerificationSkipped()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var packagePath = harness.Temp.Combine("published.msl");
        await File.WriteAllBytesAsync(packagePath, [1, 2, 3]);
        var source = new ScriptedBuildOutcomeSource(
            harness.Source,
            Mocassin.Packages.Build.BuildStatus.Succeeded,
            packagePath,
            new PackageVerificationReport(
                true,
                [new PackageVerificationCheck("PKG001", true, "ok")],
                [],
                new PackageInspection(
                    1,
                    "1.0",
                    DateTimeOffset.UnixEpoch,
                    harness.Editor.Session.Id,
                    "test",
                    "all",
                    "1",
                    "1",
                    "0",
                    [],
                    0,
                    1,
                    [],
                    0,
                    0,
                    0,
                    0,
                    3,
                    0)))
        {
            BlockVerification = true,
        };
        using var wrapped = BuildTestSupport.CreateHarness(harness, source);
        wrapped.Editor.OutputPath = harness.Temp.Combine("target.msl");
        var task = wrapped.Editor.BuildAsync();
        await source.VerificationStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        wrapped.Editor.CancelBuild();
        await task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(1, source.VerifyCalls);
        Assert.Equal("Cancelled (published)", wrapped.Editor.Result.OutcomeText);
        Assert.Equal("Cancelled", wrapped.Editor.Result.VerificationStateText);
        Assert.Equal(BuildStageStatus.Cancelled, wrapped.Editor.Run.Stages[5].Status);
        var entry = Assert.Single(wrapped.Editor.History.Entries).Entry;
        Assert.Equal(Mocassin.App.ViewModels.Settings.Build.BuildHistoryOutcome.Cancelled, entry.Outcome);
        Assert.Equal(Mocassin.App.ViewModels.Settings.Build.BuildHistoryVerification.Skipped, entry.Verification);
    }

    [Fact]
    public async Task CoordinatorFailedPrePublicationBuildKeepsVerifyPending()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        harness.Editor.OutputPath = harness.Temp.Combine("failed.msl");
        harness.Editor.JobRange = "99";
        await harness.Editor.BuildAsync();
        Assert.Equal("Failed", harness.Editor.Result.OutcomeText);
        Assert.Equal("Pending", harness.Editor.Result.VerificationStateText);
        Assert.Equal(BuildStageStatus.Pending, harness.Editor.Run.Stages[5].Status);
        var entry = Assert.Single(harness.Editor.History.Entries).Entry;
        Assert.Equal(Mocassin.App.ViewModels.Settings.Build.BuildHistoryOutcome.Failed, entry.Outcome);
        Assert.Equal(Mocassin.App.ViewModels.Settings.Build.BuildHistoryVerification.Skipped, entry.Verification);
    }
}
