// SPDX-License-Identifier: MIT

using System.Text.Json;
using Mocassin.Cli.Tests.CommandLine;
using Mocassin.Packages.Build;

namespace Mocassin.Cli.Tests.Build;

[Trait("Tier", "PR-fast")]
public sealed class BuildTargetParityTests
{
    private static Task<(int ExitCode, string Stdout, string Stderr)> RunAsync(params string[] arguments) =>
        CliTestRunner.RunAsync(arguments);

    private static bool HasDiagnostic(string report, string code)
    {
        using var document = JsonDocument.Parse(report);
        return document.RootElement.GetProperty("diagnostics").EnumerateArray()
            .Any(diagnostic => diagnostic.GetProperty("code").GetString() == code);
    }

    [Fact]
    public async Task InvalidPathMissingParentDirectoryTargetAndExistingTargetCasesMatchCliExitClassification()
    {
        using var test = await CliTestProject.CreateAsync();
        var directoryTarget = Path.Combine(test.Directory, "folder.msl");
        Directory.CreateDirectory(directoryTarget);
        var missingParent = Path.Combine(test.Directory, "missing", "out.msl");
        var existing = Path.Combine(test.Directory, "existing.msl");
        await File.WriteAllBytesAsync(existing, [1, 2, 3]);

        var invalidValidator = BuildTargetValidator.Inspect(test.Path, "bad\0path.msl", null, overwrite: false);
        var directoryValidator = BuildTargetValidator.Inspect(test.Path, directoryTarget, null, overwrite: false);
        var missingValidator = BuildTargetValidator.Inspect(test.Path, missingParent, null, overwrite: false);
        var existingValidator = BuildTargetValidator.Inspect(test.Path, existing, null, overwrite: false);

        var (directoryExit, directoryOutput, _) = await RunAsync("build", test.Path, "-o", directoryTarget, "--json");
        var (missingExit, missingOutput, _) = await RunAsync("build", test.Path, "-o", missingParent, "--json");
        var (existingExit, existingOutput, _) = await RunAsync("build", test.Path, "-o", existing, "--json");
        var (overwriteExit, overwriteOutput, _) = await RunAsync(
            "build", test.Path, "-o", existing, "--force", "--json");

        Assert.Equal(BuildTargetOutcome.InvalidPath, invalidValidator.Outcome);
        Assert.Equal(BuildTargetOutcome.DirectoryTarget, directoryValidator.Outcome);
        Assert.Equal(3, directoryExit);
        Assert.True(HasDiagnostic(directoryOutput, "CLI002"));
        Assert.Equal(BuildTargetOutcome.MissingParentDirectory, missingValidator.Outcome);
        Assert.Equal(3, missingExit);
        Assert.True(HasDiagnostic(missingOutput, "CLI002"));
        Assert.Equal(BuildTargetOutcome.Exists, existingValidator.Outcome);
        Assert.Equal(3, existingExit);
        Assert.True(HasDiagnostic(existingOutput, "CLI003"));
        Assert.Equal(0, overwriteExit);
        using var report = JsonDocument.Parse(overwriteOutput);
        Assert.True(report.RootElement.GetProperty("ok").GetBoolean());
    }

    [Fact]
    public async Task ExistingTargetWithoutOverwriteMatchesCli003AndWithOverwriteIsAccepted()
    {
        using var test = await CliTestProject.CreateAsync();
        var existing = Path.Combine(test.Directory, "existing.msl");
        await File.WriteAllBytesAsync(existing, [9]);

        var without = BuildTargetValidator.Inspect(test.Path, existing, null, overwrite: false);
        var with = BuildTargetValidator.Inspect(test.Path, existing, null, overwrite: true);

        Assert.Equal(BuildTargetOutcome.Exists, without.Outcome);
        Assert.Equal(BuildTargetOutcome.Ready, with.Outcome);
        Assert.False(string.IsNullOrWhiteSpace(without.Message));
        Assert.Null(with.Message);
    }

    [Fact]
    public async Task MissingParentDirectoryMatchesCli002AndDoesNotCreateDirectory()
    {
        using var test = await CliTestProject.CreateAsync();
        var parent = Path.Combine(test.Directory, "missing", "nested");
        var target = Path.Combine(parent, "out.msl");

        var validator = BuildTargetValidator.Inspect(test.Path, target, null, overwrite: false);
        var (exitCode, stdout, _) = await RunAsync("build", test.Path, "-o", target, "--json");

        Assert.Equal(BuildTargetOutcome.MissingParentDirectory, validator.Outcome);
        Assert.Equal(3, exitCode);
        Assert.True(HasDiagnostic(stdout, "CLI002"));
        Assert.False(Directory.Exists(parent));
        Assert.False(File.Exists(target));
    }
}
