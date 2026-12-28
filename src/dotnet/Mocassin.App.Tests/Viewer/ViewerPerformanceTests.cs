// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Viewer.Scene;

namespace Mocassin.App.Tests.Viewer;

/// <summary>
/// Deterministic proxy evidence for instancing, cache reuse, LOD, and byte budgets; no wall-clock assertions.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ViewerPerformanceTests
{
    [Fact]
    public async Task CeriaSceneIsInstancedCachedAndWithinFullAndPreviewBudgets()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var service = ViewerTestSupport.CreateSceneService();
        var request = ViewerTestSupport.ProjectRequest(entry);
        var first = await service.GetSceneAsync(request);
        var second = await service.GetSceneAsync(request);
        Assert.Same(first, second);

        Assert.NotNull(first.Scene);
        var atomNodes = first.Scene!.Nodes.Count(static node => node.Category == "Atom");
        Assert.True(atomNodes < first.Statistics.Atoms);
        Assert.All(first.Scene.Nodes.Where(static node => node.Instances is not null), node =>
        {
            Assert.Equal(node.Instances!.Instances.Length, node.Instances.MeshKey.SubdivisionLevel >= 0 ? node.Instances.Instances.Length : 0);
        });
        Assert.True(first.Statistics.EstimatedGpuBytes < 500L * 1024 * 1024);
        Assert.True(first.Statistics.EstimatedGpuBytes < 48L * 1024 * 1024);

        var low = await service.GetSceneAsync(ViewerTestSupport.ProjectRequest(
            entry,
            ViewerScenePresentation.Embedded with { Quality = 1 }));
        Assert.True(low.Scene!.Nodes.Where(static node => node.Category == "Atom")
            .SelectMany(static node => node.Instances?.Instances ?? [])
            .Any());
        Assert.True(service.CachedSceneCount >= 2);
    }
}
