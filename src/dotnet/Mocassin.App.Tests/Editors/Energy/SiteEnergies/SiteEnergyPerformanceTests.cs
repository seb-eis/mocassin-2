// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Geometry;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Energy;
using Mocassin.Core.Model.Structure;

namespace Mocassin.App.Tests.Editors.Energy.SiteEnergies;

/// <summary>
/// Functional performance evidence: a 1,000-site project pages to 50 rows, columns stay bounded, and a local
/// cell commit updates one cell without a page/table rebuild. No absolute duration.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class SiteEnergyPerformanceTests
{
    [Fact]
    public async Task LargeProjectPagesAndLocalCommitDoesNotReloadTheTableOrPage()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var set = entry.Project.Model.ParticleSets.First(candidate => candidate.Name == "Oxygen site");
        var sites = Enumerable.Range(0, 1_000)
            .Select(index => new CellSite(
                CellSiteId.New(),
                $"Site {index}",
                new Fractional3(0.25, 0.25, 0.25),
                set.Id,
                SiteStability.Stable))
            .ToImmutableArray();
        var model = entry.Project.Model with
        {
            Structure = entry.Project.Model.Structure with { Sites = sites },
            StableEnvironment = StableEnvironment.Default,
            UnstableEnvironments = [],
            Clusters = [],
            StateChanges = [],
            StateChangeGroups = [],
            Chains = [],
            KineticTransitions = [],
            MetropolisTransitions = [],
            OccupationExchanges = [],
            Dopings = [],
            Simulations = [],
        };
        var template = Assert.Single(entry.Project.Parameterizations) with { SiteEnergies = [] };
        var project = entry.Project with
        {
            Model = model,
            Parameterizations = [template],
        };
        var session = ProjectSession.CreateStandalone(project, entry.Path);
        using var editor = new EnergySiteEnergiesEditorViewModel(
            session,
            new ShellRegionsViewModel(),
            new RecordingClipboardService(),
            new FakeStorageService());

        Assert.Equal(1_000, editor.Table.Rows.Count);
        Assert.Equal(50, editor.Matrix.Matrix.Rows.Count);
        Assert.True(editor.Matrix.Matrix.ColumnCount <= SiteEnergyTable.UsedParticles(project).Length);
        var firstRow = editor.Table.Rows[0];
        var site = sites[0];
        var particle = SiteEnergyTable.UsedParticles(project)[0];
        editor.Matrix.SelectSite(site.Id.Value, particle, focus: false);
        var contentChanges = 0;
        var cellChanges = 0;
        editor.Matrix.Matrix.ContentChanged += (_, _) => contentChanges++;
        editor.Matrix.Matrix.CellChanged += (_, _) => cellChanges++;

        var result = editor.Matrix.Commit(editor.Matrix.Matrix.ActiveCell, "0.1");

        Assert.True(result.IsSuccess);
        Assert.Equal(0, contentChanges);
        Assert.Equal(1, cellChanges);
        Assert.Same(firstRow, editor.Table.Rows[0]);
        Assert.Equal(50, editor.Matrix.Matrix.Rows.Count);
        Assert.Equal(0.1, SiteEnergyTable.Value(editor.SelectedTemplate, site.Id, particle), 10);
    }
}
