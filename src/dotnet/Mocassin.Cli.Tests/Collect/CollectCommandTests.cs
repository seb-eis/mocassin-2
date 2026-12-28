// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text.Json;
using Mocassin.Cli.CommandLine;
using Mocassin.Cli.Tests.CommandLine;
using Mocassin.Cli.Tests.TestSupport;

namespace Mocassin.Cli.Tests.Collect;

[Trait("Tier", "PR-fast")]
public sealed class CollectCommandTests
{
    [Fact]
    public async Task JsonReportMatchesSchemaEmitsEventsAndPreservesInputs()
    {
        using var temp = new TempDirectory();
        var packagePath = EvaluationCliFixture.FixturePath;
        var jobsRoot = Path.Combine(temp.Path, "jobs");
        var resultsPath = Path.Combine(temp.Path, "collected.msr");
        var document = await EvaluationCliFixture.BuildRichStateAsync(packagePath, 1);
        await EvaluationCliFixture.WriteJobFolderAsync(jobsRoot, 1, 6, document);
        var packageBytes = await File.ReadAllBytesAsync(packagePath);
        var folderFiles = Directory.EnumerateFiles(jobsRoot, "*", SearchOption.AllDirectories).Order().ToArray();

        var (exitCode, stdout, stderr) = await CliTestRunner.RunAsync(
            "collect",
            packagePath,
            "--dir",
            jobsRoot,
            "--results",
            resultsPath,
            "--jobs",
            "1",
            "--json");

        Assert.Equal(0, exitCode);
        JsonSchemaAssert.Matches("collect-v1", stdout);
        using var report = JsonDocument.Parse(stdout);
        var root = report.RootElement;
        Assert.Equal("collect", root.GetProperty("kind").GetString());
        Assert.True(root.GetProperty("ok").GetBoolean());
        Assert.Equal(1, root.GetProperty("counts").GetProperty("collected").GetInt32());
        Assert.Equal(0, root.GetProperty("counts").GetProperty("failed").GetInt32());
        Assert.Equal("1", root.GetProperty("jobSelection").GetString());
        Assert.Equal(EvaluationCliFixture.Hash(packagePath), root.GetProperty("packageSignature").GetString());
        Assert.Equal(Path.GetFullPath(resultsPath), root.GetProperty("resultsPath").GetString());
        Assert.Equal("collected", root.GetProperty("jobs")[0].GetProperty("outcome").GetString());
        Assert.Equal("completed", root.GetProperty("jobs")[0].GetProperty("status").GetString());
        Assert.True(File.Exists(resultsPath));
        Assert.Equal(packageBytes, await File.ReadAllBytesAsync(packagePath));
        Assert.Equal(
            folderFiles,
            Directory.EnumerateFiles(jobsRoot, "*", SearchOption.AllDirectories).Order().ToArray());

        var events = stderr.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
            .Select(static line => JsonElement.Parse(line))
            .ToArray();
        Assert.Equal("collect.started", events[0].GetProperty("event").GetString());
        Assert.Equal(1, events[0].GetProperty("total").GetInt32());
        Assert.Contains(events, static item => item.GetProperty("event").GetString() == "collect.progress");
        var finished = events[^1];
        Assert.Equal("collect.finished", finished.GetProperty("event").GetString());
        Assert.Equal(1, finished.GetProperty("collected").GetInt32());
        Assert.Equal(0, finished.GetProperty("failed").GetInt32());
        Assert.Equal(0, finished.GetProperty("missing").GetInt32());
        Assert.Equal(0, finished.GetProperty("invalid").GetInt32());
    }

    [Fact]
    public async Task HumanSummaryAndMixedCountsUseExpectedExitCodes()
    {
        using var temp = new TempDirectory();
        var packagePath = EvaluationCliFixture.FixturePath;
        var jobsRoot = Path.Combine(temp.Path, "jobs");
        var resultsPath = Path.Combine(temp.Path, "mixed.msr");
        var document = await EvaluationCliFixture.BuildRichStateAsync(packagePath, 1);
        await EvaluationCliFixture.WriteJobFolderAsync(jobsRoot, 1, 6, document);

        var (mixedExit, mixedStdout, _) = await CliTestRunner.RunAsync(
            "collect",
            packagePath,
            "--dir",
            jobsRoot,
            "--results",
            resultsPath,
            "--jobs",
            "1-2",
            "--json");
        Assert.Equal(5, mixedExit);
        JsonSchemaAssert.Matches("collect-v1", mixedStdout);
        using var mixed = JsonDocument.Parse(mixedStdout);
        Assert.Equal(1, mixed.RootElement.GetProperty("counts").GetProperty("collected").GetInt32());
        Assert.Equal(1, mixed.RootElement.GetProperty("counts").GetProperty("missing").GetInt32());
        Assert.False(mixed.RootElement.GetProperty("ok").GetBoolean());

        var allMissingPath = Path.Combine(temp.Path, "missing.msr");
        var (missingExit, missingStdout, _) = await CliTestRunner.RunAsync(
            "collect",
            packagePath,
            "--dir",
            jobsRoot,
            "--results",
            allMissingPath,
            "--jobs",
            "6",
            "--json");
        Assert.Equal(1, missingExit);
        JsonSchemaAssert.Matches("collect-v1", missingStdout);
        Assert.False(File.Exists(allMissingPath));

        var dryPath = Path.Combine(temp.Path, "dry.msr");
        var (dryExit, dryStdout, _) = await CliTestRunner.RunAsync(
            "collect",
            packagePath,
            "--dir",
            jobsRoot,
            "--results",
            dryPath,
            "--jobs",
            "1",
            "--dry-run",
            "--external-states",
            "--json");
        Assert.Equal(0, dryExit);
        JsonSchemaAssert.Matches("collect-v1", dryStdout);
        using var dry = JsonDocument.Parse(dryStdout);
        Assert.True(dry.RootElement.GetProperty("dryRun").GetBoolean());
        Assert.False(File.Exists(dryPath));

        var (humanExit, humanStdout, humanStderr) = await CliTestRunner.RunAsync(
            "collect",
            packagePath,
            "--dir",
            jobsRoot,
            "--results",
            Path.Combine(temp.Path, "human.msr"),
            "--jobs",
            "1");
        Assert.Equal(0, humanExit);
        Assert.Contains("Outcome: collected=1", humanStdout, StringComparison.Ordinal);
        Assert.Equal(string.Empty, humanStderr);
    }

    [Fact]
    public async Task UsageAndIoErrorsReturnTwoOrThreeWithSchemaValidJson()
    {
        using var temp = new TempDirectory();
        var packagePath = EvaluationCliFixture.FixturePath;
        var jobsRoot = Path.Combine(temp.Path, "jobs");
        Directory.CreateDirectory(jobsRoot);

        var (syntaxExit, syntaxStdout, _) = await CliTestRunner.RunAsync(
            "collect", packagePath, "--dir", jobsRoot, "--jobs", "0", "--json");
        Assert.Equal(2, syntaxExit);
        JsonSchemaAssert.Matches("collect-v1", syntaxStdout);
        using var syntax = JsonDocument.Parse(syntaxStdout);
        Assert.Equal("CLI005", syntax.RootElement.GetProperty("diagnostics")[0].GetProperty("code").GetString());

        var (unknownExit, unknownStdout, _) = await CliTestRunner.RunAsync(
            "collect", packagePath, "--dir", jobsRoot, "--jobs", "99", "--json");
        Assert.Equal(2, unknownExit);
        JsonSchemaAssert.Matches("collect-v1", unknownStdout);

        var (ioExit, ioStdout, _) = await CliTestRunner.RunAsync(
            "collect", packagePath, "--dir", Path.Combine(temp.Path, "absent"), "--jobs", "1", "--json");
        Assert.Equal(3, ioExit);
        JsonSchemaAssert.Matches("collect-v1", ioStdout);
        using var io = JsonDocument.Parse(ioStdout);
        Assert.Equal("CLI002", io.RootElement.GetProperty("diagnostics")[0].GetProperty("code").GetString());

        var (parseExit, parseStdout, _) = await CliTestRunner.RunAsync("collect", "--json");
        Assert.Equal(2, parseExit);
        JsonSchemaAssert.Matches("collect-v1", parseStdout);
    }

    [Fact]
    public async Task MissingPackageIsExitThree()
    {
        using var temp = new TempDirectory();
        var missing = Path.Combine(temp.Path, "missing.msl");
        var (exitCode, stdout, _) = await CliTestRunner.RunAsync("collect", missing, "--json");
        Assert.Equal(3, exitCode);
        JsonSchemaAssert.Matches("collect-v1", stdout);
    }
    [Fact]
    public async Task JsonEventsAreEmittedLiveBeforeTheStoreIsPublished()
    {
        using var temp = new TempDirectory();
        var packagePath = EvaluationCliFixture.FixturePath;
        var jobsRoot = Path.Combine(temp.Path, "jobs");
        var resultsPath = Path.Combine(temp.Path, "live.msr");
        var document = await EvaluationCliFixture.BuildRichStateAsync(packagePath, 1);
        await EvaluationCliFixture.WriteJobFolderAsync(jobsRoot, 1, 6, document);
        var observed = new List<(string Event, bool StoreExists)>();
        using var stdout = new StringWriter(CultureInfo.InvariantCulture);
        using var stderr = new TrackingWriter(line =>
        {
            if (!line.StartsWith("{\"schemaVersion\":1,\"event\":\"collect.", StringComparison.Ordinal))
            {
                return;
            }

            using var eventDocument = JsonDocument.Parse(line);
            observed.Add((
                eventDocument.RootElement.GetProperty("event").GetString()!,
                File.Exists(resultsPath)));
        });

        var exitCode = await new CliApplication().RunAsync(
            [
                "collect", packagePath, "--dir", jobsRoot, "--results", resultsPath,
                "--jobs", "1", "--json",
            ],
            stdout,
            stderr);

        Assert.Equal(0, exitCode);
        Assert.Contains(observed, static item => item.Event == "collect.started" && !item.StoreExists);
        Assert.Contains(observed, static item => item.Event == "collect.progress" && !item.StoreExists);
        Assert.Contains(observed, static item => item.Event == "collect.finished" && item.StoreExists);
        Assert.True(File.Exists(resultsPath));
        using var report = JsonDocument.Parse(stdout.ToString());
        Assert.Equal(1, report.RootElement.GetProperty("counts").GetProperty("collected").GetInt32());
    }

    private sealed class TrackingWriter(Action<string> onLine) : StringWriter(CultureInfo.InvariantCulture)
    {
        public override void WriteLine(string? value)
        {
            if (value is not null)
            {
                onLine(value);
            }

            base.WriteLine(value);
        }
    }

}
