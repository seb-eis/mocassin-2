// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Lattice;
using Mocassin.App.ViewModels.Editors.Usage;
using Mocassin.App.ViewModels.Shell;

namespace Mocassin.App.Tests.Editors.Lattice;

/// <summary>
/// Pins the direct doping edge, the indirect job-template edge, and the non-blocking/non-navigable flags.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class LatticeUsageIndexTests
{
    [Fact]
    public async Task ExchangeUsageListsDirectDopingsAndIndirectJobTemplates()
    {
        var entry = await ProjectFixtures.LoadAsync(
            "samples",
            "jobs",
            "ceria-temperature-sweep.mocprj");
        var exchange = LatticeTestSupport.CeriumExchange(entry.Project);
        var index = ModelUsageIndex.Create(entry.Project);
        var reference = ModelObjectRef.OccupationExchange(exchange.Id);

        Assert.Contains(
            index.GetDependents(reference),
            usage => usage.Kind == ModelUsageKind.Doping);
        Assert.Contains(
            index.GetTransitiveDependents(reference),
            usage => usage.Kind == ModelUsageKind.JobTemplate);
    }

    [Fact]
    public async Task ExchangeDopingUsageNavigatesToTheDopingEditor()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        var exchange = LatticeTestSupport.CeriumExchange(entry.Project);
        var index = ModelUsageIndex.Create(entry.Project);

        var dopingUsage = Assert.Single(
            index.GetDependents(ModelObjectRef.OccupationExchange(exchange.Id)),
            usage => usage.Kind == ModelUsageKind.Doping);
        Assert.True(dopingUsage.IsNavigable);
        Assert.True(dopingUsage.IsBlocking);
    }

    [Fact]
    public async Task JobTemplateUsageBlocksDopingDeleteAndRemainsNonNavigable()
    {
        var entry = await ProjectFixtures.LoadAsync(
            "samples",
            "jobs",
            "ceria-temperature-sweep.mocprj");
        var exchange = LatticeTestSupport.CeriumExchange(entry.Project);
        var doping = entry.Project.Dopings.Single(
            candidate => candidate.PrimaryExchangeId == exchange.Id);
        var index = ModelUsageIndex.Create(entry.Project);

        var templateUsages = index.GetDependents(ModelObjectRef.Doping(doping.Id))
            .Where(usage => usage.Kind == ModelUsageKind.JobTemplate)
            .ToArray();
        Assert.Equal(4, templateUsages.Length);
        Assert.All(templateUsages, usage =>
        {
            Assert.True(usage.IsBlocking);
            Assert.True(usage.IsNavigable);
        });
    }

    [Fact]
    public async Task ExchangeInspectorCountsIndirectJobTemplates()
    {
        var entry = await ProjectFixtures.LoadAsync(
            "samples",
            "jobs",
            "ceria-temperature-sweep.mocprj");
        using var editor = new OccupationExchangeEditorViewModel(entry.Session, new ShellRegionsViewModel());
        var exchange = LatticeTestSupport.CeriumExchange(entry.Project);
        Assert.True(editor.RequestSelection(exchange.Id.Value));
        var detail = Assert.IsType<OccupationExchangeDetailViewModel>(editor.Detail);

        Assert.Contains("1 doping(s)", detail.UsageText, StringComparison.Ordinal);
        Assert.Contains("1 job template(s)", detail.UsageText, StringComparison.Ordinal);
    }
}
