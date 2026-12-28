// SPDX-License-Identifier: MIT

using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Mocassin.Cli.Tests.CommandLine;
using Mocassin.Core.Project;
using Mocassin.Packages.Build;

namespace Mocassin.Cli.Tests.Build;

[Trait("Tier", "PR-fast")]
public sealed class BuildCommandParityTests
{
    private static async Task<string> TableHashAsync(string packagePath, string table, string keyColumn)
    {
        await using var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder
            {
                DataSource = packagePath,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false,
            }.ToString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT payload FROM {table} ORDER BY {keyColumn} ASC;";
        await using var reader = await command.ExecuteReaderAsync();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        while (await reader.ReadAsync())
        {
            var bytes = (byte[])reader.GetValue(0);
            hash.AppendData(BitConverter.GetBytes(bytes.Length));
            hash.AppendData(bytes);
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private static async Task AssertPayloadParityAsync(string left, string right)
    {
        foreach (var (table, key) in new[] { ("models", "model_id"), ("lattices", "lattice_id"), ("jobs", "job_id") })
        {
            Assert.Equal(await TableHashAsync(left, table, key), await TableHashAsync(right, table, key));
        }
    }

    [Fact]
    public async Task CliBuildPackageMatchesInMemoryPipelinePayloadHashesAndSummaryForCeriaSample()
    {
        using var test = await CliTestProject.CreateAsync();
        var cliTarget = Path.Combine(test.Directory, "cli.msl");
        var memoryTarget = Path.Combine(test.Directory, "memory.msl");
        var project = ProjectJson.Deserialize(await File.ReadAllBytesAsync(test.Path));

        var (exitCode, stdout, _) = await CliTestRunner.RunAsync(
            "build", test.Path, "-o", cliTarget, "--json");
        var memory = await new BuildPipeline().BuildProjectToCompletionAsync(project, new BuildRequest
        {
            ProjectPath = test.Path,
            TargetPath = memoryTarget,
        });

        Assert.Equal(0, exitCode);
        Assert.Equal(BuildStatus.Succeeded, memory.Status);
        await AssertPayloadParityAsync(cliTarget, memoryTarget);
        using var report = JsonDocument.Parse(stdout);
        var package = report.RootElement.GetProperty("package");
        Assert.Equal(memory.Package!.JobCount, package.GetProperty("jobCount").GetInt32());
        Assert.Equal(memory.Package.LatticeCount, package.GetProperty("latticeCount").GetInt32());
        Assert.Equal(memory.Package.ModelCount, package.GetProperty("modelCount").GetInt32());
    }

    [Fact]
    public async Task CliBuildPartialSelectionMatchesInMemoryPipelinePackage()
    {
        using var test = await CliTestProject.CreateAsync();
        var cliTarget = Path.Combine(test.Directory, "cli.msl");
        var memoryTarget = Path.Combine(test.Directory, "memory.msl");
        var project = ProjectJson.Deserialize(await File.ReadAllBytesAsync(test.Path));

        var (exitCode, stdout, _) = await CliTestRunner.RunAsync(
            "build", test.Path, "-o", cliTarget, "--jobs", "2,5", "--parallel", "1", "--json");
        var memory = await new BuildPipeline().BuildProjectToCompletionAsync(project, new BuildRequest
        {
            ProjectPath = test.Path,
            TargetPath = memoryTarget,
            JobSelection = "2,5",
            MaxDegreeOfParallelism = 4,
        });

        Assert.Equal(0, exitCode);
        Assert.Equal(BuildStatus.Succeeded, memory.Status);
        await AssertPayloadParityAsync(cliTarget, memoryTarget);
        using var report = JsonDocument.Parse(stdout);
        Assert.Equal(2, report.RootElement.GetProperty("jobSelection").GetProperty("selectedCount").GetInt32());
        Assert.Equal(6, report.RootElement.GetProperty("jobSelection").GetProperty("expandedCount").GetInt32());
    }

    [Fact]
    public async Task CliBuildPreviewMatchesInMemoryPipelinePreviewCountsAndDiagnostics()
    {
        var sample = CliTestProject.SamplePath;
        var project = ProjectJson.Deserialize(await File.ReadAllBytesAsync(sample));
        var (exitCode, stdout, _) = await CliTestRunner.RunAsync(
            "build", sample, "--preview", "--json");
        var preview = await new BuildPipeline().BuildProjectToCompletionAsync(project, new BuildRequest
        {
            ProjectPath = sample,
            Preview = true,
        });

        Assert.Equal(0, exitCode);
        Assert.Equal(BuildStatus.Succeeded, preview.Status);
        using var report = JsonDocument.Parse(stdout);
        Assert.Equal(preview.Preview!.TotalJobs, report.RootElement.GetProperty("preview").GetProperty("totalJobs").GetInt32());
        Assert.Equal(preview.Preview.Collections.Length,
            report.RootElement.GetProperty("preview").GetProperty("collections").GetArrayLength());
        Assert.Equal(
            preview.Diagnostics.Select(static diagnostic => diagnostic.Code).Order(StringComparer.Ordinal).ToArray(),
            report.RootElement.GetProperty("diagnostics").EnumerateArray()
                .Select(static diagnostic => diagnostic.GetProperty("code").GetString()!)
                .Order(StringComparer.Ordinal)
                .ToArray());
    }
}
