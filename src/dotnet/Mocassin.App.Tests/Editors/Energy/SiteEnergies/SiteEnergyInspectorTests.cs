// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Units;

namespace Mocassin.App.Tests.Editors.Energy.SiteEnergies;

/// <summary>
/// Pins the selected-site and whole-table inspector statistics.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class SiteEnergyInspectorTests
{
    [Fact]
    public async Task SelectedSiteInspectorShowsEntriesBarrierAndTemplates()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = Create(entry);
        var oSite = entry.Project.Structure.Sites.Single(site => site.Name == "O");
        Assert.True(editor.RequestSelection(oSite.Id.Value));

        var inspector = Assert.IsType<InspectorSummaryViewModel>(editor.CreateInspector());

        Assert.Contains(inspector.Details, detail => detail.StartsWith("Non-zero entries: 1", StringComparison.Ordinal));
        Assert.Contains(inspector.Details, detail => detail.StartsWith("Unstable barrier entries: 0", StringComparison.Ordinal));
        Assert.Contains(
            inspector.Details,
            detail => detail.StartsWith("Templates defining site energies: Ceria parameters", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WholeTableInspectorShowsTheTableTotals()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = Create(entry);
        editor.Table.UpdateSelection([]);

        var inspector = Assert.IsType<InspectorSummaryViewModel>(editor.CreateInspector());

        Assert.Contains(inspector.Details, detail => detail == "Reference sites: 3");
        Assert.Contains(inspector.Details, detail => detail == "Non-zero entries: 1");
        Assert.Contains(inspector.Details, detail => detail == "Invalid entries: 0");
    }

    [Fact]
    public async Task SelectedSiteInspectorListsTemplateOverrides()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var oSite = entry.Project.Structure.Sites.Single(site => site.Name == "O");
        var oxygen = entry.Project.Particles.Single(particle => particle.Name == "O2-").Id;
        var project = entry.Project with
        {
            Parameterizations =
            [
                new ParameterizationTemplate(
                    ParameterizationId.New(),
                    "Ceria site template",
                    "signature",
                    DateTimeOffset.UnixEpoch,
                    siteEnergies:
                    [
                        new SiteEnergyValue(oSite.Id, oxygen, new EnergyEv(0.2)),
                    ]),
            ],
        };
        var session = ProjectSession.CreateStandalone(project, entry.Path);
        using var editor = Create(new ProjectWorkspaceEntry(session));
        Assert.True(editor.RequestSelection(oSite.Id.Value));

        var inspector = Assert.IsType<InspectorSummaryViewModel>(editor.CreateInspector());

        Assert.Contains(
            inspector.Details,
            detail => detail.Contains("Ceria site template", StringComparison.Ordinal));
    }

    private static EnergySiteEnergiesEditorViewModel Create(ProjectWorkspaceEntry entry) =>
        new(
            entry.Session,
            new ShellRegionsViewModel(),
            new RecordingClipboardService(),
            new FakeStorageService());
}
