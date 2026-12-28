// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Viewer.Overlay;
using Mocassin.App.ViewModels.Viewer.Scene;

namespace Mocassin.App.Tests.Viewer;

/// <summary>
/// Deterministic overlay primitives for labels, guides, selection markers, and legend rows.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ViewerOverlayModelTests
{
    [Fact]
    public async Task OverlayIsDeterministicAndContainsLabelsAxesSelectionAndLegend()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var presentation = ViewerScenePresentation.Embedded with
        {
            Mode = ViewerSceneMode.Full,
            ShowLabels = true,
            ShowIndices = true,
            ShowAxes = true,
            ShowScaleBar = true,
        };
        var result = await ViewerTestSupport.CreateSceneService().GetSceneAsync(
            ViewerTestSupport.ProjectRequest(entry, presentation));
        var instance = ViewerTestSupport.CreateLoadedInstance(entry);
        var tag = result.Scene!.Nodes.First(static node => node.Category == "Atom").Instances!.Instances[0].Tag!;
        var selection = new Mocassin.App.ViewModels.Viewer.ViewerSelection([tag], tag);
        var first = ViewerOverlayBuilder.Build(
            result.Scene,
            instance.Camera,
            800,
            600,
            selection,
            presentation,
            result.Energy,
            "2D projection (software renderer)",
            result);
        var second = ViewerOverlayBuilder.Build(
            result.Scene,
            instance.Camera,
            800,
            600,
            selection,
            presentation,
            result.Energy,
            "2D projection (software renderer)",
            result);

        Assert.Equal(first.Texts.ToArray(), second.Texts.ToArray());
        Assert.Equal(first.Lines.ToArray(), second.Lines.ToArray());
        Assert.Equal(first.Markers.ToArray(), second.Markers.ToArray());
        Assert.Equal(first.Legend.ToArray(), second.Legend.ToArray());
        Assert.NotEmpty(first.Texts);
        Assert.NotEmpty(first.Lines);
        Assert.Contains(first.Markers, static marker => marker.Kind == "selection");
        Assert.Contains(first.Legend, static row => row.Label == "Renderer");
        Assert.Contains(first.Texts, text => text.Priority >= 40);
        Assert.Contains(first.Texts, text => text.Text == "View cube");
        Assert.False(first.Lines.IsDefaultOrEmpty);
    }
}
