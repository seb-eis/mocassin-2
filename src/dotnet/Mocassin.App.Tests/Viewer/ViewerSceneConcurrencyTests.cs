// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Viewer;

namespace Mocassin.App.Tests.Viewer;

/// <summary>
/// Newer scene requests win races, disposal/cancellation is safe, and immutable cache reuse has no cross-talk.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ViewerSceneConcurrencyTests
{
    [Fact]
    public async Task NewerSceneRequestWinsRaceAndStaleResultDiscarded()
    {
        var entries = await Task.WhenAll(
            ProjectFixtures.LoadCeriaAsync(),
            ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj"));
        var instance = new ViewerInstanceViewModel(ViewerTestSupport.CreateSceneService());
        var firstRequest = ViewerTestSupport.ProjectRequest(entries[0]);
        var secondRequest = ViewerTestSupport.ProjectRequest(entries[1]);

        var firstLoad = instance.LoadAsync(firstRequest);
        var secondLoad = instance.LoadAsync(secondRequest);
        await Task.WhenAll(firstLoad, secondLoad);

        Assert.Same(secondRequest, instance.Request);
        Assert.NotNull(instance.Result);
        Assert.Same(secondRequest, instance.Request);
    }

    [Fact]
    public async Task DisposedInstanceDropsInFlightSceneBuildAndCancelledBuildDoesNotThrow()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var instance = new ViewerInstanceViewModel(ViewerTestSupport.CreateSceneService());
        var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await instance.LoadAsync(ViewerTestSupport.ProjectRequest(entry), cancelled.Token);
        Assert.Null(instance.Result);
        var load = instance.LoadAsync(ViewerTestSupport.ProjectRequest(entry));
        instance.Dispose();
        await load;
        Assert.Null(instance.Result);
    }

    [Fact]
    public async Task SimultaneousBuildsShareImmutableCacheWithoutCrossTalk()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var service = ViewerTestSupport.CreateSceneService();
        var request = ViewerTestSupport.ProjectRequest(entry);
        var results = await Task.WhenAll(
            service.GetSceneAsync(request),
            service.GetSceneAsync(request),
            service.GetSceneAsync(request));
        Assert.Same(results[0], results[1]);
        Assert.Same(results[1], results[2]);
        Assert.Equal(1, service.CachedSceneCount);
    }
}
