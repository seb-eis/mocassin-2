// SPDX-License-Identifier: MIT

using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Project;
using Mocassin.Core.Tests.TestSupport;
using Mocassin.Core.Units;

namespace Mocassin.Core.Tests.Project;

[Trait("Tier", "PR-fast")]
public sealed class ProjectHasherTests
{
    [Fact]
    public void TemplateSiteEnergyEditChangesDocumentHashOnly()
    {
        var project = EnergyTestModels.CreateProject(EnergyTestModels.CreateCombinedModel());
        var template = new ParameterizationTemplate(
            ParameterizationId.New(),
            "Site energies",
            "signature",
            DateTimeOffset.UnixEpoch,
            siteEnergies:
            [
                new SiteEnergyValue(EnergyTestModels.OxygenSiteId, EnergyTestModels.OxygenId, new EnergyEv(-0.5)),
            ]);
        var baseline = project with { Parameterizations = [template] };
        var edited = project with
        {
            Parameterizations =
            [
                template with
                {
                    SiteEnergies =
                    [
                        new SiteEnergyValue(
                            EnergyTestModels.OxygenSiteId,
                            EnergyTestModels.OxygenId,
                            new EnergyEv(0.25)),
                    ],
                },
            ],
        };

        Assert.Equal(ProjectHasher.Compute(baseline), ProjectHasher.Compute(edited));
        Assert.Equal(
            ProjectHasher.ComputeEnergy(baseline.Model),
            ProjectHasher.ComputeEnergy(edited.Model));
        Assert.NotEqual(
            ProjectHasher.ComputeDocument(baseline),
            ProjectHasher.ComputeDocument(edited));
    }
}
