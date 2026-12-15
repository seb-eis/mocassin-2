// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Project;
using Mocassin.Core.Tests.TestSupport;
using Mocassin.Core.Units;

namespace Mocassin.Core.Tests.Project;

[Trait("Tier", "PR-fast")]
public sealed class TemplateSiteEnergyValidationTests
{
    [Fact]
    public void DuplicateSiteEnergyKeyIsPrm014()
    {
        var entry = new SiteEnergyValue(
            ParameterizationTestModels.SiteA,
            ParameterizationTestModels.ParticleA,
            new EnergyEv(0.1));
        var template = ParameterizationTestModels.CreateEmptyTemplate() with
        {
            SiteEnergies = [entry, entry],
        };

        var diagnostics = ProjectValidator.ValidateTemplate(template);

        var duplicate = Assert.Single(
            diagnostics,
            static diagnostic => diagnostic.Code == ParameterizationDiagnosticCodes.InvalidKey);
        Assert.Equal("PRM014", duplicate.Code);
        Assert.Equal(DiagnosticSeverity.Error, duplicate.Severity);
        Assert.Contains("siteEnergies", duplicate.Path!.Property!, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void OutOfRangeAndNonFiniteSiteEnergyIsPrm004(double rawValue)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new EnergyEv(rawValue));
        var raw = rawValue;
        var energy = System.Runtime.CompilerServices.Unsafe.As<double, EnergyEv>(ref raw);
        var template = ParameterizationTestModels.CreateEmptyTemplate() with
        {
            SiteEnergies =
            [
                new SiteEnergyValue(
                    ParameterizationTestModels.SiteA,
                    ParameterizationTestModels.ParticleA,
                    energy),
            ],
        };

        AssertSiteEnergyDiagnostic(template, "PRM004");
    }

    [Theory]
    [InlineData(-101.0)]
    [InlineData(101.0)]
    public void OutOfRangeSiteEnergyIsPrm004(double value)
    {
        var template = ParameterizationTestModels.CreateEmptyTemplate() with
        {
            SiteEnergies =
            [
                new SiteEnergyValue(
                    ParameterizationTestModels.SiteA,
                    ParameterizationTestModels.ParticleA,
                    new EnergyEv(value)),
            ],
        };

        AssertSiteEnergyDiagnostic(template, "PRM004");
    }

    private static void AssertSiteEnergyDiagnostic(
        ParameterizationTemplate template,
        string code)
    {
        var energy = Assert.Single(
            ProjectValidator.ValidateTemplate(template),
            diagnostic => diagnostic.Code == ParameterizationDiagnosticCodes.InvalidEnergy);
        Assert.Equal(code, energy.Code);
        Assert.Equal(DiagnosticSeverity.Error, energy.Severity);
    }

    [Fact]
    public void SiteEntryLimitIsPrm013()
    {
        var entries = ImmutableArray.CreateBuilder<SiteEnergyValue>(
            ParameterizationLimits.SiteEnergiesPerTemplate + 1);
        var particle = ParameterizationTestModels.ParticleA;
        for (var index = 1; index <= ParameterizationLimits.SiteEnergiesPerTemplate + 1; index++)
        {
            var site = CellSiteId.Create(new Guid(index, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0));
            entries.Add(new SiteEnergyValue(site, particle, new EnergyEv(0.0)));
        }

        var template = ParameterizationTestModels.CreateEmptyTemplate() with
        {
            SiteEnergies = entries.ToImmutable(),
        };

        var diagnostics = ProjectValidator.ValidateTemplate(template);

        var limit = Assert.Single(
            diagnostics,
            static diagnostic => diagnostic.Code == ParameterizationDiagnosticCodes.LimitExceeded);
        Assert.Equal("PRM013", limit.Code);
        Assert.Equal(DiagnosticSeverity.Error, limit.Severity);
        Assert.Equal("siteEnergies", limit.Path!.Property);
    }
}
