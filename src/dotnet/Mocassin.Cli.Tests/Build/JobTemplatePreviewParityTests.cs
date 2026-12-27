// SPDX-License-Identifier: MIT

using System.Text.Json;
using System.Text.Json.Nodes;
using Mocassin.Packages.Jobs.Preview;
using Mocassin.Packages.Projects;

namespace Mocassin.Cli.Tests.Build;

[Trait("Tier", "PR-fast")]
public sealed class JobTemplatePreviewParityTests
{
    [Fact]
    public async Task PreviewReportMatchesWorkspacePreviewForCeriaSweep()
    {
        var (exitCode, stdout, _) = await Mocassin.Cli.Tests.CommandLine.CliTestRunner.RunAsync(
            "build",
            CliTestProject.SamplePath,
            "--preview",
            "--json");
        Assert.Equal(0, exitCode);
        using var document = JsonDocument.Parse(stdout);
        var preview = document.RootElement.GetProperty("preview");
        var load = await new ProjectStore(options: new ProjectStoreOptions { ValidateOnLoad = false })
            .LoadAsync(CliTestProject.SamplePath);
        var project = load.Project!;
        var template = project.JobTemplates[0];
        var service = new JobTemplateWorkspaceService();
        var compilation = service.Compile(project);
        var workspace = service.TryCreatePreview(project, compilation, template, CancellationToken.None, out _);
        Assert.NotNull(workspace);
        Assert.Equal(preview.GetProperty("totalJobs").GetInt32(), workspace!.Build.TotalJobs);
        Assert.Equal("1-6", $"{workspace.Build.FirstJobId}-{workspace.Build.LastJobId}");
        var collections = preview.GetProperty("collections").EnumerateArray().ToArray();
        Assert.Equal(collections.Length, workspace.Build.Collections.Length);
        for (var i = 0; i < collections.Length; i++)
        {
            Assert.Equal(collections[i].GetProperty("jobCount").GetInt32(), workspace.Build.Collections[i].JobCount);
            var configs = collections[i].GetProperty("configs").EnumerateArray().ToArray();
            Assert.Equal(configs.Length, workspace.Build.Collections[i].Configs.Length);
            for (var j = 0; j < configs.Length; j++)
            {
                Assert.Equal(configs[j].GetProperty("jobCount").GetInt32(), workspace.Build.Collections[i].Configs[j].JobCount);
                Assert.Equal(configs[j].GetProperty("positionCount").GetInt32(), workspace.Build.Collections[i].Configs[j].PositionCount);
                Assert.Equal(configs[j].GetProperty("isChargeNeutral").GetBoolean(), workspace.Build.Collections[i].Configs[j].IsChargeNeutral);
            }
        }

        Assert.False(document.RootElement.GetProperty("preview").TryGetProperty("seedFingerprint", out _));
        Assert.Empty(Directory.GetFiles(System.IO.Path.GetDirectoryName(CliTestProject.SamplePath)!, "*.msl"));
    }

    [Fact]
    public async Task PreviewWarningsAndErrorsMatchCliDiagnosticsForDopingAndLargeJobCases()
    {
        var (sampleExit, sampleStdout, _) = await Mocassin.Cli.Tests.CommandLine.CliTestRunner.RunAsync(
            "build",
            CliTestProject.SamplePath,
            "--preview",
            "--json");
        Assert.Equal(0, sampleExit);
        using var sampleReport = JsonDocument.Parse(sampleStdout);
        var cliSampleWarnings = sampleReport.RootElement.GetProperty("diagnostics").EnumerateArray()
            .Where(static d => d.GetProperty("severity").GetString() == "warning")
            .Select(static d => d.GetProperty("code").GetString())
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
        var load = await new ProjectStore(options: new ProjectStoreOptions { ValidateOnLoad = false })
            .LoadAsync(CliTestProject.SamplePath);
        var service = new JobTemplateWorkspaceService();
        var sampleProject = load.Project!;
        var sampleCompilation = service.Compile(sampleProject);
        _ = service.TryCreatePreview(
            sampleProject,
            sampleCompilation,
            sampleProject.JobTemplates[0],
            CancellationToken.None,
            out var sampleDiagnostics);
        var workspaceSampleWarnings = sampleDiagnostics
            .Where(static d => d.Severity == Mocassin.Core.Diagnostics.DiagnosticSeverity.Warning)
            .Select(static d => d.Code)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Contains("JOB011", workspaceSampleWarnings);
        var cliJobWarnings = cliSampleWarnings
            .Where(static code => code.StartsWith("JOB", StringComparison.Ordinal))
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(cliJobWarnings, workspaceSampleWarnings);

        using var warningFixture = await CliTestProject.CreateAsync(root => RewriteTemplate(root, 11, 1_000, 1));
        var (warningExit, warningStdout, _) = await Mocassin.Cli.Tests.CommandLine.CliTestRunner.RunAsync(
            "build",
            warningFixture.Path,
            "--preview",
            "--json");
        Assert.Equal(0, warningExit);
        using var warningReport = JsonDocument.Parse(warningStdout);
        Assert.Contains(
            warningReport.RootElement.GetProperty("diagnostics").EnumerateArray(),
            static d => d.GetProperty("code").GetString() == "JOB013" && d.GetProperty("severity").GetString() == "warning");
        Assert.Equal(11_000, warningReport.RootElement.GetProperty("preview").GetProperty("totalJobs").GetInt32());
        var warningLoad = await new ProjectStore(options: new ProjectStoreOptions { ValidateOnLoad = false })
            .LoadAsync(warningFixture.Path);
        var warningProject = warningLoad.Project!;
        var warningCompile = service.Compile(warningProject);
        var warningPreview = service.TryCreatePreview(
            warningProject,
            warningCompile,
            warningProject.JobTemplates[0],
            CancellationToken.None,
            out var warningDiagnostics);
        Assert.NotNull(warningPreview);
        Assert.Equal(11_000, warningPreview!.Build.TotalJobs);
        Assert.Contains(warningDiagnostics, static d => d.Code == "JOB013" && d.Severity == Mocassin.Core.Diagnostics.DiagnosticSeverity.Warning);

        using var errorFixture = await CliTestProject.CreateAsync(root => RewriteTemplate(root, 101, 1_000, 1));
        var (errorExit, errorStdout, _) = await Mocassin.Cli.Tests.CommandLine.CliTestRunner.RunAsync(
            "build",
            errorFixture.Path,
            "--preview",
            "--json");
        Assert.NotEqual(0, errorExit);
        using var errorReport = JsonDocument.Parse(errorStdout);
        Assert.Contains(
            errorReport.RootElement.GetProperty("diagnostics").EnumerateArray(),
            static d => d.GetProperty("code").GetString() == "JOB019" && d.GetProperty("severity").GetString() == "error");
        var errorLoad = await new ProjectStore(options: new ProjectStoreOptions { ValidateOnLoad = false })
            .LoadAsync(errorFixture.Path);
        var errorProject = errorLoad.Project!;
        var errorCompile = service.Compile(errorProject);
        var errorPreview = service.TryCreatePreview(
            errorProject,
            errorCompile,
            errorProject.JobTemplates[0],
            CancellationToken.None,
            out var errorDiagnostics);
        Assert.Null(errorPreview);
        Assert.Contains(errorDiagnostics, static d => d.Code == "JOB019" && d.Severity == Mocassin.Core.Diagnostics.DiagnosticSeverity.Error);
    }

    private static void RewriteTemplate(JsonObject root, int configCount, int jobCount, int cell)
    {
        var template = root["jobTemplates"]!.AsArray()[0]!.AsObject();
        var collection = template["collections"]!.AsArray()[0]!.AsObject();
        collection["jobCountPerConfig"] = jobCount;
        collection.Remove("rngSeed");
        collection.Remove("selectionOptimizers");
        var baseConfig = collection["configs"]!.AsArray()[0]!.AsObject();
        var configs = new JsonArray();
        for (var index = 0; index < configCount; index++)
        {
            var copy = JsonNode.Parse(baseConfig.ToJsonString())!.AsObject();
            copy["id"] = Guid.NewGuid().ToString();
            copy["name"] = $"cfg-{index}";
            copy["lattice"] = new JsonObject
            {
                ["a"] = cell,
                ["b"] = cell,
                ["c"] = cell,
            };
            copy.Remove("dopings");
            copy.Remove("overrides");
            configs.Add(copy);
        }

        collection["configs"] = configs;
        var collections = template["collections"]!.AsArray();
        collections.Remove(collection);
        collections.Clear();
        collections.Add(collection);
    }

}
