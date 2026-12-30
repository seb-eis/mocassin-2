// SPDX-License-Identifier: MIT

using Mocassin.Core.Diagnostics;
using Mocassin.Core.Geometry;
using Mocassin.Core.Ids;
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
    public void ClusterPreviewReportsFilteredUnstableOutOfRangeAndUnresolvedStatuses()
    {
        var project = ProjectJson.Deserialize(
            File.ReadAllBytes(RepositoryPaths.Combine("samples", "ceria", "ceria.mocprj")));
        var cluster = project.Model.Clusters.Single();
        var service = new EnergyGeometryPreviewService();
        var baseline = service.TryPreviewOffsets(
            project.Model,
            cluster.CenterSiteId,
            cluster.OffsetVectors,
            out _);
        Assert.NotNull(baseline);
        var target = Assert.IsType<CellSiteId>(baseline.Points[0].SiteId);
        var environment = project.Model.UnstableEnvironments.Single(candidate =>
            candidate.SiteId == cluster.CenterSiteId);
        var filteredProject = project with
        {
            Model = project.Model with
            {
                UnstableEnvironments =
                [
                    environment with
                    {
                        Filters =
                        [
                            new InteractionFilter(
                                new LengthAngstrom(0d),
                                new LengthAngstrom(10d),
                                cluster.CenterSiteId,
                                target),
                        ],
                    },
                ],
            },
        };
        var filtered = service.TryPreviewOffsets(
            filteredProject.Model,
            cluster.CenterSiteId,
            cluster.OffsetVectors,
            out _);

        Assert.NotNull(filtered);
        Assert.Equal(ClusterGeometryPointStatus.Filtered, filtered.Points[0].Status);

        var stableCenter = project.Structure.Sites.First(static site => site.Stability == SiteStability.Stable);
        var unstableSite = project.Structure.Sites.First(static site => site.Stability == SiteStability.Unstable);
        var unstable = service.TryPreviewOffsets(
            project.Model,
            stableCenter.Id,
            [unstableSite.Fractional - stableCenter.Fractional],
            out _);
        Assert.NotNull(unstable);
        Assert.Equal(ClusterGeometryPointStatus.Unstable, unstable.Points[0].Status);

        var tightModel = project.Model with
        {
            StableEnvironment = (project.Model.StableEnvironment ?? StableEnvironment.Default) with
            {
                Cutoff = new LengthAngstrom(2.0),
            },
        };
        var stablePartner = project.Structure.Sites.First(site =>
            site.Stability == SiteStability.Stable && site.Id != stableCenter.Id);
        var outOfRange = service.TryPreviewOffsets(
            tightModel,
            stableCenter.Id,
            [stablePartner.Fractional - stableCenter.Fractional],
            out _);
        Assert.NotNull(outOfRange);
        Assert.Equal(ClusterGeometryPointStatus.OutOfRange, outOfRange.Points[0].Status);

        var unresolved = service.TryPreviewOffsets(
            project.Model,
            stableCenter.Id,
            [new Fractional3(double.NaN, 0d, 0d)],
            out _);
        Assert.NotNull(unresolved);
        Assert.Equal(ClusterGeometryPointStatus.Unresolved, unresolved.Points[0].Status);
    }

    [Fact]
    public void PeriodicImageOffsetsAreRawGeometryNotDuplicates()
    {
        var project = ProjectJson.Deserialize(
            File.ReadAllBytes(RepositoryPaths.Combine("samples", "ceria", "ceria.mocprj")));
        var center = project.Structure.Sites.Single(static site => site.Name == "Ce");
        var service = new EnergyGeometryPreviewService();

        var stick = service.TryPreviewOffsets(
            project.Model,
            center.Id,
            [new Fractional3(1, 0, 0), new Fractional3(-1, 0, 0)],
            out var stickDiagnostics);

        Assert.NotNull(stick);
        Assert.Equal(2, stick.Points.Length);
        Assert.All(stick.Points, static point => Assert.Equal(ClusterGeometryPointStatus.Resolved, point.Status));
        Assert.DoesNotContain(stickDiagnostics, static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

        var wide = project.Model with
        {
            StableEnvironment = (project.Model.StableEnvironment ?? StableEnvironment.Default) with
            {
                Cutoff = new LengthAngstrom(5.0),
            },
        };
        var diagonal = service.TryPreviewOffsets(
            wide,
            center.Id,
            [new Fractional3(-0.5, -0.5, 0), new Fractional3(0.5, 0.5, 0)],
            out var diagonalDiagnostics);

        Assert.NotNull(diagonal);
        Assert.Equal(2, diagonal.Points.Length);
        Assert.All(diagonal.Points, static point => Assert.Equal(ClusterGeometryPointStatus.Resolved, point.Status));
        Assert.DoesNotContain(diagonalDiagnostics, static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void LargePeriodicClusterOffsetsUseTheMinimumImageDistance()
    {
        var project = ProjectJson.Deserialize(
            File.ReadAllBytes(RepositoryPaths.Combine("samples", "ceria", "ceria.mocprj")));
        var center = project.Structure.Sites.Single(static site => site.Name == "Ce");
        var model = project.Model with
        {
            StableEnvironment = new StableEnvironment(new LengthAngstrom(1.0), []),
        };

        var preview = new EnergyGeometryPreviewService().TryPreviewOffsets(
            model,
            center.Id,
            [new Fractional3(4, 0, 0), new Fractional3(-4, 0, 0)],
            out var diagnostics);

        Assert.NotNull(preview);
        Assert.All(preview.Points, static point =>
        {
            Assert.Equal(ClusterGeometryPointStatus.Resolved, point.Status);
            Assert.NotNull(point.DistanceAngstrom);
            Assert.Equal(0.0, point.DistanceAngstrom!.Value, 9);
        });
        Assert.DoesNotContain(diagnostics, static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void GenuineRawDuplicateAndCentreEquivalentOffsetsAreRejected()
    {
        var project = ProjectJson.Deserialize(
            File.ReadAllBytes(RepositoryPaths.Combine("samples", "ceria", "ceria.mocprj")));
        var center = project.Structure.Sites.Single(static site => site.Name == "Ce");
        var service = new EnergyGeometryPreviewService();

        var duplicate = service.TryPreviewOffsets(
            project.Model,
            center.Id,
            [new Fractional3(0.25, 0.25, 0.25), new Fractional3(0.25, 0.25, 0.25)],
            out var duplicateDiagnostics);
        Assert.NotNull(duplicate);
        Assert.Equal(ClusterGeometryPointStatus.Duplicate, duplicate.Points[1].Status);
        Assert.Contains(duplicateDiagnostics, static diagnostic =>
            diagnostic.Code == EnergyDiagnosticCodes.DuplicateClusterOffset);

        var centreEquivalent = service.TryPreviewOffsets(
            project.Model,
            center.Id,
            [new Fractional3(0, 0, 0), new Fractional3(0.25, 0.25, 0.25)],
            out var centreDiagnostics);
        Assert.NotNull(centreEquivalent);
        Assert.Equal(ClusterGeometryPointStatus.CentreEquivalent, centreEquivalent.Points[0].Status);
        Assert.Contains(centreDiagnostics, static diagnostic =>
            diagnostic.Code == EnergyDiagnosticCodes.DuplicateClusterGeometry);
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
