// SPDX-License-Identifier: MIT

using System.Security.Cryptography;
using Mocassin.Packages.Build.Deploy;

namespace Mocassin.Packages.Tests.Build.Deploy;

[Trait("Tier", "PR-fast")]
public sealed class PackageDeploymentServiceTests
{
    private static (string Root, string Source, string Destination, byte[] Bytes) Setup()
    {
        var root = Path.Combine(Path.GetTempPath(), "mocassin-deploy-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var sourceDir = Path.Combine(root, "source");
        var destination = Path.Combine(root, "destination");
        Directory.CreateDirectory(sourceDir);
        Directory.CreateDirectory(destination);
        var source = Path.Combine(sourceDir, "ceria.msl");
        var bytes = new byte[128 * 1024 + 17];
        Random.Shared.NextBytes(bytes);
        File.WriteAllBytes(source, bytes);
        return (root, source, destination, bytes);
    }

    private static void Cleanup(string root)
    {
        try
        {
            Directory.Delete(root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static string Sha256(string path) =>
        Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

    [Fact]
    public async Task DeployLocalCopiesPackageAtomicallyAndPreservesSourceBytesAndHash()
    {
        var setup = Setup();
        try
        {
            var originalHash = Convert.ToHexStringLower(SHA256.HashData(setup.Bytes));
            var request = new PackageDeployRequest(
                setup.Source,
                setup.Destination,
                FileName: "renamed",
                Overwrite: false,
                WriteSlurmScript: false,
                WritePbsScript: false,
                PrepareJobsDirectory: false,
                JobIds: []);

            var result = await new PackageDeploymentService().DeployAsync(request);

            Assert.Equal(Path.Combine(setup.Destination, "renamed.msl"), result.PackagePath);
            Assert.Equal(originalHash, result.Sha256);
            Assert.Equal(setup.Bytes.Length, result.SizeBytes);
            Assert.Equal(setup.Bytes, await File.ReadAllBytesAsync(setup.Source));
            Assert.Equal(setup.Bytes, await File.ReadAllBytesAsync(result.PackagePath));
            Assert.Equal(originalHash, Sha256(result.PackagePath));
            Assert.Null(result.SlurmScriptPath);
            Assert.Null(result.PbsScriptPath);
            Assert.Null(result.JobsDirectory);
            Assert.Empty(Directory.GetFiles(setup.Destination, "*.mocassin-staging"));
        }
        finally
        {
            Cleanup(setup.Root);
        }
    }

    [Fact]
    public async Task DeployLocalRejectsSourceDestinationCollisionWithoutMutation()
    {
        var setup = Setup();
        try
        {
            var original = await File.ReadAllBytesAsync(setup.Source);
            var request = new PackageDeployRequest(
                setup.Source,
                Path.GetDirectoryName(setup.Source)!,
                FileName: null,
                Overwrite: true,
                WriteSlurmScript: false,
                WritePbsScript: false,
                PrepareJobsDirectory: false,
                JobIds: []);

            var validation = PackageDeploymentService.ValidateRequest(request);

            Assert.False(validation.IsValid);
            Assert.Contains("differ", validation.Message!, StringComparison.OrdinalIgnoreCase);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new PackageDeploymentService().DeployAsync(request));
            Assert.Equal(original, await File.ReadAllBytesAsync(setup.Source));
        }
        finally
        {
            Cleanup(setup.Root);
        }
    }

    [Fact]
    public async Task DeployLocalRequiresOverwriteForExistingDestinationAndPreservesOnFailure()
    {
        var setup = Setup();
        try
        {
            var existing = Path.Combine(setup.Destination, "ceria.msl");
            var original = new byte[] { 9, 8, 7 };
            await File.WriteAllBytesAsync(existing, original);
            var request = new PackageDeployRequest(
                setup.Source,
                setup.Destination,
                FileName: null,
                Overwrite: false,
                WriteSlurmScript: true,
                WritePbsScript: false,
                PrepareJobsDirectory: false,
                JobIds: [1]);

            var validation = PackageDeploymentService.ValidateRequest(request);
            Assert.False(validation.IsValid);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new PackageDeploymentService().DeployAsync(request));
            Assert.Equal(original, await File.ReadAllBytesAsync(existing));
            Assert.False(File.Exists(Path.Combine(setup.Destination, "ceria.jobs.txt")));

            var deployed = await new PackageDeploymentService().DeployAsync(request with { Overwrite = true });
            Assert.Equal(setup.Bytes, await File.ReadAllBytesAsync(deployed.PackagePath));
        }
        finally
        {
            Cleanup(setup.Root);
        }
    }

    [Fact]
    public async Task DeployLocalWritesSlurmAndPbsHelpersJobListAndJobsDirectoryWhenRequested()
    {
        var setup = Setup();
        try
        {
            var request = new PackageDeployRequest(
                setup.Source,
                setup.Destination,
                FileName: null,
                Overwrite: false,
                WriteSlurmScript: true,
                WritePbsScript: true,
                PrepareJobsDirectory: true,
                JobIds: [7, 2, 7]);

            var result = await new PackageDeploymentService().DeployAsync(request);

            Assert.NotNull(result.SlurmScriptPath);
            Assert.NotNull(result.PbsScriptPath);
            Assert.NotNull(result.JobListPath);
            Assert.Equal(Path.Combine(setup.Destination, "jobs"), result.JobsDirectory);
            Assert.True(Directory.Exists(result.JobsDirectory));
            Assert.Equal("2\n7\n", await File.ReadAllTextAsync(result.JobListPath!));
            var slurm = await File.ReadAllTextAsync(result.SlurmScriptPath!);
            var pbs = await File.ReadAllTextAsync(result.PbsScriptPath!);
            Assert.Contains("JOBS_DIR_NAME='jobs'", slurm, StringComparison.Ordinal);
            Assert.Contains("IO_ROOT=\"$SCRIPT_DIR/$JOBS_DIR_NAME\"", slurm, StringComparison.Ordinal);
            Assert.Contains("JOBS_DIR_NAME='jobs'", pbs, StringComparison.Ordinal);
            Assert.Empty(Directory.GetFiles(setup.Destination, "*.mocassin-staging"));
        }
        finally
        {
            Cleanup(setup.Root);
        }
    }

    [Fact]
    public async Task DeployLocalMissingDestinationOrCancellationLeavesNoPartialFiles()
    {
        var setup = Setup();
        try
        {
            var missing = new PackageDeployRequest(
                setup.Source,
                Path.Combine(setup.Root, "missing"),
                null,
                false,
                true,
                false,
                true,
                [1]);
            Assert.False(PackageDeploymentService.ValidateRequest(missing).IsValid);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new PackageDeploymentService().DeployAsync(missing));

            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                new PackageDeploymentService().DeployAsync(
                    new PackageDeployRequest(
                        setup.Source,
                        setup.Destination,
                        null,
                        false,
                        true,
                        true,
                        true,
                        [1]),
                    cancellation.Token));
            Assert.Empty(Directory.GetFileSystemEntries(setup.Destination));
        }
        finally
        {
            Cleanup(setup.Root);
        }
    }

    [Fact]
    public async Task DeployLocalReportsSourceUnchangedAndDestinationFiles()
    {
        var setup = Setup();
        try
        {
            var before = Sha256(setup.Source);
            var result = await new PackageDeploymentService().DeployAsync(new PackageDeployRequest(
                setup.Source,
                setup.Destination,
                "result.msl",
                false,
                true,
                false,
                false,
                [4]));

            Assert.Equal(before, Sha256(setup.Source));
            Assert.Equal(before, result.Sha256);
            Assert.Equal(
                "result-slurm.sbatch|result.jobs.txt|result.msl",
                string.Join("|", Directory.GetFiles(setup.Destination)
                    .Select(static path => Path.GetFileName(path)!)
                    .Order(StringComparer.Ordinal)));
        }
        finally
        {
            Cleanup(setup.Root);
        }
    }

    [Fact]
    public void DeployRejectsFileNameTraversalAbsoluteSeparatorsAndControlCharacters()
    {
        var setup = Setup();
        try
        {
            foreach (var fileName in new[] { "../evil", "a/b", "a\\b", "/abs", ".", "..", "x..y", "a\0b", "a\nb" })
            {
                var request = new PackageDeployRequest(
                    setup.Source,
                    setup.Destination,
                    fileName,
                    false,
                    false,
                    false,
                    false,
                    []);
                var result = PackageDeploymentService.ValidateRequest(request);
                Assert.False(result.IsValid, $"Expected '{fileName}' to be rejected.");
                Assert.Contains("file name", result.Message, StringComparison.OrdinalIgnoreCase);
            }

            foreach (var fileName in new[] { "bare.msl", "bare", "spaced name" })
            {
                var valid = new PackageDeployRequest(
                    setup.Source,
                    setup.Destination,
                    fileName,
                    false,
                    false,
                    false,
                    false,
                    []);
                var result = PackageDeploymentService.ValidateRequest(valid);
                Assert.True(result.IsValid, result.Message);
            }
        }
        finally
        {
            Cleanup(setup.Root);
        }
    }

    [Fact]
    public async Task DeployRejectsSymlinkedDestinationDirectoryAliasingSourceDirectory()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var setup = Setup();
        try
        {
            var alias = Path.Combine(setup.Root, "source-alias");
            Directory.CreateSymbolicLink(alias, Path.GetDirectoryName(setup.Source)!);
            var request = new PackageDeployRequest(
                setup.Source,
                alias,
                FileName: null,
                Overwrite: true,
                WriteSlurmScript: false,
                WritePbsScript: false,
                PrepareJobsDirectory: false,
                JobIds: []);

            var validation = PackageDeploymentService.ValidateRequest(request);

            Assert.False(validation.IsValid);
            Assert.Contains("differ", validation.Message!, StringComparison.OrdinalIgnoreCase);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new PackageDeploymentService().DeployAsync(request));
            Assert.Equal(setup.Bytes, await File.ReadAllBytesAsync(setup.Source));
            Assert.Empty(Directory.GetFiles(setup.Root, "*.mocassin-staging", SearchOption.AllDirectories));
        }
        finally
        {
            Cleanup(setup.Root);
        }
    }

    [Fact]
    public async Task DeployRejectsSymlinkOrEscapingResolvedDestinationTarget()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var setup = Setup();
        try
        {
            var outside = Path.Combine(setup.Root, "outside.msl");
            await File.WriteAllBytesAsync(outside, [1, 2]);
            var link = Path.Combine(setup.Destination, "ceria.msl");
            File.CreateSymbolicLink(link, outside);
            var request = new PackageDeployRequest(
                setup.Source,
                setup.Destination,
                null,
                Overwrite: true,
                false,
                false,
                false,
                []);

            var validation = PackageDeploymentService.ValidateRequest(request);

            Assert.False(validation.IsValid);
            Assert.Contains("symbolic link", validation.Message!, StringComparison.OrdinalIgnoreCase);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new PackageDeploymentService().DeployAsync(request));
            Assert.Equal(new byte[] { 1, 2 }, await File.ReadAllBytesAsync(outside));
        }
        finally
        {
            Cleanup(setup.Root);
        }
    }

    [Fact]
    public async Task DeployWritesOnlyInsideDestinationForAdversarialNames()
    {
        var setup = Setup();
        try
        {
            var name = "evil'$(touch_me);&|*?.msl";
            var result = await new PackageDeploymentService().DeployAsync(new PackageDeployRequest(
                setup.Source,
                setup.Destination,
                name,
                false,
                true,
                true,
                false,
                [1]));

            Assert.Equal(setup.Destination, Path.GetDirectoryName(result.PackagePath));
            Assert.All(
                Directory.GetFiles(setup.Root, "*", SearchOption.AllDirectories),
                path => Assert.True(
                    path.StartsWith(setup.Destination, StringComparison.Ordinal)
                    || path.StartsWith(Path.Combine(setup.Root, "source"), StringComparison.Ordinal),
                    path));
            Assert.DoesNotContain(Directory.GetFiles(setup.Root), static path => path.Contains("touch_me", StringComparison.Ordinal));
        }
        finally
        {
            Cleanup(setup.Root);
        }
    }

    [Fact]
    public async Task DeployOverwriteAppliesToPackageAndHelperFiles()
    {
        var setup = Setup();
        try
        {
            var helper = Path.Combine(setup.Destination, "ceria-slurm.sbatch");
            var list = Path.Combine(setup.Destination, "ceria.jobs.txt");
            await File.WriteAllTextAsync(helper, "old script");
            await File.WriteAllTextAsync(list, "old list");
            var request = new PackageDeployRequest(
                setup.Source,
                setup.Destination,
                null,
                Overwrite: false,
                true,
                false,
                false,
                [3]);

            Assert.False(PackageDeploymentService.ValidateRequest(request).IsValid);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new PackageDeploymentService().DeployAsync(request));
            Assert.Equal("old script", await File.ReadAllTextAsync(helper));
            Assert.Equal("old list", await File.ReadAllTextAsync(list));
            Assert.False(File.Exists(Path.Combine(setup.Destination, "ceria.msl")));

            await new PackageDeploymentService().DeployAsync(request with { Overwrite = true });
            Assert.NotEqual("old script", await File.ReadAllTextAsync(helper));
            Assert.Equal("3\n", await File.ReadAllTextAsync(list));
        }
        finally
        {
            Cleanup(setup.Root);
        }
    }

    [Fact]
    public async Task DeployStagesAndCleansTempFilesOnFailureWithoutTouchingExistingTargets()
    {
        var setup = Setup();
        try
        {
            var existing = Path.Combine(setup.Destination, "ceria.msl");
            await File.WriteAllBytesAsync(existing, [5, 5, 5]);
            var jobs = Path.Combine(setup.Destination, "jobs");
            await File.WriteAllTextAsync(jobs, "file blocking jobs");
            var request = new PackageDeployRequest(
                setup.Source,
                setup.Destination,
                null,
                Overwrite: true,
                true,
                false,
                true,
                [1]);

            Assert.False(PackageDeploymentService.ValidateRequest(request).IsValid);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new PackageDeploymentService().DeployAsync(request));
            Assert.Equal(new byte[] { 5, 5, 5 }, await File.ReadAllBytesAsync(existing));
            Assert.Empty(Directory.GetFiles(setup.Destination, "*.mocassin-staging"));
        }
        finally
        {
            Cleanup(setup.Root);
        }
    }

    [Fact]
    public async Task DeployWithPreparedJobsDirectoryUsesJobsAsScriptIoRootAndWithoutItUsesSchedulerDefault()
    {
        var setup = Setup();
        try
        {
            var withJobs = await new PackageDeploymentService().DeployAsync(new PackageDeployRequest(
                setup.Source,
                setup.Destination,
                "with.msl",
                false,
                true,
                false,
                true,
                [1]));
            var withoutJobs = await new PackageDeploymentService().DeployAsync(new PackageDeployRequest(
                setup.Source,
                setup.Destination,
                "without.msl",
                false,
                true,
                false,
                false,
                [1]));

            Assert.Contains("JOBS_DIR_NAME='jobs'", await File.ReadAllTextAsync(withJobs.SlurmScriptPath!), StringComparison.Ordinal);
            Assert.Null(withoutJobs.JobsDirectory);
            Assert.DoesNotContain("JOBS_DIR_NAME", await File.ReadAllTextAsync(withoutJobs.SlurmScriptPath!), StringComparison.Ordinal);
        }
        finally
        {
            Cleanup(setup.Root);
        }
    }
}
