// SPDX-License-Identifier: MIT

using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Mocassin.Packages.Build;
using Mocassin.Results.Packages;

namespace Mocassin.App.Tests.Editors.Build;

[Trait("Tier", "PR-fast")]
public sealed class BuildGuiParityTests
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

        var inspector = new MslPackageInspector();
        using var leftSummary = await inspector.BuildCanonicalSummaryAsync(left);
        using var rightSummary = await inspector.BuildCanonicalSummaryAsync(right);
        Assert.Equal(leftSummary.RootElement.GetRawText(), rightSummary.RootElement.GetRawText());
    }

    [Fact]
    public async Task GuiBuildPayloadHashesAndCanonicalSummaryMatchFilePipelineForCeriaSample()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var guiPath = harness.Temp.Combine("gui.msl");
        var filePath = harness.Temp.Combine("file.msl");
        harness.Editor.OutputPath = guiPath;

        await harness.Editor.BuildAsync();
        Assert.Equal("Succeeded", harness.Editor.Result.OutcomeText);
        Assert.NotNull(harness.Editor.Result.Verification);
        Assert.True(harness.Editor.Result.Verification!.IsValid);

        var file = await new BuildPipeline().BuildToCompletionAsync(new BuildRequest
        {
            ProjectPath = harness.ProjectPath,
            TargetPath = filePath,
        });
        Assert.Equal(BuildStatus.Succeeded, file.Status);
        await AssertPayloadParityAsync(guiPath, filePath);
    }

    [Fact]
    public async Task GuiBuildPartialRangeAndParallelismMatchFilePipeline()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var guiPath = harness.Temp.Combine("gui.msl");
        var filePath = harness.Temp.Combine("file.msl");
        harness.Editor.OutputPath = guiPath;
        harness.Editor.JobRange = "2-3,6";
        harness.Editor.ParallelismText = "1";

        await harness.Editor.BuildAsync();
        Assert.Equal("Succeeded", harness.Editor.Result.OutcomeText);
        Assert.Equal(3, harness.Editor.Result.BuildResult!.Package!.JobCount);
        Assert.Equal([2, 3, 6], harness.Editor.JobTable.Rows.Select(static row => row.JobId).ToArray());

        var file = await new BuildPipeline().BuildToCompletionAsync(new BuildRequest
        {
            ProjectPath = harness.ProjectPath,
            TargetPath = filePath,
            JobSelection = "2-3,6",
            MaxDegreeOfParallelism = 4,
        });
        Assert.Equal(BuildStatus.Succeeded, file.Status);
        await AssertPayloadParityAsync(guiPath, filePath);
    }

    [Fact]
    public async Task GuiBuildSummaryMatchesMocassinInspect()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var guiPath = harness.Temp.Combine("gui.msl");
        harness.Editor.OutputPath = guiPath;
        await harness.Editor.BuildAsync();
        var inspection = await new MslPackageInspector().InspectAsync(guiPath);

        Assert.Equal(inspection.JobCount, harness.Editor.Result.BuildResult!.Package!.JobCount);
        Assert.Equal(inspection.LatticeCount, harness.Editor.Result.BuildResult.Package.LatticeCount);
        Assert.Equal(inspection.Models.Length, harness.Editor.Result.BuildResult.Package.ModelCount);
        Assert.Equal(inspection.SizeBytes, harness.Editor.Result.BuildResult.Package.SizeBytes);
        Assert.Equal(inspection.LatticeReuseFactor, harness.Editor.Result.BuildResult.Package.LatticeReuseFactor);

        await harness.Editor.Result.InspectCommand.ExecuteAsync(null);
        Assert.Null(harness.Editor.Result.InspectError);
        Assert.NotNull(harness.Editor.Result.Inspection);
        Assert.Equal(inspection.JobCount, harness.Editor.Result.Inspection!.JobCount);
        Assert.Equal(inspection.LatticeCount, harness.Editor.Result.Inspection.LatticeCount);
        Assert.Equal(inspection.Models.Length, harness.Editor.Result.Inspection.Models.Length);
        Assert.Contains($"{inspection.JobCount}", harness.Editor.Result.PackageSummary, StringComparison.Ordinal);
        Assert.Contains($"{inspection.LatticeCount}", harness.Editor.Result.PackageSummary, StringComparison.Ordinal);
        Assert.Contains($"{inspection.Models.Length}", harness.Editor.Result.PackageSummary, StringComparison.Ordinal);

        await harness.Editor.Result.VerifyCommand.ExecuteAsync(null);
        Assert.Null(harness.Editor.Result.VerificationError);
        Assert.NotNull(harness.Editor.Result.Verification);
        Assert.True(harness.Editor.Result.Verification!.IsValid);
        Assert.Equal(inspection.JobCount, harness.Editor.Result.Verification.Inspection.JobCount);
    }

    [Fact]
    public async Task GuiBuildUsesInMemoryProjectPathAndNeverLoadsProjectFile()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var guiPath = harness.Temp.Combine("gui.msl");
        harness.Editor.OutputPath = guiPath;
        var before = Mocassin.Core.Project.ProjectHasher.ComputeDocument(harness.Editor.Session.Project);
        await File.WriteAllTextAsync(harness.ProjectPath, "{ this is not a project");

        await harness.Editor.BuildAsync();

        Assert.Equal("Succeeded", harness.Editor.Result.OutcomeText);
        Assert.True(File.Exists(guiPath));
        Assert.Equal(before, Mocassin.Core.Project.ProjectHasher.ComputeDocument(harness.Editor.Session.Project));
        Assert.Contains("not a project", await File.ReadAllTextAsync(harness.ProjectPath), StringComparison.Ordinal);
    }
}
