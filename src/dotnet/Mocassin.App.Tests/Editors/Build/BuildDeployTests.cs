// SPDX-License-Identifier: MIT

using Mocassin.Packages.Build.Deploy;

namespace Mocassin.App.Tests.Editors.Build;

[Trait("Tier", "PR-fast")]
public sealed class BuildDeployTests
{
    [Fact]
    public async Task LocalDeployCopiesToChosenDestinationAndLeavesSourceUnchanged()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var editor = harness.Editor;
        editor.OutputPath = harness.Temp.Combine("source.msl");
        await editor.BuildAsync();
        var sourcePath = editor.Result.PackagePath!;
        var original = await File.ReadAllBytesAsync(sourcePath);
        var destination = harness.Temp.Combine("deploy");
        Directory.CreateDirectory(destination);
        editor.Deploy.DestinationDirectory = destination;

        Assert.True(editor.Deploy.CanDeploy, editor.Deploy.DeployValidationMessage);
        await editor.Deploy.DeployCommand.ExecuteAsync(null);

        Assert.False(editor.Deploy.IsDeploying);
        Assert.Equal(string.Empty, editor.Deploy.DeployError);
        Assert.NotNull(editor.Deploy.DeployResult);
        Assert.Equal(Path.Combine(destination, "source.msl"), editor.Deploy.DeployResult!.PackagePath);
        Assert.Equal(original, await File.ReadAllBytesAsync(sourcePath));
        Assert.Equal(original, await File.ReadAllBytesAsync(editor.Deploy.DeployResult.PackagePath));
        Assert.Contains("source.msl", editor.Deploy.DeployResultSummary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LocalDeployWritesHelpersJobListAndJobsRootWhenSelected()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var editor = harness.Editor;
        editor.OutputPath = harness.Temp.Combine("source.msl");
        await editor.BuildAsync();
        var destination = harness.Temp.Combine("deploy");
        Directory.CreateDirectory(destination);
        editor.Deploy.DestinationDirectory = destination;
        editor.Deploy.WriteSlurmScript = true;
        editor.Deploy.WritePbsScript = true;
        editor.Deploy.PrepareJobsDirectory = true;

        await editor.Deploy.DeployCommand.ExecuteAsync(null);

        Assert.False(editor.Deploy.HasDeployError, editor.Deploy.DeployError);
        var result = editor.Deploy.DeployResult!;
        Assert.NotNull(result.SlurmScriptPath);
        Assert.NotNull(result.PbsScriptPath);
        Assert.NotNull(result.JobListPath);
        Assert.NotNull(result.JobsDirectory);
        Assert.True(Directory.Exists(result.JobsDirectory));
        Assert.Equal("1\n2\n3\n4\n5\n6\n", await File.ReadAllTextAsync(result.JobListPath!));
        Assert.Equal("jobs", Path.GetFileName(result.JobsDirectory));
        Assert.Contains("IO_ROOT=\"$SCRIPT_DIR/$JOBS_DIR_NAME\"", await File.ReadAllTextAsync(result.SlurmScriptPath!), StringComparison.Ordinal);
    }

    [Fact]
    public async Task LocalDeployRejectsSameSourceDestinationAndExistingTargetWithoutOverwrite()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var editor = harness.Editor;
        editor.OutputPath = harness.Temp.Combine("source.msl");
        await editor.BuildAsync();
        editor.Deploy.DestinationDirectory = harness.Temp.Path;
        editor.Deploy.FileName = "different.msl";
        Assert.True(editor.Deploy.CanDeploy, editor.Deploy.DeployValidationMessage);
        editor.Deploy.FileName = "source.msl";
        Assert.False(editor.Deploy.CanDeploy);
        Assert.Contains("differ", editor.Deploy.DeployValidationMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task HpcScriptHelperWritesSlurmOrPbsScriptAndJobListNextToPackageWithoutMutation()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var editor = harness.Editor;
        editor.OutputPath = harness.Temp.Combine("source.msl");
        await editor.BuildAsync();
        var sourcePath = editor.Result.PackagePath!;
        var original = await File.ReadAllBytesAsync(sourcePath);
        editor.Deploy.HelperKind = HpcScriptKind.Pbs;

        await editor.Deploy.GenerateHelperCommand.ExecuteAsync(null);

        Assert.False(editor.Deploy.HasHelperError, editor.Deploy.HelperError);
        var result = editor.Deploy.HelperResult!;
        Assert.EndsWith("source-pbs.pbs", result.ScriptPath, StringComparison.Ordinal);
        Assert.EndsWith("source.jobs.txt", result.JobListPath, StringComparison.Ordinal);
        Assert.Equal(original, await File.ReadAllBytesAsync(sourcePath));
    }

    [Fact]
    public async Task DeployFileNameTraversalAndControlCharactersAreRejectedAgreeingWithService()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var editor = harness.Editor;
        editor.OutputPath = harness.Temp.Combine("source.msl");
        await editor.BuildAsync();
        var destination = harness.Temp.Combine("deploy");
        Directory.CreateDirectory(destination);
        editor.Deploy.DestinationDirectory = destination;
        foreach (var name in new[] { "../evil", "a/b", "a\\b", "/root", ".", "..", "x..y", "a\0b", "a\nb" })
        {
            editor.Deploy.FileName = name;
            Assert.False(editor.Deploy.CanDeploy, $"Expected UI to reject '{name}'.");
            Assert.Contains("file name", editor.Deploy.DeployValidationMessage, StringComparison.OrdinalIgnoreCase);
            var serviceValidation = PackageDeploymentService.ValidateRequest(new PackageDeployRequest(
                editor.Result.PackagePath!,
                destination,
                name,
                false,
                false,
                false,
                false,
                []));
            Assert.False(serviceValidation.IsValid, $"Expected service to reject '{name}'.");
            Assert.Contains("file name", serviceValidation.Message!, StringComparison.OrdinalIgnoreCase);
        }

        editor.Deploy.FileName = "valid-bare-name";
        Assert.True(editor.Deploy.CanDeploy, editor.Deploy.DeployValidationMessage);
    }

    [Fact]
    public async Task HistoryIsKeyedByProjectIdAndIgnoresMissingPackageForActions()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var editor = harness.Editor;
        var output = harness.Temp.Combine("out.msl");
        editor.OutputPath = output;
        await editor.BuildAsync();
        Assert.Single(editor.History.Entries);
        Assert.True(editor.History.Entries[0].CanUsePackage);
        Assert.False(editor.History.Entries[0].IsPackageMissing);

        File.Delete(output);
        editor.History.LoadForProject(editor.Session.Id, editor.Session.Path);
        var row = Assert.Single(editor.History.Entries);
        Assert.True(row.IsPackageMissing);
        Assert.Equal("Missing package", row.PackageStateText);
        editor.History.SelectedEntry = row;
        Assert.False(editor.Result.CanInspect);
        Assert.False(editor.Result.CanVerify);
        Assert.False(editor.Result.CanOpenFolder);
        Assert.True(editor.Result.CanCopySummary);
    }

    [Fact]
    public async Task LocalDeployPreparedJobsDirectoryIsGeneratedScriptIoRootAndUnselectedUsesSchedulerDefault()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var editor = harness.Editor;
        editor.OutputPath = harness.Temp.Combine("source.msl");
        await editor.BuildAsync();
        var sourcePath = editor.Result.PackagePath!;

        var withJobs = harness.Temp.Combine("with-jobs");
        Directory.CreateDirectory(withJobs);
        editor.Deploy.DestinationDirectory = withJobs;
        editor.Deploy.FileName = "source.msl";
        editor.Deploy.WriteSlurmScript = true;
        editor.Deploy.WritePbsScript = false;
        editor.Deploy.PrepareJobsDirectory = true;
        await editor.Deploy.DeployCommand.ExecuteAsync(null);
        Assert.False(editor.Deploy.HasDeployError, editor.Deploy.DeployError);
        var withJobsResult = editor.Deploy.DeployResult!;
        Assert.NotNull(withJobsResult.JobsDirectory);
        Assert.True(Directory.Exists(withJobsResult.JobsDirectory));
        var slurm = await File.ReadAllTextAsync(withJobsResult.SlurmScriptPath!);
        Assert.Contains("IO_ROOT=\"$SCRIPT_DIR/$JOBS_DIR_NAME\"", slurm, StringComparison.Ordinal);
        Assert.Contains("--io-root \"$IO_ROOT\"", slurm, StringComparison.Ordinal);

        var withoutJobs = harness.Temp.Combine("without-jobs");
        Directory.CreateDirectory(withoutJobs);
        editor.Deploy.SetSourcePackage(sourcePath);
        editor.Deploy.DestinationDirectory = withoutJobs;
        editor.Deploy.FileName = "source.msl";
        editor.Deploy.WriteSlurmScript = false;
        editor.Deploy.WritePbsScript = true;
        editor.Deploy.PrepareJobsDirectory = false;
        await editor.Deploy.DeployCommand.ExecuteAsync(null);
        Assert.False(editor.Deploy.HasDeployError, editor.Deploy.DeployError);
        var withoutJobsResult = editor.Deploy.DeployResult!;
        Assert.Null(withoutJobsResult.JobsDirectory);
        Assert.False(Directory.Exists(Path.Combine(withoutJobs, "jobs")));
        var pbs = await File.ReadAllTextAsync(withoutJobsResult.PbsScriptPath!);
        Assert.Contains("IO_ROOT=\"${PBS_O_WORKDIR:-$PWD}\"", pbs, StringComparison.Ordinal);
        Assert.DoesNotContain("JOBS_DIR_NAME", pbs, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LocalDeployFailureAndCancellationLeaveSourceAndDestinationUntouched()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var blocking = new BlockingDeploySource(harness.Source);
        using var wrapped = BuildTestSupport.CreateHarness(harness, blocking);
        var editor = wrapped.Editor;
        editor.OutputPath = harness.Temp.Combine("source.msl");
        await editor.BuildAsync();
        var sourcePath = editor.Result.PackagePath!;
        var original = await File.ReadAllBytesAsync(sourcePath);
        var destination = harness.Temp.Combine("deploy");
        Directory.CreateDirectory(destination);
        await File.WriteAllBytesAsync(Path.Combine(destination, "source.msl"), [9, 8, 7]);

        editor.Deploy.SetSourcePackage(sourcePath);
        editor.Deploy.DestinationDirectory = destination;
        editor.Deploy.FileName = "source.msl";
        Assert.False(editor.Deploy.CanDeploy);
        await editor.Deploy.DeployCommand.ExecuteAsync(null);
        Assert.True(editor.Deploy.HasDeployError);
        Assert.Equal([9, 8, 7], await File.ReadAllBytesAsync(Path.Combine(destination, "source.msl")));
        Assert.Equal(original, await File.ReadAllBytesAsync(sourcePath));

        editor.Deploy.Overwrite = true;
        blocking.ArmDeploy();
        var deployTask = editor.Deploy.DeployCommand.ExecuteAsync(null);
        await blocking.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(editor.Deploy.IsDeploying);
        Assert.True(editor.Deploy.CancelDeployCommand.CanExecute(null));
        editor.Deploy.CancelDeployCommand.Execute(null);
        await deployTask.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(editor.Deploy.IsDeploying);
        Assert.True(editor.Deploy.HasDeployMessage);
        Assert.Contains("cancelled", editor.Deploy.DeployMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Equal([9, 8, 7], await File.ReadAllBytesAsync(Path.Combine(destination, "source.msl")));
        Assert.Equal(original, await File.ReadAllBytesAsync(sourcePath));
        Assert.Single(Directory.EnumerateFiles(destination));
    }

    [Fact]
    public async Task HpcScriptHelperRefusesExistingFilesWithoutConfirmationAndReportsPaths()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var editor = harness.Editor;
        editor.OutputPath = harness.Temp.Combine("source.msl");
        await editor.BuildAsync();
        var sourcePath = editor.Result.PackagePath!;
        var original = await File.ReadAllBytesAsync(sourcePath);

        await editor.Deploy.GenerateHelperCommand.ExecuteAsync(null);
        var first = editor.Deploy.HelperResult!;
        var firstScript = await File.ReadAllTextAsync(first.ScriptPath);
        Assert.EndsWith("source-slurm.sbatch", first.ScriptPath, StringComparison.Ordinal);
        Assert.EndsWith("source.jobs.txt", first.JobListPath, StringComparison.Ordinal);
        Assert.Contains("Script: ", editor.Deploy.HelperResultSummary, StringComparison.Ordinal);
        Assert.Contains("Job list: ", editor.Deploy.HelperResultSummary, StringComparison.Ordinal);

        await editor.Deploy.GenerateHelperCommand.ExecuteAsync(null);
        Assert.True(editor.Deploy.HasHelperError);
        Assert.Contains("already exists", editor.Deploy.HelperError, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(firstScript, await File.ReadAllTextAsync(first.ScriptPath));

        editor.Deploy.OverwriteHelperFiles = true;
        harness.Dialogs.ConfirmResult = false;
        await editor.Deploy.GenerateHelperCommand.ExecuteAsync(null);
        var request = Assert.Single(harness.Dialogs.ConfirmRequests);
        Assert.Contains("helper", request.Title, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("cancelled", editor.Deploy.HelperMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(firstScript, await File.ReadAllTextAsync(first.ScriptPath));

        harness.Dialogs.ConfirmResult = true;
        await editor.Deploy.GenerateHelperCommand.ExecuteAsync(null);
        Assert.False(editor.Deploy.HasHelperError, editor.Deploy.HelperError);
        Assert.NotNull(editor.Deploy.HelperResult);
        Assert.Equal(original, await File.ReadAllBytesAsync(sourcePath));
    }

    [Fact]
    public async Task DeployAndHelperUseJobIdsFromBuildResultOrPagedPackageReader()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var editor = harness.Editor;
        editor.OutputPath = harness.Temp.Combine("source.msl");
        editor.JobRange = "2,4-5";
        await editor.BuildAsync();
        var sourcePath = editor.Result.PackagePath!;
        Assert.Equal([2, 4, 5], editor.Result.BuildResult!.JobSelection!.JobIds.ToArray());

        var fromResult = harness.Temp.Combine("from-result");
        Directory.CreateDirectory(fromResult);
        editor.Deploy.DestinationDirectory = fromResult;
        editor.Deploy.FileName = "source.msl";
        editor.Deploy.WriteSlurmScript = true;
        await editor.Deploy.DeployCommand.ExecuteAsync(null);
        Assert.False(editor.Deploy.HasDeployError, editor.Deploy.DeployError);
        Assert.Equal("2\n4\n5\n", await File.ReadAllTextAsync(editor.Deploy.DeployResult!.JobListPath!));

        editor.Deploy.SetSourcePackage(sourcePath, knownJobIds: null);
        var fromReader = harness.Temp.Combine("from-reader");
        Directory.CreateDirectory(fromReader);
        editor.Deploy.DestinationDirectory = fromReader;
        editor.Deploy.FileName = "source.msl";
        editor.Deploy.WriteSlurmScript = false;
        editor.Deploy.WritePbsScript = true;
        await editor.Deploy.DeployCommand.ExecuteAsync(null);
        Assert.False(editor.Deploy.HasDeployError, editor.Deploy.DeployError);
        Assert.Equal("2\n4\n5\n", await File.ReadAllTextAsync(editor.Deploy.DeployResult!.JobListPath!));
    }

    [Fact]
    public async Task DeployAndHelperBoundaryActionsRunOffUiThreadAndAreCancellable()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var blocking = new BlockingDeploySource(harness.Source);
        using var wrapped = BuildTestSupport.CreateHarness(harness, blocking);
        var editor = wrapped.Editor;
        editor.OutputPath = harness.Temp.Combine("source.msl");
        await editor.BuildAsync();
        var destination = harness.Temp.Combine("deploy");
        Directory.CreateDirectory(destination);
        editor.Deploy.DestinationDirectory = destination;
        editor.Deploy.FileName = "source.msl";

        blocking.ArmDeploy();
        var deployTask = editor.Deploy.DeployCommand.ExecuteAsync(null);
        await blocking.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(editor.Deploy.IsDeploying);
        Assert.True(editor.Deploy.IsBusy);
        editor.Deploy.CancelDeployCommand.Execute(null);
        await deployTask.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(editor.Deploy.IsDeploying);
        Assert.Contains("cancelled", editor.Deploy.DeployMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Directory.EnumerateFiles(destination));

        blocking.ArmHelper();
        var helperTask = editor.Deploy.GenerateHelperCommand.ExecuteAsync(null);
        await blocking.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(editor.Deploy.IsGeneratingHelper);
        Assert.True(editor.Deploy.CancelHelperCommand.CanExecute(null));
        editor.Deploy.CancelHelperCommand.Execute(null);
        await helperTask.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(editor.Deploy.IsGeneratingHelper);
        Assert.Contains("cancelled", editor.Deploy.HelperMessage, StringComparison.OrdinalIgnoreCase);
    }
}

internal sealed class BlockingDeploySource : Mocassin.App.ViewModels.Editors.Build.IBuildWorkspaceSource
{
    private readonly Mocassin.App.ViewModels.Editors.Build.IBuildWorkspaceSource inner;
    private bool blockDeploy;
    private bool blockHelper;

    public BlockingDeploySource(Mocassin.App.ViewModels.Editors.Build.IBuildWorkspaceSource inner) => this.inner = inner;

    public TaskCompletionSource Started { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void ArmDeploy()
    {
        blockDeploy = true;
        Started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public void ArmHelper()
    {
        blockHelper = true;
        Started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public IAsyncEnumerable<Mocassin.Packages.Build.BuildEvent> BuildAsync(Mocassin.Core.Project.Project project, Mocassin.Packages.Build.BuildRequest request, CancellationToken cancellationToken = default) => inner.BuildAsync(project, request, cancellationToken);
    public Mocassin.Packages.Jobs.Preview.LatticePreviewCompilation CompileModel(Mocassin.Core.Project.Project project, CancellationToken cancellationToken = default) => inner.CompileModel(project, cancellationToken);
    public long EstimatePackageBytes(Mocassin.Packages.Build.BuildPreview preview) => inner.EstimatePackageBytes(preview);
    public Mocassin.Packages.Build.BuildTargetCheckResult CheckTarget(Mocassin.Core.Project.Project project, Mocassin.Packages.Build.BuildRequest request, Mocassin.Core.Model.BuildTemplate? template, bool overwrite) => inner.CheckTarget(project, request, template, overwrite);
    public Task<Mocassin.Results.Packages.PackageInspection> InspectAsync(string path, CancellationToken cancellationToken = default) => inner.InspectAsync(path, cancellationToken);
    public Task<Mocassin.Results.Packages.PackageVerificationReport> VerifyAsync(string path, CancellationToken cancellationToken = default) => inner.VerifyAsync(path, cancellationToken);
    public Task<Mocassin.Results.Packages.PackageJobPage> ReadJobsAsync(string path, int offset, int count, CancellationToken cancellationToken = default) => inner.ReadJobsAsync(path, offset, count, cancellationToken);
    public Mocassin.Packages.Build.Deploy.PackageDeployValidationResult ValidateDeploy(Mocassin.Packages.Build.Deploy.PackageDeployRequest request) => inner.ValidateDeploy(request);
    public async Task<Mocassin.Packages.Build.Deploy.PackageDeployResult> DeployAsync(Mocassin.Packages.Build.Deploy.PackageDeployRequest request, CancellationToken cancellationToken = default)
    {
        if (blockDeploy)
        {
            Started.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
        }

        return await inner.DeployAsync(request, cancellationToken).ConfigureAwait(false);
    }
    public async Task<Mocassin.Packages.Build.Deploy.HpcScriptResult> WriteHpcScriptsAsync(Mocassin.Packages.Build.Deploy.HpcScriptRequest request, CancellationToken cancellationToken = default)
    {
        if (blockHelper)
        {
            Started.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
        }

        return await inner.WriteHpcScriptsAsync(request, cancellationToken).ConfigureAwait(false);
    }
}
