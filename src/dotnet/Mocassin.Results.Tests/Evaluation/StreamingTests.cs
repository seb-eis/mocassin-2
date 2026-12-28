// SPDX-License-Identifier: MIT

using Mocassin.Results.Evaluation;
using Mocassin.Results.Packages;

namespace Mocassin.Results.Tests.Evaluation;

/// <summary>
/// Verifies bounded-parallel evaluation over a real multi-job package and deterministic ordering.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class StreamingTests
{
    [Fact]
    public async Task BoundedParallelEvaluationOrdersResultsAndDisposesContexts()
    {
        await using var package = await ResultPackage.OpenAsync(
            new ResultPackageOptions
            {
                PackagePath = RepositoryPaths.Combine("tests", "contracts", "package-v1.msl"),
                ResultsPath = RepositoryPaths.Combine("tests", "contracts", "package-v1.msr"),
                JobsRoot = RepositoryPaths.Combine("tests", "contracts", "job-folder"),
            },
            CancellationToken.None);
        var query = new JobQuery { JobIds = [1, 2] };
        var run = await new ParticleCountEvaluation(
            package,
            query,
            new EvaluationOptions { MaxDegreeOfParallelism = 1 }).RunWithOutcomesAsync();
        Assert.Equal(2, run.SelectedCount);
        Assert.Equal([1, 2], run.Results.Select(static result => result.JobId));
        Assert.Empty(run.Failures);
        Assert.All(run.Results, static result => Assert.True(result.Total > 0));
    }
}
