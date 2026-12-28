// SPDX-License-Identifier: MIT

using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Mocassin.Core.Project;
using Mocassin.Packages.Build;
using Mocassin.Packages.Projects;
using Mocassin.Results.Packages;
using Mocassin.Results.Tests.Packages.TestSupport;

namespace Mocassin.Results.Tests.Packages;

[Trait("Tier", "PR-fast")]
public sealed class BuildPayloadParityTests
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

    private static async Task<(string Model, string Lattice, string Job)> PayloadHashesAsync(string path) =>
        (await TableHashAsync(path, "models", "model_id"),
            await TableHashAsync(path, "lattices", "lattice_id"),
            await TableHashAsync(path, "jobs", "job_id"));

    [Fact]
    public async Task FileAndInMemoryPipelinesProduceIdenticalModelLatticeAndJobPayloadHashes()
    {
        using var temp = new TemporaryDirectory();
        var projectPath = RepositoryPaths.Combine(PackageTestSupport.Sample);
        var project = ProjectJson.Deserialize(await File.ReadAllBytesAsync(projectPath));
        var filePath = Path.Combine(temp.Path, "file.msl");
        var memoryPath = Path.Combine(temp.Path, "memory.msl");
        var created = new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);
        var pipeline = new BuildPipeline();

        var file = await pipeline.BuildToCompletionAsync(new BuildRequest
        {
            ProjectPath = projectPath,
            TargetPath = filePath,
            CreatedUtc = created,
        });
        var memory = await pipeline.BuildProjectToCompletionAsync(project, new BuildRequest
        {
            ProjectPath = projectPath,
            TargetPath = memoryPath,
            CreatedUtc = created,
        });

        Assert.Equal(BuildStatus.Succeeded, file.Status);
        Assert.Equal(BuildStatus.Succeeded, memory.Status);
        Assert.Equal(await PayloadHashesAsync(filePath), await PayloadHashesAsync(memoryPath));
    }

    [Fact]
    public async Task CanonicalSummaryEqualsBetweenFileAndInMemoryPipelineIgnoringBuildMetadata()
    {
        using var temp = new TemporaryDirectory();
        var projectPath = RepositoryPaths.Combine(PackageTestSupport.Sample);
        var project = ProjectJson.Deserialize(await File.ReadAllBytesAsync(projectPath));
        var filePath = Path.Combine(temp.Path, "file.msl");
        var memoryPath = Path.Combine(temp.Path, "memory.msl");
        var pipeline = new BuildPipeline();
        await pipeline.BuildToCompletionAsync(new BuildRequest { ProjectPath = projectPath, TargetPath = filePath });
        await pipeline.BuildProjectToCompletionAsync(project, new BuildRequest { ProjectPath = projectPath, TargetPath = memoryPath });
        var inspector = new MslPackageInspector();

        using var fileSummary = await inspector.BuildCanonicalSummaryAsync(filePath);
        using var memorySummary = await inspector.BuildCanonicalSummaryAsync(memoryPath);

        Assert.Equal(fileSummary.RootElement.GetRawText(), memorySummary.RootElement.GetRawText());
    }

    [Fact]
    public async Task PartialSelectionAndParallelismProduceIdenticalPayloadHashesAndSummary()
    {
        using var temp = new TemporaryDirectory();
        var projectPath = RepositoryPaths.Combine(PackageTestSupport.Sample);
        var project = ProjectJson.Deserialize(await File.ReadAllBytesAsync(projectPath));
        var filePath = Path.Combine(temp.Path, "file.msl");
        var memoryPath = Path.Combine(temp.Path, "memory.msl");
        var pipeline = new BuildPipeline();
        await pipeline.BuildToCompletionAsync(new BuildRequest
        {
            ProjectPath = projectPath,
            TargetPath = filePath,
            JobSelection = "2-3,6",
            MaxDegreeOfParallelism = 1,
        });
        await pipeline.BuildProjectToCompletionAsync(project, new BuildRequest
        {
            ProjectPath = projectPath,
            TargetPath = memoryPath,
            JobSelection = "2-3,6",
            MaxDegreeOfParallelism = 4,
        });
        var inspector = new MslPackageInspector();

        Assert.Equal(await PayloadHashesAsync(filePath), await PayloadHashesAsync(memoryPath));
        using var fileSummary = await inspector.BuildCanonicalSummaryAsync(filePath);
        using var memorySummary = await inspector.BuildCanonicalSummaryAsync(memoryPath);
        Assert.Equal(fileSummary.RootElement.GetRawText(), memorySummary.RootElement.GetRawText());
    }

    [Fact]
    public async Task PreviewBuildAndFullBuildHaveCompatibleModelParameterizationAndJobDescriptors()
    {
        using var temp = new TemporaryDirectory();
        var projectPath = RepositoryPaths.Combine(PackageTestSupport.Sample);
        var target = Path.Combine(temp.Path, "out.msl");
        var pipeline = new BuildPipeline();
        var preview = await pipeline.BuildToCompletionAsync(new BuildRequest
        {
            ProjectPath = projectPath,
            Preview = true,
        });
        var full = await pipeline.BuildToCompletionAsync(new BuildRequest
        {
            ProjectPath = projectPath,
            TargetPath = target,
        });
        var inspection = await new MslPackageInspector().InspectAsync(target);

        Assert.Equal(preview.Identity.ModelSignature, full.Identity.ModelSignature);
        Assert.Equal(preview.Identity.ParameterizationSignature, full.Identity.ParameterizationSignature);
        Assert.Equal(preview.Preview!.TotalJobs, inspection.JobCount);
        Assert.Equal(full.Package!.JobCount, preview.Preview.TotalJobs);
    }
}
