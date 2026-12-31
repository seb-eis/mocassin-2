// SPDX-License-Identifier: MIT

using Mocassin.Core.Diagnostics;
using Mocassin.Core.Geometry;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Energy;
using Mocassin.Core.Model.Particles;
using Mocassin.Core.Model.Structure;
using Mocassin.Core.Symmetry;
using Mocassin.Core.Units;
using Mocassin.Symmetry.Energy;

namespace Mocassin.Symmetry.Tests.Energy;

[Trait("Tier", "PR-medium")]
public sealed class EnergyReferenceSiteChiralityTests
{
    private static readonly EnergyPreviewService service = new();

    [Fact]
    public void Pm3mMultiplicityOneSameSiteShellIsAchiral()
    {
        var particle = new Particle(
            ParticleId.Create(Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-4a2b3c4d8f20")),
            "P0",
            "P0",
            new ChargeElementary(0.0),
            false);
        var particleSet = new ParticleSet(
            ParticleSetId.Create(Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-4a2b3c4d8f30")),
            "Set",
            [particle.Id]);
        var siteId = CellSiteId.Create(Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-4a2b3c4d8f10"));
        var model = new ModelDefinition
        {
            Particles = [particle],
            ParticleSets = [particleSet],
            Structure = new StructureModel(
                "Pm-3m single-site metal",
                new SpaceGroupRef(221, AxisSetting.None, OriginChoice.None),
                new CellParameters(
                    new LengthAngstrom(4.0),
                    new LengthAngstrom(4.0),
                    new LengthAngstrom(4.0),
                    new AngleDegrees(90.0),
                    new AngleDegrees(90.0),
                    new AngleDegrees(90.0)),
                [
                    new CellSite(siteId, "M", new Fractional3(0.0, 0.0, 0.0), particleSet.Id, SiteStability.Stable),
                ],
                []),
            StableEnvironment = new StableEnvironment(new LengthAngstrom(4.5), []),
        };

        var pairs = service.TryCreatePairPreview(model, 1, 1, 1, out var diagnostics);

        Assert.NotNull(pairs);
        Assert.DoesNotContain(diagnostics, static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        var previews = pairs.GetValueOrDefault();
        Assert.NotEmpty(previews);
        Assert.All(
            previews,
            pair =>
            {
                Assert.Equal(siteId, pair.SiteAId);
                Assert.Equal(siteId, pair.SiteBId);
                Assert.False(pair.IsChiral);
                Assert.Null(pair.ChiralPartnerGeometryId);
            });
        Assert.Single(previews.Select(static pair => pair.EnergyId).Distinct(StringComparer.Ordinal));
    }

    [Fact]
    public void MixedLocalChiralityGroupIsOrderIndependentAndAchiral()
    {
        var particle = new Particle(
            ParticleId.Create(Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-5a2b3c4d8f20")),
            "P0",
            "P0",
            new ChargeElementary(0.0),
            false);
        var particleSet = new ParticleSet(
            ParticleSetId.Create(Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-5a2b3c4d8f30")),
            "Set",
            [particle.Id]);
        var firstSiteId = CellSiteId.Create(Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-5a2b3c4d8f10"));
        var secondSiteId = CellSiteId.Create(Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-5a2b3c4d8f11"));
        var firstSite = new CellSite(
            firstSiteId,
            "A",
            new Fractional3(0.0, 0.0, 0.0),
            particleSet.Id,
            SiteStability.Stable);
        var secondSite = new CellSite(
            secondSiteId,
            "B",
            new Fractional3(0.1, 0.2, 0.3),
            particleSet.Id,
            SiteStability.Stable);

        ModelDefinition Build(bool reversedSites) => new()
        {
            Particles = [particle],
            ParticleSets = [particleSet],
            Structure = new StructureModel(
                "P-1 mixed local chirality fixture",
                new SpaceGroupRef(2, AxisSetting.None, OriginChoice.None),
                new CellParameters(
                    new LengthAngstrom(5.0),
                    new LengthAngstrom(5.0),
                    new LengthAngstrom(5.0),
                    new AngleDegrees(90.0),
                    new AngleDegrees(90.0),
                    new AngleDegrees(90.0)),
                reversedSites ? [secondSite, firstSite] : [firstSite, secondSite],
                []),
            StableEnvironment = new StableEnvironment(new LengthAngstrom(2.5), []),
        };

        var orderedModel = Build(false);
        var reversedModel = Build(true);
        Assert.Equal(firstSiteId, orderedModel.Structure.Sites[0].Id);
        Assert.Equal(secondSiteId, reversedModel.Structure.Sites[0].Id);
        var ordered = service.TryCreatePairPreview(orderedModel, 1, 1, 1, out var orderedDiagnostics);
        var reversed = service.TryCreatePairPreview(reversedModel, 1, 1, 1, out var reversedDiagnostics);

        Assert.NotNull(ordered);
        Assert.NotNull(reversed);
        Assert.DoesNotContain(orderedDiagnostics, static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain(reversedDiagnostics, static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        var orderedPreviews = ordered.GetValueOrDefault();
        var reversedPreviews = reversed.GetValueOrDefault();
        Assert.NotEmpty(orderedPreviews);
        Assert.Contains(orderedPreviews, pair => pair.SiteAId == firstSiteId && pair.SiteBId == secondSiteId);
        Assert.Contains(orderedPreviews, pair => pair.SiteAId == secondSiteId && pair.SiteBId == firstSiteId);
        Assert.Single(orderedPreviews.Select(static pair => pair.EnergyId).Distinct(StringComparer.Ordinal));
        Assert.All(
            orderedPreviews.Concat(reversedPreviews),
            pair =>
            {
                Assert.False(pair.IsChiral);
                Assert.Null(pair.ChiralPartnerGeometryId);
            });
        var orderedById = orderedPreviews.ToDictionary(static pair => pair.GeometryId, StringComparer.Ordinal);
        var reversedById = reversedPreviews.ToDictionary(static pair => pair.GeometryId, StringComparer.Ordinal);
        Assert.Equal(orderedById.Keys.Order(StringComparer.Ordinal), reversedById.Keys.Order(StringComparer.Ordinal));
        foreach (var (geometryId, pair) in orderedById)
        {
            var other = reversedById[geometryId];
            Assert.Equal(pair.EnergyId, other.EnergyId);
            Assert.Equal(pair.IsChiral, other.IsChiral);
            Assert.Equal(pair.ChiralPartnerGeometryId, other.ChiralPartnerGeometryId);
        }
    }

}
