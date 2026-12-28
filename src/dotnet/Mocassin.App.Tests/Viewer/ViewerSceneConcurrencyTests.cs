// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Viewer;
using Mocassin.App.ViewModels.Viewer.Scene;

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
    public async Task CancelledSceneBuildIsNotCachedAndHonorsCallerToken()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var builder = new BlockingSceneBuilder();
        var service = new ViewerSceneService(builder);
        var request = ViewerTestSupport.ProjectRequest(entry);
        using var cancellation = new CancellationTokenSource();
        var pending = service.GetSceneAsync(request, cancellation.Token);
        await builder.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Equal(0, service.CachedSceneCount);
        builder.Release();
        var retry = await service.GetSceneAsync(request).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.NotNull(retry.Scene);
        Assert.Equal(2, builder.Calls);
        Assert.Equal(1, service.CachedSceneCount);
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

    private sealed class BlockingSceneBuilder : ViewerSceneBuilder
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Calls { get; private set; }
        public void Release() => gate.TrySetResult();

        public override async Task<ViewerSceneResult> BuildAsync(
            ViewerSceneRequest request,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            Started.TrySetResult();
            await gate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            return await base.BuildAsync(request, cancellationToken).ConfigureAwait(false);
        }
    }
}
