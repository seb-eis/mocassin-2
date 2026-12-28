// SPDX-License-Identifier: MIT

using Mocassin.Results.Collection;
using Mocassin.Results.Collection.Internal;
using Mocassin.Results.Tests.Packages.TestSupport;

namespace Mocassin.Results.Tests.Collection;

/// <summary>
/// Verifies ADR 0019 shard resolution, solver.json parsing, and hard-crash summary parsing.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class CollectorLayoutTests
{
    [Theory]
    [InlineData(999, 1000, "0000-0999", "0999")]
    [InlineData(1000, 1000, "1000-1999", "1000")]
    [InlineData(1001, 1000, "1000-1999", "1001")]
    [InlineData(1500, 1500, "1000-1999", "1500")]
    [InlineData(1, 10000, "00000-00999", "00001")]
    [InlineData(10000, 10000, "10000-10999", "10000")]
    public void ShardNamesFollowAdr0019BucketsAndWidth(
        int jobId,
        int maxJobId,
        string shardName,
        string prefix)
    {
        Assert.Equal(shardName, JobFolderLayout.ShardName(jobId, maxJobId));
        Assert.Equal(prefix, JobFolderLayout.JobPrefix(jobId, maxJobId));
    }

    [Fact]
    public void ResolvesShardAndExplicitFormsAndRejectsAmbiguityAndLegacyOnly()
    {
        using var temp = new TemporaryDirectory();
        var shardDirectory = Path.Combine(temp.Path, "0000-0999");
        Directory.CreateDirectory(shardDirectory);
        File.WriteAllText(Path.Combine(shardDirectory, "0001-run.mcs"), "x");
        var shard = JobFolderLayout.Resolve(temp.Path, 1, 6, out var shardError);
        Assert.Null(shardError);
        Assert.NotNull(shard);
        Assert.Equal(shardDirectory, shard!.Directory);
        Assert.Equal("0001", shard.Prefix);

        File.WriteAllText(Path.Combine(temp.Path, "0002-solver.json"), "{}");
        var direct = JobFolderLayout.Resolve(temp.Path, 2, 6, out var directError);
        Assert.Null(directError);
        Assert.NotNull(direct);
        Assert.Equal(temp.Path, direct!.Directory);

        File.WriteAllText(Path.Combine(temp.Path, "0003-stdout.log"), "x");
        File.WriteAllText(Path.Combine(shardDirectory, "0003-solver.json"), "{}");
        var ambiguous = JobFolderLayout.Resolve(temp.Path, 3, 6, out var ambiguity);
        Assert.Null(ambiguous);
        Assert.Contains("both", ambiguity, StringComparison.OrdinalIgnoreCase);

        Directory.CreateDirectory(Path.Combine(temp.Path, "Job00004"));
        Assert.Null(JobFolderLayout.Resolve(temp.Path, 4, 6, out var missingError));
        Assert.Null(missingError);
        Assert.True(JobFolderLayout.HasLegacyFolder(temp.Path, 4));
        Assert.False(JobFolderLayout.HasLegacyFolder(temp.Path, 5));
    }

    [Fact]
    public void SolverSummaryAcceptsValidDocumentAndIgnoresUnknownFields()
    {
        using var temp = new TemporaryDirectory();
        var path = Path.Combine(temp.Path, "0001-solver.json");
        File.WriteAllText(path, """
            {
              "format": "mocassin.solver",
              "formatVersion": 1,
              "jobId": 1,
              "exitCode": 0,
              "abortReason": "completed",
              "wallTimeS": 1.5,
              "simulatedTimeS": 0.25,
              "state": { "run": "0001-run.mcs", "prerun": "0001-prerun.mcs" },
              "seedHash": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
              "createdUtc": "2026-11-15T12:00:00Z",
              "unknown": { "ignored": true }
            }
            """);
        var result = SolverSummaryReader.Read(path, 1, "0001");
        Assert.True(result.IsSuccess);
        var summary = result.Summary!;
        Assert.Equal(1, summary.JobId);
        Assert.Equal(0, summary.ExitCode);
        Assert.Equal("completed", summary.AbortReason);
        Assert.Equal("0001-run.mcs", summary.RunStatePath);
        Assert.Equal("0001-prerun.mcs", summary.PreRunStatePath);
    }

    [Fact]
    public void SolverSummaryRejectsInvalidDocuments()
    {
        using var temp = new TemporaryDirectory();
        var baseline = """
            {
              "format": "mocassin.solver",
              "formatVersion": 1,
              "jobId": 1,
              "exitCode": 0,
              "abortReason": "completed",
              "wallTimeS": 1.5,
              "simulatedTimeS": 0.25,
              "state": { "run": "0001-run.mcs", "prerun": null },
              "seedHash": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
              "createdUtc": "2026-11-15T12:00:00Z"
            }
            """;
        var cases = new[]
        {
            baseline.Replace("\"mocassin.solver\"", "\"other\""),
            baseline.Replace("\"formatVersion\": 1", "\"formatVersion\": 2"),
            baseline.Replace("\"jobId\": 1", "\"jobId\": 2"),
            baseline.Replace("\"exitCode\": 0", "\"exitCode\": \"0\""),
            baseline.Replace("\"abortReason\": \"completed\"", "\"abortReason\": \"unknown\""),
            baseline.Replace("\"wallTimeS\": 1.5", "\"wallTimeS\": -1"),
            baseline.Replace("\"simulatedTimeS\": 0.25", "\"simulatedTimeS\": -1"),
            baseline.Replace("\"createdUtc\": \"2026-11-15T12:00:00Z\"", "\"createdUtc\": \"not-a-date\""),
            baseline.Replace("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "ABCDEF"),
            baseline.Replace("\"0001-run.mcs\"", "\"../0001-run.mcs\""),
            baseline.Replace("\"0001-run.mcs\"", "\"0001-run.mcs/bad\""),
            baseline.Replace("\"0001-run.mcs\"", "\"0002-run.mcs\""),
            baseline.Replace("\"prerun\": null", "\"prerun\": \"/abs/0001-prerun.mcs\""),
            baseline.Replace("\"seedHash\": \"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\",", ""),
            baseline.Replace("\"state\": { \"run\": \"0001-run.mcs\", \"prerun\": null },", ""),
            baseline.Replace("]", "]"),
        };
        for (var index = 0; index < cases.Length - 1; index++)
        {
            var path = Path.Combine(temp.Path, $"case-{index}.json");
            File.WriteAllText(path, cases[index]);
            var result = SolverSummaryReader.Read(path, 1, "0001");
            Assert.False(result.IsSuccess, $"case {index} should fail");
        }

        var missing = SolverSummaryReader.Read(Path.Combine(temp.Path, "missing.json"), 1, "0001");
        Assert.False(missing.IsSuccess);
    }

    [Fact]
    public void LastFinalSummaryUsesLastMatchingLine()
    {
        var text = """
            boot
            Final => Summary : ERR_CODE=7 ABORT_REASON=error
            later
            Final => Summary : ERR_CODE=10 ABORT_REASON=error
            """;
        var (exitCode, abortReason) = SolverSummaryReader.ParseLastFinalSummary(text);
        Assert.Equal(10, exitCode);
        Assert.Equal("error", abortReason);
        Assert.Equal((null, null), SolverSummaryReader.ParseLastFinalSummary("no summary line"));
    }
}
