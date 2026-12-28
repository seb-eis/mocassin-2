// SPDX-License-Identifier: MIT

using System.Text.Json;
using Mocassin.Cli.Evaluate;
using Mocassin.Cli.Tests.CommandLine;
using Mocassin.Cli.Tests.TestSupport;

namespace Mocassin.Cli.Tests.Evaluate;

[Trait("Tier", "PR-fast")]
public sealed class EvaluateCommandTests
{
    [Fact]
    public async Task FailureOrderPartialAndAllFailOutputBehaviorIsDeterministic()
    {
        using var temp = new TempDirectory();
        var packagePath = EvaluationCliFixture.FixturePath;
        var resultsPath = Path.Combine(temp.Path, "results.msr");
        await EvaluationCliFixture.CreateMultiStateStoreAsync(packagePath, resultsPath, [1, 3]);
        var baseArgs = new[]
        {
            "evaluate", packagePath, "--results", resultsPath, "--query", "lattice-meta", "--jobs", "1-3",
        };

        var (partialExit, partialStdout, partialStderr) = await CliTestRunner.RunAsync(
            [.. baseArgs, "--format", "json"]);
        Assert.Equal(5, partialExit);
        JsonSchemaAssert.Matches("evaluation-v1", partialStdout);
        using var partial = JsonDocument.Parse(partialStdout);
        Assert.Equal(5, partial.RootElement.GetProperty("exitCode").GetInt32());
        Assert.Equal(
            [1, 3],
            partial.RootElement.GetProperty("rows").EnumerateArray()
                .Select(static row => row.GetProperty("jobId").GetInt32()).Distinct());
        var diagnostic = partial.RootElement.GetProperty("diagnostics").EnumerateArray().Single();
        Assert.Equal("RES010", diagnostic.GetProperty("code").GetString());
        Assert.Contains("Job 2", diagnostic.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Contains("RES010", partialStderr, StringComparison.Ordinal);

        var partialFile = Path.Combine(temp.Path, "partial.json");
        await File.WriteAllTextAsync(partialFile, "old");
        var (fileExit, fileStdout, _) = await CliTestRunner.RunAsync(
            [.. baseArgs, "--format", "json", "-o", partialFile]);
        Assert.Equal(5, fileExit);
        Assert.Equal(string.Empty, fileStdout);
        JsonSchemaAssert.Matches("evaluation-v1", await File.ReadAllTextAsync(partialFile));

        var allFailFile = Path.Combine(temp.Path, "all-fail.json");
        await File.WriteAllTextAsync(allFailFile, "keep");
        var (allFailExit, allFailStdout, _) = await CliTestRunner.RunAsync(
            "evaluate", packagePath, "--results", resultsPath, "--query", "lattice-meta", "--jobs", "6",
            "--format", "json", "-o", allFailFile);
        Assert.Equal(1, allFailExit);
        Assert.Equal(string.Empty, allFailStdout);
        Assert.Equal("keep", await File.ReadAllTextAsync(allFailFile));
        Assert.Empty(Directory.EnumerateFiles(temp.Path, "*.tmp-*"));

        var (allFailStdoutExit, allFailStdoutText, _) = await CliTestRunner.RunAsync(
            "evaluate", packagePath, "--results", resultsPath, "--query", "lattice-meta", "--jobs", "6",
            "--format", "json");
        Assert.Equal(1, allFailStdoutExit);
        JsonSchemaAssert.Matches("evaluation-v1", allFailStdoutText);
        using var allFailReport = JsonDocument.Parse(allFailStdoutText);
        Assert.Empty(allFailReport.RootElement.GetProperty("rows").EnumerateArray());
        Assert.Single(allFailReport.RootElement.GetProperty("diagnostics").EnumerateArray());

        var successFile = Path.Combine(temp.Path, "success.csv");
        var (successExit, successStdout, successStderr) = await CliTestRunner.RunAsync(
            "evaluate", packagePath, "--results", resultsPath, "--query", "lattice-meta", "--jobs", "1",
            "--format", "csv", "-o", successFile);
        Assert.Equal(0, successExit);
        Assert.Equal(string.Empty, successStdout);
        Assert.Equal(string.Empty, successStderr);
        var csv = await File.ReadAllLinesAsync(successFile);
        Assert.Equal("# format=mocassin.evaluation.csv", csv[0]);
        Assert.StartsWith("job,collection,config,particle,", csv[5], StringComparison.Ordinal);
        Assert.True(csv.Length > 6);
    }

    [Fact]
    public async Task UsageIoAndBindingFailuresReturnDocumentedExitsWithoutData()
    {
        using var temp = new TempDirectory();
        var packagePath = EvaluationCliFixture.FixturePath;
        var resultsPath = Path.Combine(temp.Path, "results.msr");
        await EvaluationCliFixture.CreateStateStoreAsync(packagePath, resultsPath, 1);
        var valid = new[] { "evaluate", packagePath, "--results", resultsPath, "--query", "lattice-meta", "--jobs", "1" };

        foreach (var bad in new[]
                 {
                     new[] { "evaluate", packagePath, "--results", resultsPath, "--query", "bogus" },
                     new[] { "evaluate", packagePath, "--results", resultsPath, "--query", "lattice-meta", "--where", "temperature>abc" },
                     new[] { "evaluate", packagePath, "--results", resultsPath, "--query", "lattice-meta", "--where", "kind=kmc status=completed" },
                     new[] { "evaluate", packagePath, "--results", resultsPath, "--query", "lattice-meta", "--where", "   " },
                     new[] { "evaluate", packagePath, "--results", resultsPath, "--query", "lattice-meta", "--jobs", "0" },
                     new[] { "evaluate", packagePath, "--results", resultsPath, "--query", "lattice-meta", "--jobs", "99" },
                     new[] { "evaluate", packagePath, "--results", resultsPath, "--query", "lattice-meta", "--parallel", "0" },
                     new[] { "evaluate", packagePath, "--results", resultsPath, "--query", "lattice-meta", "--coordination-mode", "local" },
                     new[] { "evaluate", packagePath, "--results", resultsPath, "--query", "lattice-meta", "--temperature", "900" },
                     new[] { "evaluate", packagePath, "--results", resultsPath, "--query", "lattice-meta", "--format", "parquet" },
                     new[] { "evaluate", packagePath, "--results", resultsPath, "--query", "lattice-meta", "--format", "csv", "--json" },
                 })
        {
            var (exitCode, stdout, stderr) = await CliTestRunner.RunAsync(bad);
            Assert.Equal(2, exitCode);
            Assert.Equal(string.Empty, stdout);
            Assert.True(
                stderr.Contains("CLI001", StringComparison.Ordinal) ||
                stderr.Contains("CLI005", StringComparison.Ordinal),
                stderr);
        }

        var missingOutput = Path.Combine(temp.Path, "missing-dir", "out.json");
        var (outputExit, outputStdout, outputStderr) = await CliTestRunner.RunAsync(
            [.. valid, "--format", "json", "-o", missingOutput]);
        Assert.Equal(3, outputExit);
        Assert.Equal(string.Empty, outputStdout);
        Assert.Contains("CLI002", outputStderr, StringComparison.Ordinal);
        Assert.False(File.Exists(missingOutput));

        var (missingPackageExit, missingPackageStdout, missingPackageStderr) = await CliTestRunner.RunAsync(
            "evaluate", Path.Combine(temp.Path, "missing.msl"), "--query", "lattice-meta");
        Assert.Equal(3, missingPackageExit);
        Assert.Equal(string.Empty, missingPackageStdout);
        Assert.Contains("CLI002", missingPackageStderr, StringComparison.Ordinal);

        var (missingResultsExit, _, missingResultsStderr) = await CliTestRunner.RunAsync(
            "evaluate", packagePath, "--results", Path.Combine(temp.Path, "missing.msr"), "--query", "lattice-meta");
        Assert.Equal(3, missingResultsExit);
        Assert.Contains("CLI002", missingResultsStderr, StringComparison.Ordinal);

        var bindPath = Path.Combine(temp.Path, "wrong-binding.msr");
        await EvaluationCliFixture.CreateStoreAsync(bindPath, new string('0', 64), rows: []);
        var (bindExit, bindStdout, bindStderr) = await CliTestRunner.RunAsync(
            "evaluate", packagePath, "--results", bindPath, "--query", "lattice-meta", "--jobs", "1");
        Assert.Equal(1, bindExit);
        Assert.Equal(string.Empty, bindStdout);
        Assert.Contains("RES006", bindStderr, StringComparison.Ordinal);

        var (parquetExit, _, parquetStderr) = await CliTestRunner.RunAsync(
            "evaluate", packagePath, "--results", resultsPath, "--query", "lattice-meta", "--jobs", "1", "--format", "parquet");
        Assert.Equal(2, parquetExit);
        Assert.Contains("deferred", parquetStderr, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task WhereAndOptionsAreResolvedRecordedAndApplied()
    {
        using var temp = new TempDirectory();
        var packagePath = EvaluationCliFixture.FixturePath;
        var resultsPath = Path.Combine(temp.Path, "results.msr");
        await EvaluationCliFixture.CreateMultiStateStoreAsync(packagePath, resultsPath, [1, 3]);
        var (_, info, _) = await EvaluationCliFixture.ReadModelAndJobAsync(packagePath, 1);
        await EvaluationCliFixture.CreateMmcfeDatabaseAsync(temp.Path, 1, 6, info.TemperatureK);

        var (whereExit, whereJson, _) = await CliTestRunner.RunAsync(
            "evaluate", packagePath, "--results", resultsPath, "--dir", temp.Path,
            "--query", "ensemble-meta", "--jobs", "1-3",
            "--where", "collection=\"T773\" && config=\"x002\"",
            "--include-vacancies", "--yield-immobile", "--format", "json");
        Assert.Equal(0, whereExit);
        using var where = JsonDocument.Parse(whereJson);
        Assert.Equal("3", where.RootElement.GetProperty("parameters").GetProperty("jobs").GetString());
        Assert.Equal(
            [3],
            where.RootElement.GetProperty("parameters").GetProperty("jobIds").EnumerateArray()
                .Select(static item => item.GetInt32()));
        Assert.False(where.RootElement.GetProperty("parameters").GetProperty("skipVacancies").GetBoolean());
        Assert.True(where.RootElement.GetProperty("parameters").GetProperty("yieldImmobile").GetBoolean());
        Assert.Contains(
            where.RootElement.GetProperty("rows").EnumerateArray(),
            static row => row.GetProperty("vacancy").ValueKind == JsonValueKind.True);

        var (mmcfeExit, mmcfeJson, _) = await CliTestRunner.RunAsync(
            "evaluate", packagePath, "--results", resultsPath, "--dir", temp.Path,
            "--query", "mmcfe", "--jobs", "1", "--temperature", "1000", "--format", "json");
        Assert.Equal(0, mmcfeExit);
        using var mmcfe = JsonDocument.Parse(mmcfeJson);
        Assert.Equal(1000.0, mmcfe.RootElement.GetProperty("parameters").GetProperty("temperatureK").GetDouble());
        Assert.All(
            mmcfe.RootElement.GetProperty("rows").EnumerateArray(),
            static row => Assert.Equal(1000.0, row.GetProperty("temperatureK").GetDouble()));

        var (coordinationExit, coordinationJson, _) = await CliTestRunner.RunAsync(
            "evaluate", packagePath, "--results", resultsPath, "--dir", temp.Path,
            "--query", "coordination", "--jobs", "1",
            "--coordination-mode", "local", "--max-distance", "3.0", "--format", "json");
        Assert.Equal(0, coordinationExit);
        using var coordination = JsonDocument.Parse(coordinationJson);
        Assert.Equal("local", coordination.RootElement.GetProperty("parameters").GetProperty("coordinationMode").GetString());
        Assert.Equal(3.0, coordination.RootElement.GetProperty("parameters").GetProperty("maxDistanceAngstrom").GetDouble());
        Assert.All(
            coordination.RootElement.GetProperty("rows").EnumerateArray(),
            static row => Assert.Equal(JsonValueKind.Number, row.GetProperty("position").ValueKind));

        var (csvExit, csvStdout, csvStderr) = await CliTestRunner.RunAsync(
            "evaluate", packagePath, "--results", resultsPath,
            "--query", "lattice-meta", "--jobs", "1", "--format", "csv");
        Assert.Equal(0, csvExit);
        Assert.Equal(string.Empty, csvStderr);
        Assert.StartsWith("# format=mocassin.evaluation.csv", csvStdout, StringComparison.Ordinal);
    }
    [Theory]
    [InlineData("&& kind=kmc")]
    [InlineData("and kind=kmc")]
    [InlineData("kind=kmc &&")]
    [InlineData("kind=kmc and")]
    [InlineData("kind=kmc && && status=completed")]
    [InlineData("kind=kmc status=completed")]
    [InlineData("   ")]
    [InlineData("")]
    public void WhereGrammarRejectsMalformedConjunctionsAndWhitespace(string expression)
    {
        Assert.False(WhereExpression.TryParse(expression, out _, out var error));
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void WhereGrammarAcceptsExplicitConjunctionsAndOmittedFilter()
    {
        Assert.True(WhereExpression.TryParse(null, out var omitted, out _));
        Assert.NotNull(omitted);
        Assert.True(WhereExpression.TryParse("kind=kmc && status=completed", out var ampersand, out _));
        Assert.NotNull(ampersand);
        Assert.True(WhereExpression.TryParse("kind=kmc and status=completed", out var wordAnd, out _));
        Assert.NotNull(wordAnd);
    }

}
