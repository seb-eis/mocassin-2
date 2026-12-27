// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Usage;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Units;

namespace Mocassin.App.Tests.Editors.Energy.SiteEnergies;

/// <summary>
/// Pins the parameterization-template usage attribution to a site-energy set.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class SiteEnergyUsageIndexTests
{
    [Fact]
    public async Task TemplateSiteEnergyIsAttributedToTheReferencedSiteAndNonBlocking()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var oSite = entry.Project.Structure.Sites.Single(site => site.Name == "O");
        var oxygen = entry.Project.Particles.Single(particle => particle.Name == "O2-").Id;
        var template = new ParameterizationTemplate(
            ParameterizationId.New(),
            "Site energy template",
            "signature",
            DateTimeOffset.UnixEpoch,
            siteEnergies:
            [
                new SiteEnergyValue(oSite.Id, oxygen, new EnergyEv(0.2)),
            ]);
        var project = entry.Project with
        {
            Parameterizations = [template],
        };

        var dependents = ModelUsageIndex.Create(project)
            .GetDependents(ModelObjectRef.CellSite(oSite.Id));

        var usage = Assert.Single(dependents, entry => entry.Kind == ModelUsageKind.ParameterizationTemplate);
        Assert.Equal("Site energy template", usage.DisplayName);
        Assert.Equal("Parameterization template (site energies)", usage.Description);
        Assert.False(usage.IsBlocking);
        Assert.True(usage.IsNavigable);
        Assert.Equal("siteEnergies", usage.Property);
        Assert.Equal(1, ModelUsageIndex.Create(project).Count(ModelObjectRef.CellSite(oSite.Id)));
    }
}
