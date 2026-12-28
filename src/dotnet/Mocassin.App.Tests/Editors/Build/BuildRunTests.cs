// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors.Build.Execution;
using Mocassin.Packages.Build;

namespace Mocassin.App.Tests.Editors.Build;

[Trait("Tier", "PR-fast")]
public sealed class BuildRunTests
{
    [Fact]
    public async Task BuildSuccessShowsPathSizeJobCountDurationSelectionAndInspectParity()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var editor = harness.Editor;
        var output = harness.Temp.Combine("out.msl");
        editor.OutputPath = output;
        Assert.False(editor.HasTargetError);

        await editor.BuildAsync();

        Assert.False(editor.IsBuilding);
        Assert.True(editor.HasTargetError);
        Assert.Equal(BuildStatus.Succeeded, editor.Result.BuildResult!.Status);
        Assert.NotNull(editor.Result.Verification);
        Assert.True(editor.Result.Verification!.IsValid);
        Assert.Equal(6, editor.Result.BuildResult.Package!.JobCount);
        Assert.True(File.Exists(output));
        Assert.Equal("Succeeded", editor.Result.OutcomeText);
        Assert.Equal("Passed", editor.Result.VerificationStateText);
        Assert.Contains("out.msl", editor.Result.PackagePathText, StringComparison.Ordinal);
        Assert.Equal(6, editor.Result.BuildResult.JobSelection!.SelectedCount);
        Assert.Equal(6, editor.JobTable.TotalCount);
        Assert.Equal(6, editor.JobTable.Rows.Count);
        Assert.Single(editor.History.Entries);
        Assert.Equal("Succeeded", editor.History.Entries[0].OutcomeText);
        Assert.Equal("Passed", editor.History.Entries[0].VerificationText);
        Assert.Equal(6, editor.Run.Stages.Count);
        Assert.All(editor.Run.Stages, static stage => Assert.Equal(BuildStageStatus.Completed, stage.Status));
        Assert.Single(harness.Notifications.Notifications);
        Assert.Equal("Information", harness.Notifications.Notifications[0].Severity.ToString());
        Assert.Contains("project", harness.Notifications.Notifications[0].Message, StringComparison.OrdinalIgnoreCase);
    }

    private static BuildResult Result(
        BuildStatus status,
        BuildFailureKind failure,
        Mocassin.Packages.SimulationPackage.PackageWriteResult? package = null,
        Mocassin.Packages.Build.BuildPreview? preview = null) =>
        new(
            status,
            failure,
            Mocassin.Packages.Build.BuildIdentity.Empty,
            System.Collections.Immutable.ImmutableArray<Mocassin.Core.Diagnostics.Diagnostic>.Empty,
            null,
            null,
            preview,
            package,
            [],
            TimeSpan.FromSeconds(1));

    private static Mocassin.Packages.SimulationPackage.PackageWriteResult Package(string path = "/tmp/out.msl") =>
        new(path, new string('a', 64), 6, 1, 6, 100, []);

    [Fact]
    public void FailedStageCompletedEventFollowedByFinishedFailureMarksValidateFailedWithoutCompletedTransition()
    {
        var run = new BuildRunViewModel();
        run.Begin(DateTimeOffset.UnixEpoch);
        run.ApplyEvent(new Mocassin.Packages.Build.BuildStageStarted(Mocassin.Packages.Build.BuildStage.Select));
        run.ApplyEvent(new Mocassin.Packages.Build.BuildStageCompleted(Mocassin.Packages.Build.BuildStage.Select, TimeSpan.FromMilliseconds(2)));
        Assert.Equal(BuildStageStatus.Running, run.Stages[0].Status);

        run.ApplyEvent(new Mocassin.Packages.Build.BuildFinished(
            Result(BuildStatus.Failed, BuildFailureKind.TemplateSelection)));

        Assert.Equal(BuildStageStatus.Failed, run.Stages[0].Status);
        Assert.Equal("Select", run.Stages[0].Detail);
        Assert.Equal(BuildStageStatus.Pending, run.Stages[1].Status);
        Assert.Equal(BuildStageStatus.Pending, run.Stages[5].Status);
    }

    [Fact]
    public void ValidateBuildFailureSequenceLeavesCompileRunningUntilFinishedFailure()
    {
        var run = new BuildRunViewModel();
        run.Begin(DateTimeOffset.UnixEpoch);
        foreach (var stage in new[]
        {
            Mocassin.Packages.Build.BuildStage.Select,
            Mocassin.Packages.Build.BuildStage.Validate,
            Mocassin.Packages.Build.BuildStage.Compile,
            Mocassin.Packages.Build.BuildStage.ValidateBuild,
        })
        {
            run.ApplyEvent(new Mocassin.Packages.Build.BuildStageStarted(stage));
            run.ApplyEvent(new Mocassin.Packages.Build.BuildStageCompleted(stage, TimeSpan.FromMilliseconds(1)));
        }

        Assert.Equal(BuildStageStatus.Completed, run.Stages[0].Status);
        Assert.Equal(BuildStageStatus.Running, run.Stages[1].Status);
        Assert.Equal("Validate build", run.Stages[1].Detail);
        Assert.Equal(BuildStageStatus.Pending, run.Stages[2].Status);

        run.ApplyEvent(new Mocassin.Packages.Build.BuildFinished(
            Result(BuildStatus.Failed, BuildFailureKind.Validation)));

        Assert.Equal(BuildStageStatus.Failed, run.Stages[1].Status);
        Assert.Equal("Validate build", run.Stages[1].Detail);
        Assert.Equal(BuildStageStatus.Pending, run.Stages[2].Status);
        Assert.Equal(BuildStageStatus.Pending, run.Stages[3].Status);
        Assert.Equal(BuildStageStatus.Pending, run.Stages[4].Status);
    }

    [Fact]
    public void PreCompileValidateFailureLeavesLaterStagesPending()
    {
        var run = new BuildRunViewModel();
        run.Begin(DateTimeOffset.UnixEpoch);
        run.ApplyEvent(new Mocassin.Packages.Build.BuildStageStarted(Mocassin.Packages.Build.BuildStage.Validate));
        run.ApplyEvent(new Mocassin.Packages.Build.BuildStageCompleted(Mocassin.Packages.Build.BuildStage.Validate, TimeSpan.Zero));
        run.ApplyEvent(new Mocassin.Packages.Build.BuildFinished(Result(BuildStatus.Failed, BuildFailureKind.Validation)));

        Assert.Equal(BuildStageStatus.Failed, run.Stages[0].Status);
        Assert.Equal("Validate", run.Stages[0].Detail);
        Assert.All(run.Stages.Skip(1), static stage => Assert.Equal(BuildStageStatus.Pending, stage.Status));
    }

    [Fact]
    public void JobSelectionAndPreviewFailuresAfterExpandCompletedMapExpandFailed()
    {
        var run = new BuildRunViewModel();
        run.Begin(DateTimeOffset.UnixEpoch);
        run.ApplyEvent(new Mocassin.Packages.Build.BuildStageStarted(Mocassin.Packages.Build.BuildStage.ExpandJobs));
        run.ApplyEvent(new Mocassin.Packages.Build.BuildStageCompleted(Mocassin.Packages.Build.BuildStage.ExpandJobs, TimeSpan.Zero));
        run.ApplyEvent(new Mocassin.Packages.Build.BuildFinished(Result(BuildStatus.Failed, BuildFailureKind.JobSelection)));
        Assert.Equal(BuildStageStatus.Failed, run.Stages[3].Status);
        Assert.Equal("Job selection", run.Stages[3].Detail);
        Assert.Equal(BuildStageStatus.Pending, run.Stages[4].Status);

        run.Begin(DateTimeOffset.UnixEpoch);
        run.ApplyEvent(new Mocassin.Packages.Build.BuildStageStarted(Mocassin.Packages.Build.BuildStage.ExpandJobs));
        run.ApplyEvent(new Mocassin.Packages.Build.BuildStageCompleted(Mocassin.Packages.Build.BuildStage.ExpandJobs, TimeSpan.Zero));
        run.ApplyEvent(new Mocassin.Packages.Build.BuildFinished(Result(BuildStatus.Failed, BuildFailureKind.Preview)));
        Assert.Equal(BuildStageStatus.Failed, run.Stages[3].Status);
        Assert.Equal("Preview", run.Stages[3].Detail);
    }

    [Fact]
    public void InternalFailureMapsCurrentRunningStageAndPreRunInternalMapsValidate()
    {
        var run = new BuildRunViewModel();
        run.Begin(DateTimeOffset.UnixEpoch);
        run.ApplyEvent(new Mocassin.Packages.Build.BuildStageStarted(Mocassin.Packages.Build.BuildStage.Parameterize));
        run.ApplyEvent(new Mocassin.Packages.Build.BuildFinished(Result(BuildStatus.Failed, BuildFailureKind.Internal)));
        Assert.Equal(BuildStageStatus.Failed, run.Stages[2].Status);
        Assert.Equal("Parameterize", run.Stages[2].Detail);

        run.Begin(DateTimeOffset.UnixEpoch);
        run.ApplyEvent(new Mocassin.Packages.Build.BuildFinished(Result(BuildStatus.Failed, BuildFailureKind.Internal)));
        Assert.Equal(BuildStageStatus.Failed, run.Stages[0].Status);
        Assert.Equal("Pre-run", run.Stages[0].Detail);
        Assert.Equal(BuildStageStatus.Pending, run.Stages[5].Status);
    }

    [Fact]
    public void FileLoadFailureAndFileLoadIoMapValidateWithLoadDetail()
    {
        foreach (var kind in new[] { BuildFailureKind.Load, BuildFailureKind.Io })
        {
            var run = new BuildRunViewModel();
            run.Begin(DateTimeOffset.UnixEpoch);
            run.ApplyEvent(new Mocassin.Packages.Build.BuildStageStarted(Mocassin.Packages.Build.BuildStage.Load));
            run.ApplyEvent(new Mocassin.Packages.Build.BuildFinished(Result(BuildStatus.Failed, kind)));
            Assert.Equal(BuildStageStatus.Failed, run.Stages[0].Status);
            Assert.Equal("Load", run.Stages[0].Detail);
        }
    }

    [Fact]
    public void SuccessCompletesUiStageOnNextDistinctStartAndVerifyAfterBuildFinished()
    {
        var run = new BuildRunViewModel();
        run.Begin(DateTimeOffset.UnixEpoch);
        run.ApplyEvent(new Mocassin.Packages.Build.BuildStageStarted(Mocassin.Packages.Build.BuildStage.Select));
        run.ApplyEvent(new Mocassin.Packages.Build.BuildStageStarted(Mocassin.Packages.Build.BuildStage.Compile));
        Assert.Equal(BuildStageStatus.Completed, run.Stages[0].Status);
        Assert.Equal(BuildStageStatus.Running, run.Stages[1].Status);
        run.ApplyEvent(new Mocassin.Packages.Build.BuildStageStarted(Mocassin.Packages.Build.BuildStage.Parameterize));
        run.ApplyEvent(new Mocassin.Packages.Build.BuildStageStarted(Mocassin.Packages.Build.BuildStage.ExpandJobs));
        run.ApplyEvent(new Mocassin.Packages.Build.BuildStageStarted(Mocassin.Packages.Build.BuildStage.GenerateAndWriteJobs));
        run.ApplyEvent(new Mocassin.Packages.Build.BuildStageStarted(Mocassin.Packages.Build.BuildStage.Publish));
        Assert.Equal(BuildStageStatus.Running, run.Stages[4].Status);
        run.ApplyEvent(new Mocassin.Packages.Build.BuildFinished(Result(BuildStatus.Succeeded, BuildFailureKind.None, Package())));
        Assert.Equal(BuildStageStatus.Completed, run.Stages[4].Status);
        Assert.Equal(BuildStageStatus.Pending, run.Stages[5].Status);
        run.BeginVerification();
        Assert.Equal(BuildStageStatus.Running, run.Stages[5].Status);
        run.CompleteVerification(true);
        Assert.Equal(BuildStageStatus.Completed, run.Stages[5].Status);
    }

    [Fact]
    public void CancelledAfterPublishLeavesWriteCompletedVerifySkippedAndPackageKept()
    {
        var run = new BuildRunViewModel();
        run.Begin(DateTimeOffset.UnixEpoch);
        run.ApplyEvent(new Mocassin.Packages.Build.BuildStageStarted(Mocassin.Packages.Build.BuildStage.Publish));
        run.ApplyEvent(new Mocassin.Packages.Build.BuildFinished(Result(BuildStatus.Cancelled, BuildFailureKind.None, Package())));
        run.SkipVerification();
        Assert.Equal(BuildStageStatus.Completed, run.Stages[4].Status);
        Assert.Equal(BuildStageStatus.Skipped, run.Stages[5].Status);
    }

    [Fact]
    public void CancelledDuringVerifyShowsVerifyCancelled()
    {
        var run = new BuildRunViewModel();
        run.Begin(DateTimeOffset.UnixEpoch);
        run.ApplyEvent(new Mocassin.Packages.Build.BuildStageStarted(Mocassin.Packages.Build.BuildStage.Publish));
        run.ApplyEvent(new Mocassin.Packages.Build.BuildFinished(Result(BuildStatus.Succeeded, BuildFailureKind.None, Package())));
        run.BeginVerification();
        run.CancelVerification();
        Assert.Equal(BuildStageStatus.Cancelled, run.Stages[5].Status);
        Assert.Equal("Verify", run.Stages[5].Detail);
    }

    [Fact]
    public void WritePublishAndLatticeFailuresMapToWriteStageWithDetail()
    {
        foreach (var (phase, kind, detail) in new[]
        {
            (Mocassin.Packages.Build.BuildStage.GenerateAndWriteJobs, BuildFailureKind.Io, "Write"),
            (Mocassin.Packages.Build.BuildStage.Publish, BuildFailureKind.PackageWrite, "Publish"),
            (Mocassin.Packages.Build.BuildStage.GenerateAndWriteJobs, BuildFailureKind.LatticeGeneration, "Write"),
        })
        {
            var run = new BuildRunViewModel();
            run.Begin(DateTimeOffset.UnixEpoch);
            run.ApplyEvent(new Mocassin.Packages.Build.BuildStageStarted(phase));
            run.ApplyEvent(new Mocassin.Packages.Build.BuildFinished(Result(BuildStatus.Failed, kind)));
            Assert.Equal(BuildStageStatus.Failed, run.Stages[4].Status);
            Assert.Equal(detail, run.Stages[4].Detail);
            Assert.Equal(BuildStageStatus.Pending, run.Stages[5].Status);
        }
    }

    [Fact]
    public void VerificationFailureMapsToVerifyStageAndKeepsPublishedPackage()
    {
        var run = new BuildRunViewModel();
        run.Begin(DateTimeOffset.UnixEpoch);
        run.ApplyEvent(new Mocassin.Packages.Build.BuildStageStarted(Mocassin.Packages.Build.BuildStage.Publish));
        run.ApplyEvent(new Mocassin.Packages.Build.BuildFinished(Result(BuildStatus.Succeeded, BuildFailureKind.None, Package())));
        run.BeginVerification();
        run.CompleteVerification(false);
        Assert.Equal(BuildStageStatus.Failed, run.Stages[5].Status);
        Assert.Equal("Verify", run.Stages[5].Detail);
        Assert.Equal("Verification failed.", run.StatusText);
    }
}
