// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;
using Mocassin.Core.Ids;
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

        Assert.Equal(["Ce4+", "O2-", "Vacancy"], Names(project, SiteEnergyTable.UsedParticles(project)));
        Assert.Equal(-0.5, SiteEnergyTable.Value(project, oSite.Id, oxygen), 10);
        Assert.True(SiteEnergyTable.IsValidCombination(project, oSite.Id, oxygen));
        Assert.False(SiteEnergyTable.IsValidCombination(project, ceSite.Id, oxygen));
        Assert.Empty(SiteEnergyTable.InvalidEntries(project));
    }

    [Fact]
    public async Task SetCellClearRowsAndColumnsBuildCanonicalSets()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var project = entry.Project;
        var oxygenSite = project.Structure.Sites.Single(site => site.Name == "O");
        var oxygen = project.Particles.Single(particle => particle.Name == "O2-").Id;

        var set = SiteEnergyTable.SetCell(project, oxygenSite.Id, oxygen, 0.25);
        Assert.True(set.IsSuccess);
        Assert.Equal(0.25, SiteEnergyTable.Value(
            project with { Model = project.Model with { SiteEnergies = set.Sets } },
            oxygenSite.Id,
            oxygen), 10);

        var cleared = SiteEnergyTable.ClearRows(project, [oxygenSite.Id]);
        Assert.DoesNotContain(cleared.Sets, candidate => candidate.SiteId == oxygenSite.Id);

        var column = SiteEnergyTable.ClearColumns(project, [oxygen]);
        Assert.All(column.Sets, candidate =>
            Assert.DoesNotContain(candidate.Entries, energy => energy.ParticleId == oxygen));
    }

    [Fact]
    public async Task OutOfRangeDuplicateAndForbiddenEntriesAreCardedAndRepaired()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var project = entry.Project;
        var oxygenSite = project.Structure.Sites.Single(site => site.Name == "O");
        var oxygen = project.Particles.Single(particle => particle.Name == "O2-").Id;
        var cerium = project.Particles.Single(particle => particle.Name == "Ce4+").Id;
        var invalid = project with
        {
            Model = project.Model with
            {
                SiteEnergies =
                [
                    new SiteEnergySet(
                        oxygenSite.Id,
                        [
                            new SiteEnergyEntry(oxygen, new EnergyEv(101)),
                            new SiteEnergyEntry(oxygen, new EnergyEv(0.2)),
                            new SiteEnergyEntry(cerium, new EnergyEv(0.3)),
                        ]),
                    new SiteEnergySet(oxygenSite.Id, []),
                ],
            },
        };

        var entries = SiteEnergyTable.InvalidEntries(invalid);
        Assert.Contains(entries, item => item.Kind == SiteEnergyInvalidKind.OutOfRange);
        Assert.Contains(entries, item => item.Kind == SiteEnergyInvalidKind.DuplicateEntry);
        Assert.Contains(entries, item => item.Kind == SiteEnergyInvalidKind.DuplicateSet);
        Assert.Contains(entries, item => item.Kind == SiteEnergyInvalidKind.Forbidden);

        var repaired = SiteEnergyTable.BuildRepairedTable(invalid);
        var set = Assert.Single(repaired, candidate => candidate.SiteId == oxygenSite.Id);
        var value = Assert.Single(set.Entries);
        Assert.Equal(oxygen, value.ParticleId);
        Assert.Equal(0.2, value.Energy.Value, 10);
        Assert.Empty(SiteEnergyTable.InvalidEntries(invalid with
        {
            Model = invalid.Model with { SiteEnergies = repaired },
        }));
    }

    [Fact]
    public async Task VoidSetIsCardedButOnlyTheVoidMemberLeavesTheUnion()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var project = entry.Project;
        var oxygenSite = project.Structure.Sites.Single(site => site.Name == "O");
        var set = project.Model.ParticleSets.First(candidate => candidate.Id == oxygenSite.ParticleSetId);
        var voidSet = set with { ParticleIds = [.. set.ParticleIds, ParticleId.Void] };
        var invalid = project with
        {
            Model = project.Model with
            {
                ParticleSets = [.. project.Model.ParticleSets.Where(candidate => candidate.Id != set.Id), voidSet],
            },
        };

        Assert.Contains(
            SiteEnergyTable.InvalidEntries(invalid),
            item => item.Kind == SiteEnergyInvalidKind.VoidSet
                && item.ParticleSetId == set.Id
                && item.SiteId == oxygenSite.Id);
        Assert.DoesNotContain(ParticleId.Void, SiteEnergyTable.UsedParticles(invalid));
        Assert.Contains(
            SiteEnergyTable.UsedParticles(invalid),
            particleId => set.ParticleIds.Contains(particleId));
    }

    private static string[] Names(Mocassin.Core.Project.Project project, ImmutableArray<ParticleId> ids) =>
        [.. ids.Select(id => project.Particles.Single(particle => particle.Id == id).Name)];
}
