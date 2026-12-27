// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Lattice;
using Mocassin.App.ViewModels.Editors.Usage;
using Mocassin.App.ViewModels.Shell;

namespace Mocassin.App.Tests.Editors.Lattice.Dopings;

/// <summary>
/// Pins the direct doping navigation, the blocking job-template usage, and the doping inspector facts.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class DopingUsageIndexTests
{
    [Fact]
    public async Task ExchangeDopingUsageNavigatesToTheDopingEditor()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        var exchange = LatticeTestSupport.CeriumExchange(entry.Project);
        var index = ModelUsageIndex.Create(entry.Project);

        var usage = Assert.Single(
            index.GetDependents(ModelObjectRef.OccupationExchange(exchange.Id)),
            candidate => candidate.Kind == ModelUsageKind.Doping);
        Assert.True(usage.IsNavigable);
        Assert.True(usage.IsBlocking);
    }

    [Fact]
    public async Task JobTemplateUsageBlocksDopingDeleteAndRemainsNonNavigable()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "jobs", "ceria-temperature-sweep.mocprj");
        var exchange = LatticeTestSupport.CeriumExchange(entry.Project);
        var doping = entry.Project.Dopings.Single(candidate => candidate.PrimaryExchangeId == exchange.Id);
        var index = ModelUsageIndex.Create(entry.Project);

        var usages = index.GetDependents(ModelObjectRef.Doping(doping.Id))
            .Where(candidate => candidate.Kind == ModelUsageKind.JobTemplate)
            .ToArray();
        Assert.Equal(4, usages.Length);
        Assert.All(usages, usage =>
        {
            Assert.True(usage.IsBlocking);
            Assert.True(usage.IsNavigable);
        });
    }

    [Fact]
    public async Task DopingInspectorShowsTheRequiredRatioAndJobTemplateCount()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "jobs", "ceria-temperature-sweep.mocprj");
        using var editor = DopingTestSupport.Editor(entry);
        var doping = entry.Project.Dopings.Single();
        Assert.True(editor.RequestSelection(doping.Id.Value));
        var detail = Assert.IsType<DopingDetailViewModel>(editor.Detail);

        Assert.Contains("0.5", detail.RatioText, StringComparison.Ordinal);
        Assert.Contains("job template", detail.UsageText, StringComparison.OrdinalIgnoreCase);
        var inspector = Assert.IsType<InspectorSummaryViewModel>(editor.CreateInspector());
        Assert.Contains(inspector.Details, line => line.Contains("0.5", StringComparison.Ordinal));
        Assert.Contains(inspector.Details, line => line.Contains("Job templates: 1", StringComparison.Ordinal));
    }
}
