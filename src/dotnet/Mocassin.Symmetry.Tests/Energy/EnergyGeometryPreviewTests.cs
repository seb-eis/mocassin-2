// SPDX-License-Identifier: MIT

using Mocassin.Core.Diagnostics;
using Mocassin.Core.Model.Energy;
using Mocassin.Core.Model.Structure;
using Mocassin.Core.Project;
using Mocassin.Core.Units;
using Mocassin.Symmetry.Energy;

namespace Mocassin.Symmetry.Tests.Energy;

/// <summary>
/// Pins the unfiltered environment-shell preview over the shared geometry context.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class EnergyGeometryPreviewTests
{
    [Fact]
    public void CeriaOxygenShellMatchesThePairPreviewEquivalentImages()
    {
        var project = ProjectJson.Deserialize(
            File.ReadAllBytes(RepositoryPaths.Combine("samples", "ceria", "ceria.mocprj")));
        var oxygen = project.Structure.Sites.Single(site => site.Name == "O");

        var shell = new EnergyGeometryPreviewService().TryCreateShell(
            project.Model,
            oxygen.Id,
            out var diagnostics);

        Assert.NotNull(shell);
        Assert.DoesNotContain(diagnostics, static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        Assert.NotEmpty(shell.CenterPs);
        Assert.NotEmpty(shell.Points);
        var sites = project.Structure.Sites.ToDictionary(static site => site.Id);
        Assert.All(shell.Points, point => Assert.Equal(SiteStability.Stable, sites[point.SiteId].Stability));

        var pairs = new EnergyPreviewService().TryCreatePairPreview(project.Model, 1, 1, 1, out _);
        Assert.NotNull(pairs);
        var expectedImages = pairs.Value
            .Where(pair => pair.SiteAId == oxygen.Id)
            .Sum(static pair => (long)Math.Max(1, pair.EquivalentImages.IsDefault ? 0 : pair.EquivalentImages.Length));
        Assert.Equal(expectedImages, shell.Points.Length);
    }

    [Fact]
    public void ShellMarksTheMatchingStagedFilterIndex()
    {
        var project = ProjectJson.Deserialize(
            File.ReadAllBytes(RepositoryPaths.Combine("samples", "ceria", "ceria.mocprj")));
        var center = project.Structure.Sites.First(site => site.Stability == SiteStability.Stable);
        var first = new EnergyGeometryPreviewService().TryCreateShell(
            project.Model,
            center.Id,
            out _);
        Assert.NotNull(first);
        Assert.NotEmpty(first.Points);
        var partner = first.Points[0].SiteId;
        var filter = new InteractionFilter(
            new LengthAngstrom(0d),
            new LengthAngstrom(10d),
            center.Id,
            partner);
        var model = project.Model with
        {
            StableEnvironment = (project.Model.StableEnvironment ?? StableEnvironment.Default) with
            {
                Filters = [filter],
            },
        };

        var shell = new EnergyGeometryPreviewService().TryCreateShell(model, center.Id, out _);

        Assert.NotNull(shell);
        Assert.All(
            shell.Points.Where(point => point.SiteId == partner),
            point => Assert.Contains(0, point.FilterIndices));
    }


    [Fact]
    public void CeriaClusterPreviewResolvesEveryAuthoredOffset()
    {
        var project = ProjectJson.Deserialize(
            File.ReadAllBytes(RepositoryPaths.Combine("samples", "ceria", "ceria.mocprj")));
        var cluster = project.Model.Clusters.Single();

        var preview = new EnergyGeometryPreviewService().TryPreviewCluster(
            project.Model,
            cluster.Id,
            out var diagnostics);

        Assert.NotNull(preview);
        Assert.Empty(diagnostics.Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        Assert.Equal(cluster.CenterSiteId, preview.CenterSiteId);
        Assert.Equal(cluster.OffsetVectors.Length, preview.Points.Length);
        Assert.All(preview.Points, static point =>
        {
            Assert.Equal(ClusterGeometryPointStatus.Resolved, point.Status);
            Assert.NotNull(point.SiteId);
            Assert.NotNull(point.DistanceAngstrom);
            Assert.NotNull(point.Cartesian);
        });
    }

    [Fact]
    public void ClusterPreviewMarksDuplicateAndCentreEquivalentOffsets()
    {
        var project = ProjectJson.Deserialize(
            File.ReadAllBytes(RepositoryPaths.Combine("samples", "ceria", "ceria.mocprj")));
        var center = project.Structure.Sites.First(static site => site.Stability == SiteStability.Stable);

        var preview = new EnergyGeometryPreviewService().TryPreviewOffsets(
            project.Model,
            center.Id,
            [default, default],
            out var diagnostics);

        Assert.NotNull(preview);
        Assert.Contains(preview.Points, static point => point.Status == ClusterGeometryPointStatus.CentreEquivalent);
        Assert.Contains(preview.Points, static point => point.Status == ClusterGeometryPointStatus.Duplicate);
        Assert.Contains(diagnostics, static diagnostic => diagnostic.Code == EnergyDiagnosticCodes.DuplicateClusterOffset);
        Assert.Contains(diagnostics, static diagnostic => diagnostic.Code == EnergyDiagnosticCodes.DuplicateClusterGeometry);
    }

    [Fact]
    public void UnknownCentreReturnsDiagnostics()
    {
        var project = ProjectJson.Deserialize(
            File.ReadAllBytes(RepositoryPaths.Combine("samples", "ceria", "ceria.mocprj")));

        var shell = new EnergyGeometryPreviewService().TryCreateShell(
            project.Model,
            Mocassin.Core.Ids.CellSiteId.Create(Guid.NewGuid()),
            out var diagnostics);

        Assert.Null(shell);
        Assert.NotEmpty(diagnostics);
    }
}
