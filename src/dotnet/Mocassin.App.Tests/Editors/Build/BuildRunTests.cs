// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors.Build;
using Mocassin.Packages.Projects.Validation;
using Mocassin.App.ViewModels.Editors.Build.Execution;
using Mocassin.Core.Editing;
using Mocassin.Core.Units;
using Mocassin.Packages.Build;
using Mocassin.Packages.Jobs.Preview;

namespace Mocassin.App.Tests.Editors.Build;

[Trait("Tier", "PR-fast")]
public sealed class BuildRunTests
{
    private static readonly string[] logLevels = ["info", "warning", "error"];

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

    [Fact]
    public void BuildFailureMapsEveryFailureKindToStageMessageDiagnosticsAndNoPartial()
    {
        var cases = new (BuildFailureKind Kind, BuildStage? Phase, int Stage, string Detail)[]
        {
            (BuildFailureKind.None, null, 0, "Pre-run"),
            (BuildFailureKind.Io, BuildStage.Select, 0, "Select"),
            (BuildFailureKind.Io, BuildStage.Publish, 4, "Publish"),
            (BuildFailureKind.Validation, BuildStage.Validate, 0, "Validate"),
            (BuildFailureKind.Compilation, BuildStage.Compile, 1, "Compile"),
            (BuildFailureKind.Validation, BuildStage.ValidateBuild, 1, "Validate build"),
            (BuildFailureKind.Parameterization, BuildStage.Parameterize, 2, "Parameterize"),
            (BuildFailureKind.JobExpansion, BuildStage.ExpandJobs, 3, "Expand"),
            (BuildFailureKind.JobSelection, BuildStage.ExpandJobs, 3, "Job selection"),
            (BuildFailureKind.Preview, BuildStage.ExpandJobs, 3, "Preview"),
            (BuildFailureKind.PackageWrite, BuildStage.Publish, 4, "Publish"),
            (BuildFailureKind.LatticeGeneration, BuildStage.GenerateAndWriteJobs, 4, "Write"),
            (BuildFailureKind.TemplateSelection, BuildStage.Select, 0, "Select"),
            (BuildFailureKind.Internal, BuildStage.Parameterize, 2, "Parameterize"),
        };
        foreach (var (kind, phase, stage, detail) in cases)
        {
            var run = new BuildRunViewModel();
            run.Begin(DateTimeOffset.UnixEpoch);
            if (phase is { } started)
            {
                run.ApplyEvent(new Mocassin.Packages.Build.BuildStageStarted(started));
            }

            run.ApplyEvent(new Mocassin.Packages.Build.BuildFinished(Result(BuildStatus.Failed, kind)));
            Assert.Equal(BuildStageStatus.Failed, run.Stages[stage].Status);
            Assert.Equal(detail, run.Stages[stage].Detail);
            Assert.All(run.Stages.Skip(stage + 1), static item => Assert.Equal(BuildStageStatus.Pending, item.Status));
            Assert.Equal(BuildStageStatus.Pending, run.Stages[5].Status);
        }
    }

    [Fact]
    public void RequestValidationExceptionWithoutBuildFinishedMapsToValidatePreRun()
    {
        var run = new BuildRunViewModel();
        run.Begin(DateTimeOffset.UnixEpoch);
        run.ApplyBuildFinished(Result(BuildStatus.Failed, BuildFailureKind.Internal));
        Assert.Equal(BuildStageStatus.Failed, run.Stages[0].Status);
        Assert.Equal("Pre-run", run.Stages[0].Detail);
        Assert.All(run.Stages.Skip(1), static stage => Assert.Equal(BuildStageStatus.Pending, stage.Status));
    }

    [Fact]
    public async Task BuildRequestValidationExceptionWithoutBuildFinishedMapsToValidatePreRun()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var throwing = new ThrowingBuildSource(harness.Source);
        using var wrapped = BuildTestSupport.CreateHarness(harness, throwing);
        wrapped.Editor.OutputPath = harness.Temp.Combine("out.msl");
        await wrapped.Editor.BuildAsync();
        Assert.Equal("Failed", wrapped.Editor.Result.OutcomeText);
        Assert.Equal(BuildStageStatus.Failed, wrapped.Editor.Run.Stages[0].Status);
        Assert.Equal("Pre-run", wrapped.Editor.Run.Stages[0].Detail);
        Assert.Contains(wrapped.Editor.Run.LogEntries, static entry => entry.Level == "error");
        Assert.False(File.Exists(harness.Temp.Combine("out.msl")));
        Assert.Single(wrapped.Editor.History.Entries);
        Assert.Equal("Failed", wrapped.Editor.History.Entries[0].OutcomeText);
    }

    [Fact]
    public async Task BuildProgressIsMonotonicAndLogEntriesHaveTimestampsPhaseLabelsAndDiagnostics()
    {
        var run = new BuildRunViewModel();
        run.Begin(DateTimeOffset.UnixEpoch);
        run.ApplyEvent(new Mocassin.Packages.Build.BuildStarted(20, 20));
        run.ApplyEvent(new Mocassin.Packages.Build.BuildProgress(
            BuildStage.GenerateAndWriteJobs,
            1,
            20,
            "job-1",
            TimeSpan.FromSeconds(1)));
        run.ApplyEvent(new Mocassin.Packages.Build.BuildProgress(
            BuildStage.GenerateAndWriteJobs,
            0,
            20,
            "job-1",
            TimeSpan.FromSeconds(2)));
        Assert.Equal(1, run.ProgressCompleted);
        Assert.Equal("1/20", run.ProgressText);
        for (var completed = 2; completed <= 10; completed++)
        {
            run.ApplyEvent(new Mocassin.Packages.Build.BuildProgress(
                BuildStage.GenerateAndWriteJobs,
                completed,
                20,
                $"job-{completed}",
                TimeSpan.FromSeconds(completed)));
        }

        Assert.Equal(10, run.ProgressCompleted);
        Assert.Equal("job-10", run.CurrentJob);
        Assert.InRange(run.ProgressFraction, 0.1, 0.9);
        Assert.Contains("ETA", run.EtaText, StringComparison.Ordinal);
        for (var index = 0; index < BuildRunViewModel.MaxLogEntries + 10; index++)
        {
            run.AddLog(DateTimeOffset.UnixEpoch, "info", $"line {index}");
        }

        Assert.Equal(BuildRunViewModel.MaxLogEntries, run.LogEntries.Count);
        Assert.True(run.LogTrimmed);
        Assert.DoesNotContain(run.LogEntries, entry => entry.Text == "line 0");
        Assert.Contains(run.LogEntries, entry => entry.Text == $"line {BuildRunViewModel.MaxLogEntries + 9}");

        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        harness.Editor.OutputPath = harness.Temp.Combine("out.msl");
        await harness.Editor.BuildAsync();
        var log = harness.Editor.Run.LogEntries;
        Assert.NotEmpty(log);
        Assert.All(log, entry =>
        {
            Assert.Equal(harness.Clock.GetUtcNow(), entry.TimestampUtc);
            Assert.Contains(entry.Level, logLevels);
            Assert.False(string.IsNullOrWhiteSpace(entry.DisplayText));
        });
        Assert.Contains(log, static entry => entry.Text.Contains("Build started", StringComparison.Ordinal));
        Assert.Contains(log, static entry => entry.Text.Contains("Phase start: validate", StringComparison.Ordinal));
        Assert.Contains(log, static entry => entry.Text.Contains("Phase end: validate", StringComparison.Ordinal));
        Assert.Contains(log, static entry => entry.Text.Contains("Phase start: write", StringComparison.Ordinal));
        Assert.Contains(log, static entry => entry.Text.Contains("Phase end: publish", StringComparison.Ordinal));
        Assert.Contains(log, static entry => entry.Text.Contains("Verification passed", StringComparison.Ordinal));
        Assert.DoesNotContain(log, static entry => entry.Text.Contains("Phase succeeded", StringComparison.Ordinal));
    }

    [Fact]
    public async Task BuildUsesCurrentInMemoryProjectWithoutSavingOrChangingDirtyState()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var editor = harness.Editor;
        var originalFile = await File.ReadAllTextAsync(harness.ProjectPath);
        var cell = editor.Session.Project.Model.Structure.Cell;
        var edit = editor.Coordinator.Apply(
            "Change cell parameters",
            (core, project) => core.SetCellParameters(
                project,
                cell with
                {
                    A = new LengthAngstrom(cell.A.Value + 0.05),
                    B = new LengthAngstrom(cell.B.Value + 0.05),
                    C = new LengthAngstrom(cell.C.Value + 0.05),
                }));
        Assert.Equal(Mocassin.App.ViewModels.Editing.EditApplyOutcome.Applied, edit.Outcome);
        Assert.True(editor.Session.IsDirty);
        var undo = editor.Session.Document.UndoStack.Length;
        var expectedSignature = new JobTemplateWorkspaceService().Compile(editor.Session.Project).ModelSignature;
        editor.OutputPath = harness.Temp.Combine("in-memory.msl");

        await editor.BuildAsync();

        Assert.Equal("Succeeded", editor.Result.OutcomeText);
        Assert.Equal(expectedSignature, editor.Result.BuildResult!.Identity.ModelSignature);
        Assert.Equal(originalFile, await File.ReadAllTextAsync(harness.ProjectPath));
        Assert.True(editor.Session.IsDirty);
        Assert.Equal(undo, editor.Session.Document.UndoStack.Length);
    }

    [Fact]
    public async Task BuildCancelBeforePublishLeavesNoPartialPackageAndShowsCancelled()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var blocking = new BlockingBuildSource(harness.Source);
        using var wrapped = BuildTestSupport.CreateHarness(harness, blocking);
        var editor = wrapped.Editor;
        editor.OutputPath = harness.Temp.Combine("out.msl");
        var task = editor.BuildAsync();
        await blocking.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(editor.IsBuilding);
        Assert.False(editor.BuildCommand.CanExecute(null));
        await editor.BuildAsync();
        editor.CancelBuild();
        blocking.Release.SetResult();
        await task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(editor.IsBuilding);
        Assert.Equal("Cancelled", editor.Result.OutcomeText);
        Assert.Equal("Pending", editor.Result.VerificationStateText);
        Assert.Equal(BuildStageStatus.Cancelled, editor.Run.Stages[0].Status);
        Assert.All(editor.Run.Stages.Skip(1), static stage => Assert.Equal(BuildStageStatus.Pending, stage.Status));
        Assert.False(File.Exists(harness.Temp.Combine("out.msl")));
        Assert.Empty(Directory.EnumerateFiles(harness.Temp.Path, "*.mocassin*"));
        Assert.Single(editor.History.Entries);
        Assert.Equal("Cancelled", editor.History.Entries[0].OutcomeText);
        Assert.Equal("Skipped", editor.History.Entries[0].VerificationText);
    }

    [Fact]
    public async Task BuildCompactPartialRangeAndParallelismReachPipelineRequest()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var capturing = new CapturingBuildWorkspaceSource(harness.Source);
        using var wrapped = BuildTestSupport.CreateHarness(harness, capturing);
        var editor = wrapped.Editor;
        var output = harness.Temp.Combine("options.msl");
        await File.WriteAllBytesAsync(output, [7, 7]);
        editor.OutputPath = output;
        Assert.True(editor.HasTargetError);
        await editor.BuildAsync();
        Assert.Null(capturing.LastRequest);
        Assert.Equal([7, 7], await File.ReadAllBytesAsync(output));

        editor.Overwrite = true;
        editor.Compact = true;
        editor.JobRange = "2,4-5";
        editor.ParallelismText = "3";
        await editor.BuildAsync();

        Assert.Equal("Succeeded", editor.Result.OutcomeText);
        Assert.NotNull(capturing.LastRequest);
        Assert.False(capturing.LastRequest!.Preview);
        Assert.True(capturing.LastRequest.Overwrite);
        Assert.True(capturing.LastRequest.Compact);
        Assert.Equal("2,4-5", capturing.LastRequest.JobSelection);
        Assert.Equal(3, capturing.LastRequest.MaxDegreeOfParallelism);
        Assert.Equal(output, capturing.LastRequest.TargetPath);
        Assert.Null(capturing.LastRequest.BuildTemplateId);
        Assert.Equal([2, 4, 5], editor.JobTable.Rows.Select(static row => row.JobId).ToArray());
        Assert.Equal([2, 4, 5], editor.Result.BuildResult!.JobSelection!.JobIds.ToArray());
    }

    [Fact]
    public async Task BuildSuccessActionsOpenFolderInspectVerifyCopySummaryAndLogExport()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var editor = harness.Editor;
        var output = harness.Temp.Combine("out.msl");
        editor.OutputPath = output;
        var logPath = harness.Temp.Combine("build.log");
        harness.Storage.SavePath = logPath;
        await editor.BuildAsync();

        await editor.Result.OpenFolderCommand.ExecuteAsync(null);
        Assert.Equal([harness.Temp.Path], harness.Launcher.Folders);

        await editor.Result.CopySummaryCommand.ExecuteAsync(null);
        Assert.Single(harness.Clipboard.Values);
        Assert.Contains(output, harness.Clipboard.Values[0], StringComparison.Ordinal);

        await editor.Result.InspectCommand.ExecuteAsync(null);
        Assert.NotNull(editor.Result.Inspection);
        Assert.Null(editor.Result.InspectError);
        await editor.Result.VerifyCommand.ExecuteAsync(null);
        Assert.NotNull(editor.Result.Verification);
        Assert.Null(editor.Result.VerificationError);
        Assert.NotEmpty(editor.Result.Checks);

        await editor.ExportLogCommand.ExecuteAsync(null);
        Assert.True(harness.Storage.Files.ContainsKey(logPath));
        var exported = harness.Storage.Files[logPath];
        Assert.Contains("MOCASSIN build log", exported, StringComparison.Ordinal);
        Assert.Contains("Project path:", exported, StringComparison.Ordinal);
        Assert.Contains("Phase start: validate", exported, StringComparison.Ordinal);
        Assert.Contains("Verification passed", exported, StringComparison.Ordinal);
        Assert.Contains("Exported build log to", editor.EditorMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BuildInspectAndVerifyRunCancellablyAndReportErrorsWithoutMutation()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var source = new GatedActionSource(harness.Source);
        using var wrapped = BuildTestSupport.CreateHarness(harness, source);
        var editor = wrapped.Editor;
        var output = harness.Temp.Combine("out.msl");
        editor.OutputPath = output;
        await editor.BuildAsync();
        var original = await File.ReadAllBytesAsync(output);

        source.ArmInspect();
        var inspectTask = editor.Result.InspectCommand.ExecuteAsync(null);
        await source.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(editor.Result.IsInspecting);
        Assert.False(editor.Result.InspectCommand.CanExecute(null));
        editor.Result.CancelActionCommand.Execute(null);
        await inspectTask.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(editor.Result.IsInspecting);
        Assert.Contains("cancelled", editor.Result.ActionMessage, StringComparison.OrdinalIgnoreCase);

        source.InspectException = new InvalidDataException("inspect failed");
        await editor.Result.InspectCommand.ExecuteAsync(null);
        Assert.Equal("inspect failed", editor.Result.InspectError);
        Assert.True(editor.Result.HasInspectError);

        source.VerifyException = new IOException("verify failed");
        await editor.Result.VerifyCommand.ExecuteAsync(null);
        Assert.Equal("verify failed", editor.Result.VerificationError);
        Assert.True(editor.Result.HasVerificationError);
        Assert.Equal(original, await File.ReadAllBytesAsync(output));
    }

    [Fact]
    public async Task JobTablePagesFromPackageWithBoundedReadsNamesAndErrors()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var paged = new PagedJobSource(harness.Source, totalCount: 401);
        using var wrapped = BuildTestSupport.CreateHarness(harness, paged);
        var editor = wrapped.Editor;
        await editor.JobTable.LoadPackageAsync("paged.msl");
        Assert.Equal(200, editor.JobTable.Rows.Count);
        Assert.Equal(401, editor.JobTable.TotalCount);
        Assert.Equal("Page 1 of 3 · 401 jobs", editor.JobTable.PageText);
        Assert.True(editor.JobTable.NextCommand.CanExecute(null));
        Assert.False(editor.JobTable.PreviousCommand.CanExecute(null));
        Assert.Equal([0], paged.RequestedOffsets.ToArray());
        Assert.All(paged.RequestedCounts, static count => Assert.Equal(BuildJobTableViewModel.PageSize, count));
        Assert.Equal("Page 1 of 3", editor.JobTable.PageAndTotalText.Split('·')[0].Trim());

        await editor.JobTable.NextCommand.ExecuteAsync(null);
        Assert.Equal(200, editor.JobTable.Rows.Count);
        Assert.Equal("Page 2 of 3 · 401 jobs", editor.JobTable.PageText);
        Assert.True(editor.JobTable.PreviousCommand.CanExecute(null));
        await editor.JobTable.NextCommand.ExecuteAsync(null);
        Assert.Single(editor.JobTable.Rows);
        Assert.Equal("Page 3 of 3 · 401 jobs", editor.JobTable.PageText);
        Assert.False(editor.JobTable.NextCommand.CanExecute(null));
        await editor.JobTable.PreviousCommand.ExecuteAsync(null);
        Assert.Equal(200, editor.JobTable.Rows.Count);

        paged.Throw = true;
        await editor.JobTable.RefreshCommand.ExecuteAsync(null);
        Assert.True(editor.JobTable.HasError);
        Assert.Contains("paged read failed", editor.JobTable.ErrorMessage!, StringComparison.Ordinal);
        Assert.Empty(editor.JobTable.Rows);
        Assert.Equal(0, editor.JobTable.TotalCount);
    }

    [Fact]
    public async Task BuildWorkspaceCloseCancelsActiveBuildAndClearsPartial()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var blocking = new BlockingBuildSource(harness.Source);
        var wrapped = BuildTestSupport.CreateHarness(harness, blocking);
        wrapped.Editor.OutputPath = harness.Temp.Combine("out.msl");
        var task = wrapped.Editor.BuildAsync();
        await blocking.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(wrapped.Editor.IsBuilding);
        wrapped.Editor.Dispose();
        blocking.Release.SetResult();
        await task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(File.Exists(harness.Temp.Combine("out.msl")));
        Assert.Null(wrapped.Editor.Result.BuildResult);
        Assert.Empty(harness.Diagnostics.GetDiagnostics(wrapped.Editor.Session.Id));
        var settings = harness.SettingsStore.Saved!;
        var entry = Assert.Single(settings.Build.Projects.Single(project => project.ProjectId == wrapped.Editor.Session.Id).History);
        Assert.Equal(Mocassin.App.ViewModels.Settings.Build.BuildHistoryOutcome.Cancelled, entry.Outcome);
        Assert.Equal(Mocassin.App.ViewModels.Settings.Build.BuildHistoryVerification.Skipped, entry.Verification);
    }

    [Fact]
    public async Task ReloadReplacedProjectCancelsActiveBuildAndClearsPreflightAndResult()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var blocking = new BlockingBuildSource(harness.Source);
        using var wrapped = BuildTestSupport.CreateHarness(harness, blocking);
        var editor = wrapped.Editor;
        editor.OutputPath = harness.Temp.Combine("out.msl");
        await BuildTestSupport.RefreshPreflightAsync(harness);
        var task = editor.BuildAsync();
        await blocking.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(editor.IsBuilding);

        var replacement = editor.Session.Project with { Metadata = editor.Session.Project.Metadata with { Name = "Replaced project" } };
        var document = new ProjectDocument(replacement);
        editor.Session.Document = document;
        editor.Session.EditCoordinator.ReplaceDocument(document, canEdit: true);
        blocking.Release.SetResult();
        await task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Null(editor.Preflight.Result);
        Assert.False(editor.IsCompiled);
        Assert.Null(editor.Result.BuildResult);
        Assert.Empty(harness.Diagnostics.GetDiagnostics(editor.Session.Id));
        Assert.False(File.Exists(harness.Temp.Combine("out.msl")));
        var settings = harness.SettingsStore.Saved!;
        var entry = Assert.Single(settings.Build.Projects.Single(project => project.ProjectId == editor.Session.Id).History);
        Assert.Equal(Mocassin.App.ViewModels.Settings.Build.BuildHistoryOutcome.Cancelled, entry.Outcome);
        Assert.Equal(Mocassin.App.ViewModels.Settings.Build.BuildHistoryVerification.Skipped, entry.Verification);
        var row = Assert.Single(editor.History.Entries);
        Assert.Equal("Cancelled", row.OutcomeText);
    }

    [Fact]
    public async Task BuildTemplateListOptionsAndInputsValidateWithoutInventingCodes()
    {
        using var harness = await BuildTestSupport.CreateAsync("tests/contracts/project-parameterization-warning.mocprj");
        var editor = harness.Editor;
        Assert.Equal(
            ["Name", "Default", "Job template", "Parameterization", "Output name", "Signature", "Status"],
            BuildWorkspaceEditorViewModel.Columns.Select(static column => column.Header).ToArray());
        Assert.Single(editor.Session.Project.BuildTemplates);
        Assert.True(editor.RequestSelection(editor.Session.Project.BuildTemplates[0].Id.Value));
        Assert.Single(editor.Table.Rows);
        var detail = Assert.IsType<BuildTemplateDetailViewModel>(editor.Detail);
        Assert.NotEmpty(detail.JobTemplateOptions);
        Assert.NotEmpty(detail.ParameterizationOptions);

        editor.JobRange = "not a range";
        Assert.True(editor.HasJobRangeError);
        Assert.Contains("1", editor.JobRangeError, StringComparison.Ordinal);
        Assert.False(editor.CanStartBuild);
        editor.JobRange = "all";
        editor.ParallelismText = "0";
        Assert.True(editor.HasParallelismError);
        Assert.Contains("1 and 256", editor.ParallelismError, StringComparison.Ordinal);
        editor.ParallelismText = "4";
        editor.OutputPath = harness.Temp.Combine("missing", "out.msl");
        Assert.True(editor.HasTargetError);
        Assert.False(editor.BuildCommand.CanExecute(null));
        var diagnosticCodes = editor.Preflight.DiagnosticRows
            .Select(static row => row.Code)
            .ToArray();
        Assert.All(diagnosticCodes, code => Assert.True(
            DiagnosticCatalog.Default.TryGet(code, out _),
            $"Diagnostic {code} is not registered."));
    }

    [Fact]
    public async Task BuildDiagnosticCodesAreAllRegisteredInCatalog()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        harness.Editor.OutputPath = harness.Temp.Combine("out.msl");
        await BuildTestSupport.RefreshPreflightAsync(harness);
        await harness.Editor.BuildAsync();
        var codes = harness.Editor.Result.DiagnosticRows.Select(static row => row.Code)
            .Concat(harness.Editor.Preflight.DiagnosticRows.Select(static row => row.Code))
            .Concat(harness.Editor.CompileDiagnostics.Select(static diagnostic => diagnostic.Code))
            .Where(static code => !string.IsNullOrWhiteSpace(code))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        Assert.NotEmpty(codes);
        Assert.All(codes, code => Assert.True(
            DiagnosticCatalog.Default.TryGet(code, out _),
            $"Diagnostic {code} is not registered in DiagnosticCatalog."));
    }
}
