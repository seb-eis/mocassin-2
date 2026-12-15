// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Energy;
using Mocassin.Core.Units;

namespace Mocassin.App.Tests.Editors.Energy.SiteEnergies;

/// <summary>
/// Pins the pure site-energy table builder: canonical values, invalid-card projection, void handling, and the
/// repaired table.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class SiteEnergyTableTests
{
    [Fact]
    public async Task CeriaValuesColumnsAndValidCombinationsAreCanonical()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var project = entry.Project;
        var oxygen = project.Particles.Single(particle => particle.Name == "O2-").Id;
        var cerium = project.Particles.Single(particle => particle.Name == "Ce4+").Id;
        var oSite = project.Structure.Sites.Single(site => site.Name == "O");
        var ceSite = project.Structure.Sites.Single(site => site.Name == "Ce");

        var template = Assert.Single(project.Parameterizations);
        Assert.Equal(["Ce4+", "O2-", "Vacancy"], Names(project, SiteEnergyTable.UsedParticles(project)));
        Assert.Equal(-0.5, SiteEnergyTable.Value(template, oSite.Id, oxygen), 10);
        Assert.Equal(0d, SiteEnergyTable.Value(template, oSite.Id, project.Particles.Single(particle => particle.Name == "Vacancy").Id), 10);
        Assert.True(SiteEnergyTable.IsValidCombination(project, oSite.Id, oxygen));
        Assert.False(SiteEnergyTable.IsValidCombination(project, ceSite.Id, oxygen));
        Assert.Empty(SiteEnergyTable.InvalidEntries(project, template));
    }

    [Fact]
    public async Task SetCellClearRowsAndColumnsBuildCanonicalSets()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var project = entry.Project;
        var oxygenSite = project.Structure.Sites.Single(site => site.Name == "O");
        var oxygen = project.Particles.Single(particle => particle.Name == "O2-").Id;
        var template = Assert.Single(project.Parameterizations);

        var set = SiteEnergyTable.SetCell(project, template, oxygenSite.Id, oxygen, 0.25);
        Assert.True(set.IsSuccess);
        Assert.Contains(set.Entries, entry => entry.SiteId == oxygenSite.Id && entry.ParticleId == oxygen && entry.Energy.Value == 0.25);
        Assert.Equal(0.25, SiteEnergyTable.Value(template with { SiteEnergies = set.Entries }, oxygenSite.Id, oxygen), 10);

        var cleared = SiteEnergyTable.ClearRows(template, [oxygenSite.Id]);
        Assert.DoesNotContain(cleared.Entries, entry => entry.SiteId == oxygenSite.Id);

        var column = SiteEnergyTable.ClearColumns(template, [oxygen]);
        Assert.DoesNotContain(column.Entries, entry => entry.ParticleId == oxygen);
    }

    [Fact]
    public async Task OutOfRangeDuplicateAndForbiddenEntriesAreCardedAndRepaired()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var project = entry.Project;
        var oxygenSite = project.Structure.Sites.Single(site => site.Name == "O");
        var oxygen = project.Particles.Single(particle => particle.Name == "O2-").Id;
        var cerium = project.Particles.Single(particle => particle.Name == "Ce4+").Id;
        var template = Assert.Single(project.Parameterizations);
        var invalidTemplate = template with
        {
            SiteEnergies =
            [
                new SiteEnergyValue(oxygenSite.Id, oxygen, new EnergyEv(101)),
                new SiteEnergyValue(oxygenSite.Id, oxygen, new EnergyEv(0.2)),
                new SiteEnergyValue(oxygenSite.Id, cerium, new EnergyEv(0.3)),
            ],
        };
        var invalid = project with { Parameterizations = [invalidTemplate] };

        var entries = SiteEnergyTable.InvalidEntries(invalid, invalidTemplate);
        Assert.Contains(entries, item => item.Kind == SiteEnergyInvalidKind.OutOfRange);
        Assert.Contains(entries, item => item.Kind == SiteEnergyInvalidKind.DuplicateEntry);
        Assert.Contains(entries, item => item.Kind == SiteEnergyInvalidKind.Forbidden);

        var repaired = SiteEnergyTable.BuildRepairedEntries(invalid, invalidTemplate);
        var value = Assert.Single(repaired);
        Assert.Equal(oxygen, value.ParticleId);
        Assert.Equal(0.2, value.Energy.Value, 10);
        var repairedTemplate = invalidTemplate with { SiteEnergies = repaired };
        Assert.Empty(SiteEnergyTable.InvalidEntries(
            invalid with { Parameterizations = [repairedTemplate] },
            repairedTemplate));
    }

    [Fact]
    public async Task VoidEntryIsCardedAndVoidNeverBecomesAColumn()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var project = entry.Project;
        var oxygenSite = project.Structure.Sites.Single(site => site.Name == "O");
        var set = project.Model.ParticleSets.First(candidate => candidate.Id == oxygenSite.ParticleSetId);
        var voidSet = set with { ParticleIds = [.. set.ParticleIds, ParticleId.Void] };
        var template = Assert.Single(project.Parameterizations);
        var invalidTemplate = template with
        {
            SiteEnergies =
            [
                .. template.SiteEnergies,
                new SiteEnergyValue(oxygenSite.Id, ParticleId.Void, new EnergyEv(0.1)),
            ],
        };
        var invalid = project with
        {
            Model = project.Model with
            {
                ParticleSets = [.. project.Model.ParticleSets.Where(candidate => candidate.Id != set.Id), voidSet],
            },
            Parameterizations = [invalidTemplate],
        };

        Assert.Contains(
            SiteEnergyTable.InvalidEntries(invalid, invalidTemplate),
            item => item.Kind == SiteEnergyInvalidKind.UnknownParticle
                && item.SiteId == oxygenSite.Id);
        Assert.DoesNotContain(ParticleId.Void, SiteEnergyTable.UsedParticles(invalid));
        Assert.Contains(
            SiteEnergyTable.UsedParticles(invalid),
            particleId => set.ParticleIds.Contains(particleId));
    }

    private static string[] Names(Mocassin.Core.Project.Project project, ImmutableArray<ParticleId> ids) =>
        [.. ids.Select(id => project.Particles.Single(particle => particle.Id == id).Name)];
}
