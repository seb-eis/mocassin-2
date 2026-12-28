// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.App.ViewModels.Editors.Build.Deploy;
using Mocassin.Packages.Build.Deploy;
using Mocassin.Packages.Projects.Templates;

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
        foreach (var name in new[] { "../evil", "a/b", "a\\b", "/root", "a\0b" })
        {
            editor.Deploy.FileName = name;
            Assert.False(editor.Deploy.CanDeploy);
            Assert.False(PackageDeploymentService.ValidateRequest(new PackageDeployRequest(
                editor.Result.PackagePath!,
                destination,
                name,
                false,
                false,
                false,
                false,
                [])).IsValid);
        }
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
}
