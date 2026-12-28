// SPDX-License-Identifier: MIT

using Mocassin.Packages.Build.Deploy;

namespace Mocassin.Packages.Tests.Build.Deploy;

[Trait("Tier", "PR-fast")]
public sealed class HpcScriptGeneratorTests
{
    [Fact]
    public void SlurmScriptAndJobListUseValidatedZeroBasedListMappingAndNoSeed()
    {
        var script = HpcScriptGenerator.GenerateScript(
            HpcScriptKind.Slurm,
            "ceria.msl",
            "ceria.jobs.txt");
        var list = HpcScriptGenerator.GenerateJobList([5, 2, 5]);

        Assert.Contains("#SBATCH --job-name=mocassin", script, StringComparison.Ordinal);
        Assert.Contains("SLURM_ARRAY_TASK_ID", script, StringComparison.Ordinal);
        Assert.Contains("sed -n", script, StringComparison.Ordinal);
        Assert.Contains("--job \"$job_id\"", script, StringComparison.Ordinal);
        Assert.DoesNotContain("--seed", script, StringComparison.Ordinal);
        Assert.Equal("2\n5\n", list);
    }

    [Fact]
    public void PbsScriptValidatesConflictingOrMalformedArrayIdsAndListMapping()
    {
        var script = HpcScriptGenerator.GenerateScript(HpcScriptKind.Pbs, "ceria.msl", "ceria.jobs.txt");

        Assert.Contains("#PBS -N mocassin", script, StringComparison.Ordinal);
        Assert.Contains("PBS_ARRAY_INDEX", script, StringComparison.Ordinal);
        Assert.Contains("PBS_ARRAYID", script, StringComparison.Ordinal);
        Assert.Contains("disagree", script, StringComparison.Ordinal);
        Assert.Contains("^(0|[1-9][0-9]{0,4})$", script, StringComparison.Ordinal);
    }

    [Fact]
    public void GeneratedScriptsQuotePathsDefaultSiblingPackageAndUseIoRoot()
    {
        var slurm = HpcScriptGenerator.GenerateScript(HpcScriptKind.Slurm, "ceria.msl", "ceria.jobs.txt");
        var pbs = HpcScriptGenerator.GenerateScript(HpcScriptKind.Pbs, "ceria.msl", "ceria.jobs.txt");

        Assert.Contains("PACKAGE_NAME='ceria.msl'", slurm, StringComparison.Ordinal);
        Assert.Contains("SCRIPT_DIR=\"$(cd -- \"$(dirname -- \"$0\")\" && pwd)\"", slurm, StringComparison.Ordinal);
        Assert.Contains("exec \"$SIM\" --db \"$DB\" --job \"$job_id\" --io-root \"$IO_ROOT\"", slurm, StringComparison.Ordinal);
        Assert.Contains("IO_ROOT=\"$SLURM_SUBMIT_DIR\"", slurm, StringComparison.Ordinal);
        Assert.Contains("IO_ROOT=\"${PBS_O_WORKDIR:-$PWD}\"", pbs, StringComparison.Ordinal);
    }

    [Fact]
    public void GeneratedJobListIsSortedSelectedIdsAndPartialGapsPreserved()
    {
        Assert.Equal("1\n4\n9\n", HpcScriptGenerator.GenerateJobList([9, 1, 4]));
        Assert.Throws<ArgumentException>(() => HpcScriptGenerator.GenerateJobList([]));
        Assert.Throws<ArgumentException>(() => HpcScriptGenerator.GenerateJobList([0]));
        Assert.Throws<ArgumentException>(() => HpcScriptGenerator.GenerateJobList([100_000]));
    }

    [Fact]
    public void GeneratedScriptsHaveSpdxHeaderNoModuleEvalOrSeedAndPreserveExitCode()
    {
        foreach (var kind in new[] { HpcScriptKind.Slurm, HpcScriptKind.Pbs })
        {
            var script = HpcScriptGenerator.GenerateScript(kind, "ceria.msl", "ceria.jobs.txt");
            var lower = script.ToLowerInvariant();

            Assert.StartsWith("#!/usr/bin/env bash", script, StringComparison.Ordinal);
            Assert.Contains("SPDX-License-Identifier: MIT", script, StringComparison.Ordinal);
            Assert.DoesNotContain("\nmodule ", lower, StringComparison.Ordinal);
            Assert.DoesNotContain("\neval ", lower, StringComparison.Ordinal);
            Assert.DoesNotContain("--seed", lower, StringComparison.Ordinal);
            Assert.Contains("exec \"$SIM\"", script, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void GeneratedScriptsSingleQuoteShellMetacharacterNamesAndNeverInterpolateInCommandSubstitution()
    {
        var name = "a'$(touch_me);&|*?.msl";
        var script = HpcScriptGenerator.GenerateScript(HpcScriptKind.Slurm, name, "jobs.txt");

        Assert.Contains("PACKAGE_NAME='a'\\''$(touch_me);&|*?.msl'", script, StringComparison.Ordinal);
        Assert.DoesNotContain("\"$(dirname \"$0\")/" + name, script, StringComparison.Ordinal);
        Assert.Equal("'a'\\''b'", HpcScriptGenerator.Quote("a'b"));
    }

    [Fact]
    public void GeneratedScriptsRejectControlCharactersInNames()
    {
        Assert.Throws<ArgumentException>(() =>
            HpcScriptGenerator.GenerateScript(HpcScriptKind.Slurm, "bad\nname.msl", "jobs.txt"));
        Assert.Throws<ArgumentException>(() =>
            HpcScriptGenerator.GenerateScript(HpcScriptKind.Pbs, "ok.msl", "bad\0.txt"));
        Assert.Throws<ArgumentException>(() =>
            HpcScriptGenerator.GenerateScript(HpcScriptKind.Slurm, "ok.msl", "jobs.txt", "../escape"));
        Assert.Throws<ArgumentException>(() => HpcScriptGenerator.GenerateScript(HpcScriptKind.Slurm, "../x.msl", "jobs.txt"));
    }

    [Fact]
    public async Task GeneratedScriptsRunWithMetacharacterPackageNamesAndFakeSolver()
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS())
        {
            return;
        }

        var temp = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "mocassin-hpc-" + Guid.NewGuid().ToString("N")));
        temp.Create();
        try
        {
            var name = "pkg '$(x)' ;&|*?.msl";
            var scriptPath = Path.Combine(temp.FullName, "run.sbatch");
            var listPath = Path.Combine(temp.FullName, "jobs.txt");
            var packagePath = Path.Combine(temp.FullName, name);
            var solverPath = Path.Combine(temp.FullName, "fake-solver");
            var outputPath = Path.Combine(temp.FullName, "captured.txt");
            await File.WriteAllTextAsync(scriptPath, HpcScriptGenerator.GenerateScript(HpcScriptKind.Slurm, name, "jobs.txt"));
            await File.WriteAllTextAsync(listPath, HpcScriptGenerator.GenerateJobList([3, 7]));
            await File.WriteAllTextAsync(packagePath, "package");
            await File.WriteAllTextAsync(solverPath, "#!/usr/bin/env bash\nprintf '%s\\n' \"$@\" > \"$CAPTURE\"\n");
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(solverPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            using var process = new System.Diagnostics.Process();
            process.StartInfo.FileName = "/usr/bin/env";
            process.StartInfo.ArgumentList.Add("bash");
            process.StartInfo.ArgumentList.Add(scriptPath);
            process.StartInfo.WorkingDirectory = temp.FullName;
            process.StartInfo.Environment["SLURM_ARRAY_TASK_ID"] = "1";
            process.StartInfo.Environment["SLURM_SUBMIT_DIR"] = temp.FullName;
            process.StartInfo.Environment["MOCASSIN_SIM"] = solverPath;
            process.StartInfo.Environment["CAPTURE"] = outputPath;
            process.StartInfo.RedirectStandardError = true;
            process.StartInfo.RedirectStandardOutput = true;
            process.Start();
            await process.WaitForExitAsync();

            Assert.Equal(0, process.ExitCode);
            var captured = await File.ReadAllLinesAsync(outputPath);
            Assert.Equal(["--db", packagePath, "--job", "7", "--io-root", temp.FullName], captured);
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public void GeneratedScriptsUseJobsDirectoryIoRootWhenProvidedAndSchedulerDefaultOtherwise()
    {
        var withJobs = HpcScriptGenerator.GenerateScript(HpcScriptKind.Slurm, "p.msl", "p.jobs.txt", "jobs");
        var without = HpcScriptGenerator.GenerateScript(HpcScriptKind.Slurm, "p.msl", "p.jobs.txt");

        Assert.Contains("JOBS_DIR_NAME='jobs'", withJobs, StringComparison.Ordinal);
        Assert.Contains("IO_ROOT=\"$SCRIPT_DIR/$JOBS_DIR_NAME\"", withJobs, StringComparison.Ordinal);
        Assert.DoesNotContain("JOBS_DIR_NAME", without, StringComparison.Ordinal);
        Assert.Contains("IO_ROOT=\"$SLURM_SUBMIT_DIR\"", without, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WriteHpcScriptsRefusesExistingFilesWithoutOverwriteAndNeverMutatesPackage()
    {
        var temp = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "mocassin-hpc-write-" + Guid.NewGuid().ToString("N")));
        temp.Create();
        try
        {
            var package = Path.Combine(temp.FullName, "ceria.msl");
            var original = new byte[] { 1, 2, 3, 4 };
            await File.WriteAllBytesAsync(package, original);
            var service = new PackageDeploymentService();
            var request = new HpcScriptRequest(
                package,
                [1, 2],
                HpcScriptKind.Pbs,
                Overwrite: false);

            var result = await service.WriteHpcScriptsAsync(request);

            Assert.EndsWith("ceria-pbs.pbs", result.ScriptPath, StringComparison.Ordinal);
            Assert.EndsWith("ceria.jobs.txt", result.JobListPath, StringComparison.Ordinal);
            Assert.Equal(original, await File.ReadAllBytesAsync(package));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.WriteHpcScriptsAsync(request));
            var overwritten = await service.WriteHpcScriptsAsync(request with { Overwrite = true });
            Assert.Equal(result.ScriptPath, overwritten.ScriptPath);
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }
}
