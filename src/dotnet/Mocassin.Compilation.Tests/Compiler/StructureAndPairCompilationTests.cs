// SPDX-License-Identifier: MIT

using Mocassin.Compilation.Structure;

namespace Mocassin.Compilation.Tests.Compiler;

/// <summary>
/// Covers the compiled structure, environments, and pair tables against real sample projects.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class StructureAndPairCompilationTests
{
    [Theory]
    [InlineData("samples/ceria/ceria.mocprj")]
    [InlineData("samples/barium-zirconate/barium-zirconate.mocprj")]
    [InlineData("samples/lattice/bzo-doping.mocprj")]
    public async Task StructureAndPairsCompileForRealSamples(string sample)
    {
        var project = await StageTestSupport.LoadProjectAsync(sample);

        var (context, diagnostics) = StageTestSupport.Run(project, StageTestSupport.StructureAndPairStages());

        Assert.Empty(diagnostics.Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        var structure = Assert.IsType<CompiledStructureModel>(context.Structure);
        var energy = Assert.IsType<Mocassin.Compilation.Energy.CompiledEnergyModel>(context.Energy);
        Assert.Equal(context.Encoder!.PositionCount, structure.PositionCount);
        Assert.Equal(project.Structure.Sites.Length, structure.SiteCount);
        Assert.Equal(1 + project.Structure.Sites.Count(static site => site.Stability == Core.Model.Structure.SiteStability.Unstable), structure.EnvironmentCount);
        Assert.Equal(project.Particles.Length + 1, context.Particles!.Count);
        Assert.Equal(Core.Ids.ParticleId.Void, context.Particles.Particles[0].Id);
        Assert.All(structure.Positions, position =>
        {
            Assert.InRange(position.EnvironmentIndex, 0, structure.EnvironmentCount - 1);
            Assert.All(position.PairLinks, link =>
            {
                Assert.InRange(link.PairTableIndex, 0, energy.PairTableCount - 1);
                Assert.InRange(link.TargetP, 0, structure.PositionCount - 1);
            });
        });
    }

    [Fact]
    public async Task ParticleIndicesPlaceVoidFirstAndAuthoredParticlesAscending()
    {
        var project = await StageTestSupport.LoadProjectAsync("samples/ceria/ceria.mocprj");

        var (context, diagnostics) = StageTestSupport.Run(project, StageTestSupport.StructureAndPairStages());

        Assert.Empty(diagnostics.Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        var table = Assert.IsType<CompiledParticleTable>(context.Particles);
        Assert.Equal(Core.Ids.ParticleId.Void, table.Particles[0].Id);
        var authored = project.Particles.OrderBy(static particle => particle.Id.Value).ToArray();
        for (var index = 0; index < authored.Length; index++)
        {
            Assert.Equal(index + 1, table.IndexById[authored[index].Id]);
            Assert.Equal(authored[index].Symbol, table.Particles[index + 1].Symbol);
        }
    }

    [Fact]
    public async Task CeriaReferenceSiteReductionSharesOneStableCeOPairTableAcrossP1Copies()
    {
        var project = await StageTestSupport.LoadProjectAsync("samples/ceria/ceria.mocprj");

        var (context, diagnostics) = StageTestSupport.Run(project, StageTestSupport.StructureAndPairStages());

        Assert.Empty(diagnostics.Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        var structure = Assert.IsType<CompiledStructureModel>(context.Structure);
        var energy = Assert.IsType<Mocassin.Compilation.Energy.CompiledEnergyModel>(context.Energy);
        Assert.Equal(2, energy.PairTables.Length);

        var stable = energy.PairGeometries
            .Where(geometry => structure.Sites[geometry.CenterSiteIndex].Stability == Core.Model.Structure.SiteStability.Stable)
            .ToArray();
        var unstable = energy.PairGeometries
            .Where(geometry => structure.Sites[geometry.CenterSiteIndex].Stability == Core.Model.Structure.SiteStability.Unstable)
            .ToArray();
        Assert.Equal(12, stable.Length);
        Assert.Equal(12, stable.Select(static geometry => geometry.CenterP).Distinct().Count());
        Assert.Single(stable.Select(static geometry => geometry.EnergyId).Distinct(StringComparer.Ordinal));
        Assert.Single(stable.Select(static geometry => geometry.PairTableIndex).Distinct());
        Assert.Contains(
            stable,
            geometry => geometry.CenterSiteId == project.Structure.Sites.Single(site => site.Name == "Ce").Id &&
                        geometry.PartnerSiteId == project.Structure.Sites.Single(site => site.Name == "O").Id);
        Assert.Contains(
            stable,
            geometry => geometry.CenterSiteId == project.Structure.Sites.Single(site => site.Name == "O").Id &&
                        geometry.PartnerSiteId == project.Structure.Sites.Single(site => site.Name == "Ce").Id);

        Assert.Equal(24, unstable.Length);
        Assert.Single(unstable.Select(static geometry => geometry.EnergyId).Distinct(StringComparer.Ordinal));
        Assert.Single(unstable.Select(static geometry => geometry.PairTableIndex).Distinct());

        var stableTable = energy.PairTables[stable[0].PairTableIndex];
        var unstableTable = energy.PairTables[unstable[0].PairTableIndex];
        var stablePositions = structure.Sites
            .Where(site => site.Stability == Core.Model.Structure.SiteStability.Stable)
            .SelectMany(site => site.PositionIndices)
            .ToHashSet();
        Assert.All(
            structure.Positions.Where(position => stablePositions.Contains(position.P)),
            position =>
            {
                Assert.NotEmpty(position.PairLinks);
                Assert.All(position.PairLinks, link => Assert.Equal(stableTable.Index, link.PairTableIndex));
            });
        Assert.All(
            structure.Positions.Where(position => !stablePositions.Contains(position.P)),
            position =>
            {
                Assert.NotEmpty(position.PairLinks);
                Assert.All(position.PairLinks, link => Assert.Equal(unstableTable.Index, link.PairTableIndex));
            });
    }

    [Fact]
    public async Task PairTablesAreSharedPerEnergyIdentityAndCanonical()
    {
        var project = await StageTestSupport.LoadProjectAsync("samples/ceria/ceria.mocprj");

        var (context, diagnostics) = StageTestSupport.Run(project, StageTestSupport.StructureAndPairStages());

        Assert.Empty(diagnostics.Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        var energy = Assert.IsType<Mocassin.Compilation.Energy.CompiledEnergyModel>(context.Energy);
        Assert.Equal(
            energy.PairGeometries.Select(static geometry => geometry.EnergyId).Distinct(StringComparer.Ordinal).Count(),
            energy.PairTables.Length);
        var ordered = energy.PairGeometries
            .OrderBy(static geometry => geometry.DistanceBucketFm)
            .ThenBy(static geometry => geometry.PartnerP)
            .ThenBy(static geometry => geometry.Offset.A)
            .ThenBy(static geometry => geometry.Offset.B)
            .ThenBy(static geometry => geometry.Offset.C)
            .ThenBy(static geometry => geometry.CenterSiteIndex)
            .ThenBy(static geometry => geometry.PartnerSiteIndex)
            .ThenBy(static geometry => geometry.CenterP)
            .ThenBy(static geometry => geometry.GeometryId, StringComparer.Ordinal);
        Assert.Equal(ordered.Select(static geometry => geometry.GeometryId), energy.PairGeometries.Select(static geometry => geometry.GeometryId));
        Assert.All(energy.PairTables, table =>
        {
            Assert.Equal(context.Particles!.Count * context.Particles.Count, table.Values.Length);
            Assert.All(table.Values, static value => Assert.Equal(0.0, value));
        });
    }
}

/// <summary>
/// Cross-checks the compiled pair tables against the Step 05 advisory preview.
/// </summary>
[Trait("Tier", "PR-medium")]
public sealed class PairPreviewCrossCheckTests
{
    [Theory]
    [InlineData("samples/ceria/ceria.mocprj")]
    [InlineData("samples/barium-zirconate/barium-zirconate.mocprj")]
    public async Task CompiledPairCountsMatchTheEnergyPreview(string sample)
    {
        var project = await StageTestSupport.LoadProjectAsync(sample);
        var preview = new Mocassin.Symmetry.Energy.EnergyPreviewService()
            .TryCreatePairPreview(project.Model, 1, 1, 1, out var previewDiagnostics);
        Assert.NotNull(preview);
        Assert.Empty(previewDiagnostics.Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));

        var (context, diagnostics) = StageTestSupport.Run(project, StageTestSupport.StructureAndPairStages());

        Assert.Empty(diagnostics.Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        var energy = Assert.IsType<Mocassin.Compilation.Energy.CompiledEnergyModel>(context.Energy);
        Assert.Equal(preview!.Value.Length, energy.PairGeometries.Length);
        Assert.Equal(
            preview.Value.Select(static pair => pair.EnergyId).Distinct(StringComparer.Ordinal).Count(),
            energy.PairTables.Length);
    }
}

/// <summary>
/// Covers canonical cluster tables and their bounded pre-check.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ClusterCompilationTests
{
    [Fact]
    public async Task CeriaClusterCompilesToSortedCanonicalOccupations()
    {
        var project = await StageTestSupport.LoadProjectAsync("samples/ceria/ceria.mocprj");

        var (context, diagnostics) = StageTestSupport.Run(project, StageTestSupport.ClusterStages());
        var preview = new Mocassin.Symmetry.Energy.EnergyPreviewService()
            .TryCreatePreview(project.Model, 1, 1, 1, out _);

        Assert.Empty(diagnostics.Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        var energy = Assert.IsType<Mocassin.Compilation.Energy.CompiledEnergyModel>(context.Energy);
        var table = Assert.Single(energy.ClusterTables);
        Assert.NotEmpty(table.Occupations);
        Assert.Equal(
            preview!.ClusterCosts.Single().UniquePermutationCount,
            table.OccupationCount);
        Assert.Equal(
            table.Occupations.Select(static occupation => occupation.CanonicalCode).Order(),
            table.Occupations.Select(static occupation => occupation.CanonicalCode));
        Assert.All(table.Energies, static value => Assert.Equal(0.0, value));
        Assert.All(table.Occupations, occupation =>
        {
            Assert.Equal(Mocassin.Symmetry.Reduction.ClusterReduction.EncodeOccupation(occupation.CanonicalTuple), occupation.CanonicalCode);
            Assert.NotEmpty(occupation.Expansions);
        });
        Assert.All(
            context.Structure!.Sites[table.CenterSiteIndex].PositionIndices,
            p => Assert.Contains(
                context.Structure.Positions[p].ClusterLinks,
                link => link.ClusterTableIndex == table.Index && link.SiteSlot == 0));
    }


    [Fact]
    public async Task RawPeriodicImageClusterCompiles()
    {
        var project = await StageTestSupport.LoadProjectAsync("samples/ceria/ceria.mocprj");
        var center = project.Structure.Sites.Single(static site => site.Name == "Ce");
        var cluster = new Mocassin.Core.Model.Energy.Cluster(
            Mocassin.Core.Ids.ClusterId.New(),
            "Raw periodic image",
            center.Id,
            [
                new Mocassin.Core.Geometry.Fractional3(1, 0, 0),
                new Mocassin.Core.Geometry.Fractional3(-1, 0, 0),
            ]);
        var modified = project with
        {
            Model = project.Model with { Clusters = [.. project.Model.Clusters, cluster] },
        };

        var (context, diagnostics) = StageTestSupport.Run(modified, StageTestSupport.ClusterStages());

        Assert.Empty(diagnostics.Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        Assert.Contains(context.Energy!.ClusterTables, table => table.ClusterId == cluster.Id);
    }

    [Fact]
    public async Task CeriaClusterPreviewPositionsMatchCompiledGeometry()
    {
        var project = await StageTestSupport.LoadProjectAsync("samples/ceria/ceria.mocprj");
        var (context, diagnostics) = StageTestSupport.Run(project, StageTestSupport.ClusterStages());
        Assert.Empty(diagnostics.Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        var table = Assert.Single(context.Energy!.ClusterTables);
        var preview = new Mocassin.Symmetry.Energy.EnergyGeometryPreviewService()
            .TryPreviewCluster(project.Model, table.ClusterId, out _);

        Assert.NotNull(preview);
        Assert.Equal(table.CenterP, preview.CenterP);
        Assert.Equal(table.SitePIndices.Length, preview.Points.Length + 1);
        for (var index = 0; index < preview.Points.Length; index++)
        {
            Assert.Equal(table.SitePIndices[index + 1], preview.Points[index].P);
        }
    }

    [Fact]
    public async Task ClusterTupleLimitFailsWithCmp006()
    {
        var project = await StageTestSupport.LoadProjectAsync("samples/ceria/ceria.mocprj");

        var (_, diagnostics) = StageTestSupport.Run(
            project,
            new CompilationOptions { MaxClusterTupleCount = 0 },
            StageTestSupport.ClusterStages());

        Assert.Contains(diagnostics, static diagnostic => diagnostic.Code == "CMP006");
        Assert.Contains(diagnostics, static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }
}

/// <summary>
/// Covers compiled pair geometry offsets for multi-image and multi-shell P4mm pair sampling.
/// </summary>
[Trait("Tier", "PR-medium")]
public sealed class PairGeometryRepresentativeOffsetTests
{
    [Fact]
    public async Task P4mmMultiImageCompiledOffsetsMatchSampledShellRepresentatives()
    {
        var loaded = await StageTestSupport.LoadProjectAsync("tests/contracts/project-chiral-p4mm.mocprj");
        var project = loaded with
        {
            Model = loaded.Model with
            {
                StableEnvironment = loaded.Model.StableEnvironment! with
                {
                    Cutoff = new Mocassin.Core.Units.LengthAngstrom(9.0),
                },
            },
        };
        var previews = new Mocassin.Symmetry.Energy.EnergyPreviewService()
            .TryCreatePairPreview(project.Model, 1, 1, 1, out var previewDiagnostics);
        Assert.NotNull(previews);
        Assert.Empty(previewDiagnostics.Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        var previewArray = previews.GetValueOrDefault();
        Assert.Contains(previewArray, static preview => preview.EquivalentImages.Length > 1);
        Assert.Contains(
            previewArray.GroupBy(static preview => (preview.SiteAId, preview.SiteBId, preview.PartnerP)),
            static group => group.Count() > 1);

        var first = new ModelCompiler().Compile(project);
        var second = new ModelCompiler().Compile(project);
        Assert.True(first.IsSuccess, string.Join(Environment.NewLine, first.Diagnostics.Select(static item => item.ToString())));
        Assert.True(second.IsSuccess, string.Join(Environment.NewLine, second.Diagnostics.Select(static item => item.ToString())));
        Assert.Equal(
            first.Model!.Energy.PairGeometries.Select(static geometry => geometry.ToString()),
            second.Model!.Energy.PairGeometries.Select(static geometry => geometry.ToString()));
        Assert.Equal(first.Model.ModelSignature, second.Model.ModelSignature);

        var previewByGeometryId = previewArray.ToDictionary(static preview => preview.GeometryId, StringComparer.Ordinal);
        var geometries = first.Model.Energy.PairGeometries;
        Assert.Equal(previewArray.Length, geometries.Length);
        Assert.All(geometries, geometry =>
        {
            Assert.True(previewByGeometryId.TryGetValue(geometry.GeometryId, out var preview));
            var representative = preview!.EquivalentImages.IsDefaultOrEmpty
                ? new Mocassin.Core.Geometry.Vector4I(0, 0, 0, preview.PartnerP)
                : preview.EquivalentImages[0];
            Assert.Equal(representative, preview.RepresentativeOffset);
            Assert.Equal(preview.RepresentativeOffset, geometry.Offset);
            Assert.Equal(preview.PartnerP, geometry.PartnerP);
            var expectedBucket = checked((int)Math.Round(
                preview.DistanceAngstrom / Mocassin.Core.Geometry.GeometryTolerances.PairDistanceBucket,
                MidpointRounding.AwayFromZero));
            Assert.Equal(expectedBucket, geometry.DistanceBucketFm);
            var projection =
                $"mocassin/energy-geometry/v1|{geometry.CenterSiteId:D}|{geometry.CenterP}|" +
                $"{geometry.PartnerSiteId:D}|{geometry.Offset.P}|{geometry.Offset.A}|{geometry.Offset.B}|{geometry.Offset.C}|" +
                $"{geometry.DistanceBucketFm}";
            var expectedGeometryId = Convert.ToHexStringLower(
                System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(projection)));
            Assert.Equal(expectedGeometryId, geometry.GeometryId);
        });
    }
}
