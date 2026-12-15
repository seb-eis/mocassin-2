// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Energy;
using Mocassin.Core.Project;
using Mocassin.Core.Tests.TestSupport;
using Mocassin.Core.Units;

namespace Mocassin.Core.Tests.Energy;

[Trait("Tier", "PR-fast")]
public sealed class SiteEnergyTests
{
    [Fact]
    public void RetiredSiteEnergyEnmCodesAreNeverEmitted()
    {
        var diagnostics = ProjectValidator.Validate(
            EnergyTestModels.CreateProject(EnergyTestModels.CreateCombinedModel()));

        Assert.DoesNotContain(
            diagnostics,
            static diagnostic => diagnostic.Code is
                EnergyDiagnosticCodes.InvalidSiteEnergy or
                EnergyDiagnosticCodes.SiteEnergyOutOfRange or
                EnergyDiagnosticCodes.ForbiddenSiteEnergy);
    }

    [Fact]
    public void ValidTemplateSiteEnergiesProduceNoPrmEnergyDiagnostics()
    {
        var template = ParameterizationTestModels.CreateEmptyTemplate() with
        {
            SiteEnergies =
            [
                new SiteEnergyValue(
                    ParameterizationTestModels.SiteA,
                    ParameterizationTestModels.ParticleA,
                    new EnergyEv(0.25)),
                new SiteEnergyValue(
                    ParameterizationTestModels.SiteA,
                    ParameterizationTestModels.ParticleB,
                    new EnergyEv(0.0)),
            ],
        };
        var diagnostics = ProjectValidator.Validate(ParameterizationTestModels.CreateProject(template));

        Assert.Empty(diagnostics);
    }

    [Theory]
    [InlineData(-101.0)]
    [InlineData(101.0)]
    public void OutOfRangeTemplateSiteEnergyProducesPrm004(double value)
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

        var diagnostic = Assert.Single(
            ProjectValidator.Validate(ParameterizationTestModels.CreateProject(template)),
            static item => item.Code == ParameterizationDiagnosticCodes.InvalidEnergy);

        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal("parameterization", diagnostic.Path!.Domain);
        Assert.Contains("siteEnergies", diagnostic.Path.Property, StringComparison.Ordinal);
    }

    [Fact]
    public void ModelSiteEnergiesPropertyIsRejectedByProjectJson()
    {
        var json = ProjectJson.Serialize(
            EnergyTestModels.CreateProject(EnergyTestModels.CreateCombinedModel()));
        var node = System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject();
        node["model"]!["siteEnergies"] = new System.Text.Json.Nodes.JsonArray(
            new System.Text.Json.Nodes.JsonObject
            {
                ["siteId"] = EnergyTestModels.OxygenSiteId.Value.ToString("D"),
                ["entries"] = new System.Text.Json.Nodes.JsonArray(),
            });

        Assert.Throws<System.Text.Json.JsonException>(() => ProjectJson.Deserialize(node.ToJsonString()));
    }
}
