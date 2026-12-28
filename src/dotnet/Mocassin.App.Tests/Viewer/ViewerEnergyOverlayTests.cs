// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Viewer.Overlay;
using Mocassin.App.ViewModels.Viewer.Scene;

namespace Mocassin.App.Tests.Viewer;

/// <summary>
/// Parameterization overlay values, deterministic overlay legend, and unavailable/stale overlay behavior.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ViewerEnergyOverlayTests
{
    [Fact]
    public async Task TemplateOverlayExposesEnergyBoundsAndLegendRows()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var template = entry.Project.Parameterizations.Single();
        var presentation = ViewerScenePresentation.Embedded with
        {
            ShowTransitions = false,
            ShowPairs = true,
            ShowClusters = true,
            Overlay = new ViewerEnergyOverlayOptions(true, template.Id.Value, template.Name),
        };
        var result = await ViewerTestSupport.CreateSceneService().GetSceneAsync(
            ViewerTestSupport.ProjectRequest(entry, presentation));

        Assert.NotNull(result.Energy);
        Assert.True(result.Energy!.MinimumEnergyEv <= result.Energy.MaximumEnergyEv);
        Assert.NotNull(result.Scene);
        var overlay = ViewerOverlayBuilder.Build(
            result.Scene,
            ViewerTestSupport.CreateLoadedInstance(entry).Camera,
            640,
            480,
            result: result,
            energy: result.Energy,
            rendererMode: "2D projection (software renderer)");
        Assert.Contains(overlay.Legend, static row => row.Label == "Energy");
        Assert.Contains(overlay.Legend, static row => row.Label == "Renderer");
        Assert.Contains(overlay.Legend, static row => row.Label == "Occupancy");
        Assert.Contains("eV", overlay.Legend.Single(row => row.Label == "Energy").Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnknownOrStaleTemplateKeepsGeometryAndReportsUnavailableOverlay()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var missingId = Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5f01");
        var result = await ViewerTestSupport.CreateSceneService().GetSceneAsync(
            ViewerTestSupport.ProjectRequest(entry, templateId: missingId));

        Assert.NotNull(result.Scene);
        Assert.Null(result.Energy);
        Assert.True(result.Scene!.Nodes.Any(static node => node.Category == "Atom"));
        Assert.NotEmpty(result.Warnings);
        Assert.NotEmpty(result.Diagnostics);
    }
}
