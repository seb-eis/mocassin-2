// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.Packages.Energy;
using Mocassin.Symmetry.Energy;

namespace Mocassin.App.Tests.Editors.Energy;

/// <summary>
/// Cross-checks the advisory energy preview against the explicit Packages compile preview on the real sample.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class EnergyPreviewAcceptanceTests
{
    [Fact]
    public async Task CeriaAdvisoryAndCompiledEnergyCountsAgree()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var previewService = new EnergyPreviewService();
        var cost = previewService.TryCreatePreview(entry.Project.Model, 1, 1, 1, out var costDiagnostics);
        var pairs = previewService.TryCreatePairPreview(entry.Project.Model, 1, 1, 1, out var pairDiagnostics);
        var compiled = new EnergyCompilePreviewService().Create(entry.Project);

        Assert.NotNull(cost);
        Assert.NotNull(pairs);
        Assert.Empty(costDiagnostics.Where(static diagnostic => diagnostic.Severity == Core.Diagnostics.DiagnosticSeverity.Error));
        Assert.Empty(pairDiagnostics.Where(static diagnostic => diagnostic.Severity == Core.Diagnostics.DiagnosticSeverity.Error));
        Assert.Equal(cost.StableP1PositionCount, compiled.StablePositionCount);
        Assert.Equal(pairs.Value.Length, compiled.PairGeometryCount);
        Assert.Equal(
            cost.UniquePairInteractionCount,
            (long)compiled.PairTableCount);
        Assert.Equal(
            cost.ClusterCosts.IsDefault ? 0 : cost.ClusterCosts.Length,
            compiled.ClusterTableCount);
        Assert.Equal(
            cost.ClusterCosts.IsDefault ? 0 : cost.ClusterCosts.Sum(static cluster => cluster.UniquePermutationCount),
            (long)compiled.ClusterOccupationCount);
    }

    [Fact]
    public async Task BariumZirconateAdvisoryAndCompiledEnergyCountsAgree()
    {
        var entry = await ProjectFixtures.LoadAsync(
            "samples",
            "barium-zirconate",
            "barium-zirconate.mocprj");
        AssertEnergyCountsAgree(entry);
    }

    [Fact]
    public async Task EditedCeriaCutoffStillAgreesWithTheCompiler()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var stable = entry.Project.Model.StableEnvironment
            ?? Mocassin.Core.Model.Energy.StableEnvironment.Default;
        var edited = entry.Project with
        {
            Model = entry.Project.Model with
            {
                StableEnvironment = stable with { Cutoff = new Mocassin.Core.Units.LengthAngstrom(3.0) },
            },
        };
        AssertEnergyCountsAgree(edited);
    }

    private static void AssertEnergyCountsAgree(Mocassin.App.ViewModels.Projects.ProjectWorkspaceEntry entry) =>
        AssertEnergyCountsAgree(entry.Project);

    private static void AssertEnergyCountsAgree(Core.Project.Project project)
    {
        var previewService = new EnergyPreviewService();
        var cost = previewService.TryCreatePreview(project.Model, 1, 1, 1, out var costDiagnostics);
        var pairs = previewService.TryCreatePairPreview(project.Model, 1, 1, 1, out var pairDiagnostics);
        var compiled = new EnergyCompilePreviewService().Create(project);

        Assert.NotNull(cost);
        Assert.NotNull(pairs);
        Assert.Empty(costDiagnostics.Where(static diagnostic => diagnostic.Severity == Core.Diagnostics.DiagnosticSeverity.Error));
        Assert.Empty(pairDiagnostics.Where(static diagnostic => diagnostic.Severity == Core.Diagnostics.DiagnosticSeverity.Error));
        Assert.Equal(cost.StableP1PositionCount, compiled.StablePositionCount);
        Assert.Equal(pairs.Value.Length, compiled.PairGeometryCount);
        Assert.Equal(cost.UniquePairInteractionCount, (long)compiled.PairTableCount);
        Assert.Equal(
            cost.ClusterCosts.IsDefault ? 0 : cost.ClusterCosts.Length,
            compiled.ClusterTableCount);
        Assert.Equal(
            cost.ClusterCosts.IsDefault ? 0 : cost.ClusterCosts.Sum(static cluster => cluster.UniquePermutationCount),
            (long)compiled.ClusterOccupationCount);
    }

}
