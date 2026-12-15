// SPDX-License-Identifier: MIT

using Mocassin.Core.Diagnostics;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Energy;
using Mocassin.Core.Units;
using Mocassin.Packages.Parameterization;

namespace Mocassin.Packages.Tests.Parameterization;

/// <summary>
/// Acceptance tests for template-owned site energies: owned-position application, sparse defaults,
/// clearing, invalid targets, completeness, and signature model separation.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ParameterizationSiteEnergyTests
{
    private static readonly Guid CeriaSiteGuid = Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5f06");
    private static readonly Guid CeriaOxygenGuid = Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5f01");

    [Fact]
    public async Task TemplateSiteEnergiesAreCopiedToEveryOwnedPosition()
    {
        var (project, model) = await ParameterizationTestSupport.LoadAndCompileAsync(
            ParameterizationTestSupport.Ceria);
        var template = Assert.Single(project.Parameterizations);
        var result = new ParameterizationService().Apply(project, model, template);

        Assert.True(result.IsSuccess);
        var applied = result.Model!;
        AssertSiteEnergiesMatchTemplate(applied, model, template);
        for (var position = 0; position < model.Structure.PositionCount; position++)
        {
            Assert.Equal(0.0, applied.Values.SiteEnergies[position * model.Particles.Count]);
        }
    }

    [Fact]
    public async Task ImplicitDefaultBuildHasZeroSiteEnergies()
    {
        var (project, model) = await ParameterizationTestSupport.LoadAndCompileAsync(
            ParameterizationTestSupport.CeriaKmc);
        var result = new ParameterizationService().Apply(project, model);

        Assert.True(result.IsSuccess);
        Assert.All(result.Model!.Values.SiteEnergies, static value => Assert.Equal(0.0, value));
    }

    [Fact]
    public async Task ClearSiteEnergyReturnsToSparseZero()
    {
        var (project, model) = await ParameterizationTestSupport.LoadAndCompileAsync(
            ParameterizationTestSupport.CeriaParameters);
        var template = Assert.Single(project.Parameterizations);
        var siteId = CellSiteId.Create(CeriaSiteGuid);
        var oxygen = ParticleId.Create(CeriaOxygenGuid);
        var entry = template.SiteEnergies.Single(
            candidate => candidate.SiteId == siteId && candidate.ParticleId == oxygen);
        Assert.Equal(0.1, entry.Energy.Value);

        var cleared = ParameterizationTemplateEditor.ClearSiteEnergy(template, siteId, oxygen);
        Assert.Empty(cleared.Diagnostics);
        var applied = new ParameterizationService().Apply(project, model, cleared.Template).Model!;
        var site = model.Structure.Sites.Single(candidate => candidate.Id == siteId);
        var particleIndex = model.Particles.IndexById[oxygen];
        foreach (var positionIndex in site.PositionIndices)
        {
            Assert.Equal(0.0, SiteEnergy(applied, model, positionIndex, particleIndex));
        }
    }

    [Fact]
    public async Task UnknownAndForbiddenTargetsArePrm008WarningsAndIgnored()
    {
        var (project, model) = await ParameterizationTestSupport.LoadAndCompileAsync(
            ParameterizationTestSupport.CeriaParameters);
        var template = Assert.Single(project.Parameterizations);
        var baseline = new ParameterizationService().Apply(project, model, template).Model!;
        var unknownSite = CellSiteId.Create(Guid.Parse("11111111-1111-7111-8111-111111111111"));
        var unknownParticle = ParticleId.Create(Guid.Parse("22222222-2222-7222-8222-222222222222"));
        var forbidden = FindForbiddenTarget(model);
        var edited = template with
        {
            SiteEnergies =
            [
                .. template.SiteEnergies,
                new SiteEnergyValue(unknownSite, unknownParticle, new EnergyEv(1.0)),
                new SiteEnergyValue(forbidden.SiteId, forbidden.ParticleId, new EnergyEv(2.0)),
            ],
        };

        var result = new ParameterizationService().Apply(project, model, edited);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Model);
        Assert.Equal(
            2,
            result.Diagnostics.Count(
                item => item.Code == ParameterizationDiagnosticCodes.InvalidSiteEnergyTarget));
        Assert.All(
            result.Diagnostics,
            item => Assert.Equal(DiagnosticSeverity.Warning, item.Severity));
        Assert.Equal(
            baseline.Values.SiteEnergies.AsEnumerable(),
            result.Model!.Values.SiteEnergies.AsEnumerable());
    }

    [Fact]
    public async Task SiteEntriesCountAsExplicitForPrm006ButNotRequiredSlots()
    {
        var (project, model) = await ParameterizationTestSupport.LoadAndCompileAsync(
            ParameterizationTestSupport.Ceria);
        var template = ParameterizationTestSupport.CreateTemplate(project, model) with
        {
            SiteEnergies =
            [
                new SiteEnergyValue(
                    CellSiteId.Create(CeriaSiteGuid),
                    ParticleId.Create(CeriaOxygenGuid),
                    new EnergyEv(-0.5)),
            ],
        };
        var summary = ParameterizationFactory.Describe(project, model, template);
        var diagnostics = new ParameterizationService().Validate(project, model, template);

        Assert.True(summary.HasExplicitValues);
        Assert.Equal(1, summary.SiteEnergyCount);
        Assert.Equal(
            summary.PairSlotCount + summary.GroupSlotCount + summary.KineticRuleSlotCount,
            summary.RequiredSlotCount);
        Assert.DoesNotContain(
            diagnostics,
            item => item.Code == ParameterizationDiagnosticCodes.NoExplicitValues);
        if (summary.UnsetValueCount > 0)
        {
            Assert.Contains(
                diagnostics,
                item => item.Code == ParameterizationDiagnosticCodes.RequiredValuesUnset);
        }
    }

    [Fact]
    public async Task TemplateSiteEnergyEditChangesParameterizationNotModelSignature()
    {
        var (project, model) = await ParameterizationTestSupport.LoadAndCompileAsync(
            ParameterizationTestSupport.CeriaParameters);
        var template = Assert.Single(project.Parameterizations);
        var baseline = new ParameterizationService().Apply(project, model, template).Model!;
        var siteId = CellSiteId.Create(CeriaSiteGuid);
        var oxygen = ParticleId.Create(CeriaOxygenGuid);
        var edit = ParameterizationTemplateEditor.SetSiteEnergy(
            template,
            siteId,
            oxygen,
            new EnergyEv(0.15));
        Assert.Empty(edit.Diagnostics);
        var changed = new ParameterizationService().Apply(project, model, edit.Template).Model!;

        Assert.NotEqual(baseline.Signature, changed.Signature);
        Assert.Equal(baseline.ModelSignature, changed.ModelSignature);
        Assert.Equal(model.ModelSignature, changed.ModelSignature);
    }

    [Fact]
    public async Task CeriaTemplateSiteEnergiesReproduceTheLegacyDenseBackgroundAndSignature()
    {
        var (project, model) = await ParameterizationTestSupport.LoadAndCompileAsync(
            ParameterizationTestSupport.Ceria);
        var template = Assert.Single(project.Parameterizations);
        var applied = new ParameterizationService().Apply(project, model, template).Model!;
        var site = model.Structure.Sites.Single(candidate => candidate.Id == CellSiteId.Create(CeriaSiteGuid));
        var oxygen = model.Particles.IndexById[ParticleId.Create(CeriaOxygenGuid)];
        foreach (var position in model.Structure.Positions)
        {
            var expected = site.PositionIndices.Contains(position.P) ? -0.5 : 0.0;
            Assert.Equal(expected, SiteEnergy(applied, model, position.P, oxygen));
        }

        var entryCount = template.SiteEnergies.Length;
        Assert.Equal(2, entryCount);
        Assert.Equal(-0.5, template.SiteEnergies.Single(
            entry => entry.ParticleId == ParticleId.Create(CeriaOxygenGuid)).Energy.Value);
        Assert.Equal(0.0, template.SiteEnergies.Single(
            entry => entry.ParticleId == ParticleId.Create(Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5f02"))).Energy.Value);
    }

    [Fact]
    public async Task MissingAndExplicitZeroAreDistinguishedInSummary()
    {
        var (project, model) = await ParameterizationTestSupport.LoadAndCompileAsync(
            ParameterizationTestSupport.Ceria);
        var oSite = CellSiteId.Create(CeriaSiteGuid);
        var oxygen = ParticleId.Create(CeriaOxygenGuid);
        var missing = ParameterizationTestSupport.CreateTemplate(project, model);
        var explicitZero = missing with
        {
            SiteEnergies = [new SiteEnergyValue(oSite, oxygen, new EnergyEv(0.0))],
        };

        var missingSummary = ParameterizationFactory.Describe(project, model, missing);
        var zeroSummary = ParameterizationFactory.Describe(project, model, explicitZero);

        Assert.Equal(0, missingSummary.SiteEnergyCount);
        Assert.False(missingSummary.HasExplicitValues);
        Assert.Equal(1, zeroSummary.SiteEnergyCount);
        Assert.True(zeroSummary.HasExplicitValues);
        Assert.Equal(0, zeroSummary.NonDefaultValueCount);
        Assert.Equal(0.0, zeroSummary.EffectiveEnergyMinimumEv!.Value);
        Assert.Equal(0.0, zeroSummary.EffectiveEnergyMaximumEv!.Value);
    }

    [Fact]
    public async Task VoidAndForbiddenParticlesStayZero()
    {
        var (project, model) = await ParameterizationTestSupport.LoadAndCompileAsync(
            ParameterizationTestSupport.CeriaParameters);
        var template = Assert.Single(project.Parameterizations);
        var oSite = CellSiteId.Create(CeriaSiteGuid);
        var forbidden = FindForbiddenTarget(model);
        var edited = template with
        {
            SiteEnergies =
            [
                new SiteEnergyValue(oSite, ParticleId.Void, new EnergyEv(0.5)),
                new SiteEnergyValue(forbidden.SiteId, forbidden.ParticleId, new EnergyEv(0.7)),
            ],
        };

        var result = new ParameterizationService().Apply(project, model, edited);

        Assert.True(result.IsSuccess);
        Assert.Equal(
            2,
            result.Diagnostics.Count(
                item => item.Code == ParameterizationDiagnosticCodes.InvalidSiteEnergyTarget));
        Assert.All(result.Model!.Values.SiteEnergies, static value => Assert.Equal(0.0, value));
        Assert.DoesNotContain(
            result.Diagnostics,
            item => item.Code == ParameterizationDiagnosticCodes.InvalidSiteEnergyTarget &&
                item.Severity != DiagnosticSeverity.Warning);
    }

    private static (CellSiteId SiteId, ParticleId ParticleId) FindForbiddenTarget(
        Mocassin.Compilation.Compiler.CompiledModel model)
    {
        foreach (var site in model.Structure.Sites)
        {
            var mask = ParameterizationTestSupport.SiteMask(model, site.Index);
            for (var particle = 1; particle < model.Particles.Count; particle++)
            {
                if ((mask & (1UL << particle)) == 0)
                {
                    return (site.Id, model.Particles.Particles[particle].Id);
                }
            }
        }

        throw new InvalidOperationException("The model has no forbidden site/particle combination.");
    }

    private static void AssertSiteEnergiesMatchTemplate(
        ParameterizedModel applied,
        Mocassin.Compilation.Compiler.CompiledModel model,
        ParameterizationTemplate template)
    {
        foreach (var position in model.Structure.Positions)
        {
            Assert.Equal(0.0, applied.Values.SiteEnergies[position.P * model.Particles.Count]);
        }

        foreach (var entry in template.SiteEnergies)
        {
            var site = model.Structure.Sites.Single(candidate => candidate.Id == entry.SiteId);
            var particle = model.Particles.IndexById[entry.ParticleId];
            foreach (var position in model.Structure.Positions)
            {
                var expected = site.PositionIndices.Contains(position.P) ? entry.Energy.Value : 0.0;
                Assert.Equal(expected, SiteEnergy(applied, model, position.P, particle));
            }
        }
    }

    private static double SiteEnergy(
        ParameterizedModel applied,
        Mocassin.Compilation.Compiler.CompiledModel model,
        int positionIndex,
        int particleIndex) =>
        applied.Values.SiteEnergies[(positionIndex * model.Particles.Count) + particleIndex];
}
