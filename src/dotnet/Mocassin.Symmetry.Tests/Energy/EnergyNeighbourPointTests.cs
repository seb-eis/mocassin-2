// SPDX-License-Identifier: MIT

using Mocassin.Core.Geometry;
using Mocassin.Core.Project;
using Mocassin.Symmetry.Energy;

namespace Mocassin.Symmetry.Tests.Energy;

/// <summary>
/// Additive energy-neighbour offset/cartesian metadata on radial shell points.
/// </summary>
[Trait("Tier", "PR-medium")]
public sealed class EnergyNeighbourPointTests
{
    [Fact]
    public void EnergyNeighbourPointOffsetAndCartesianMatchShell()
    {
        var project = ProjectJson.Deserialize(
            File.ReadAllBytes(RepositoryPaths.Combine("samples", "ceria", "ceria.mocprj")));
        var site = project.Structure.Sites.Single(candidate => candidate.Name == "O");
        var service = new EnergyGeometryPreviewService();

        var shell = service.TryCreateShell(project.Model, site.Id, out var diagnostics);

        Assert.NotNull(shell);
        Assert.Empty(diagnostics.Where(diagnostic => diagnostic.Severity == Mocassin.Core.Diagnostics.DiagnosticSeverity.Error));
        Assert.NotEmpty(shell!.Points);
        Assert.True(EnergyGeometryContext.TryCreate(project.Model, null, out var context, out _));
        Assert.NotNull(context);
        foreach (var point in shell.Points)
        {
            Assert.True(point.Offset.P >= 0);
            Assert.True(point.Cartesian.IsFinite);
            var basePosition = context!.Encoder.Positions[point.PartnerP];
            var expectedFractional = new Fractional3(
                basePosition.A + point.Offset.A,
                basePosition.B + point.Offset.B,
                basePosition.C + point.Offset.C);
            var expectedCartesian = context.Cell.ToCartesian(expectedFractional);
            Assert.Equal(expectedCartesian.X, point.Cartesian.X, 6);
            Assert.Equal(expectedCartesian.Y, point.Cartesian.Y, 6);
            Assert.Equal(expectedCartesian.Z, point.Cartesian.Z, 6);
            var centerCartesian = context.Cell.ToCartesian(context.Encoder.Positions[point.CenterP]);
            var delta = point.Cartesian - centerCartesian;
            Assert.Equal(point.DistanceAngstrom, delta.Length, 6);
            Assert.Contains(point.CenterP, shell.CenterPs);
        }
    }
}
