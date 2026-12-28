// SPDX-License-Identifier: MIT

using System.Runtime.CompilerServices;

using System.Collections.Concurrent;

namespace Mocassin.App.ViewModels.Viewer.Scene;

/// <summary>
/// Shared immutable scene cache and cancellation-aware scene build coordinator.
/// </summary>
internal sealed class ViewerSceneService
{
    private const int maximumCachedScenes = 64;
    private readonly ViewerSceneBuilder builder;
    private readonly ConcurrentDictionary<string, ViewerSceneResult> cache = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Lazy<Task<ViewerSceneResult>>> inflight = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> order = new();

    /// <summary>
    /// Initializes the scene service.
    /// </summary>
    public ViewerSceneService(ViewerSceneBuilder? builder = null)
    {
        this.builder = builder ?? new ViewerSceneBuilder();
    }

    /// <summary>
    /// Gets the number of cached scene results. Intended for diagnostics and tests.
    /// </summary>
    public int CachedSceneCount => cache.Count;

    /// <summary>
    /// Builds or reuses the immutable scene synchronously.
    /// </summary>
    public ViewerSceneResult GetScene(ViewerSceneRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        var key = Key(request);
        if (cache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var lazy = inflight.GetOrAdd(
            key,
            _ => new Lazy<Task<ViewerSceneResult>>(
                () => BuildAndCacheAsync(key, request),
                LazyThreadSafetyMode.ExecutionAndPublication));
        return lazy.Value.GetAwaiter().GetResult();
    }

    /// <summary>
    /// Builds or reuses the immutable scene for a request.
    /// </summary>
    public async Task<ViewerSceneResult> GetSceneAsync(
        ViewerSceneRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        var key = Key(request);
        if (cache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var lazy = inflight.GetOrAdd(
            key,
            _ => new Lazy<Task<ViewerSceneResult>>(
                () => BuildAndCacheAsync(key, request),
                LazyThreadSafetyMode.ExecutionAndPublication));
        return await lazy.Value.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<ViewerSceneResult> BuildAndCacheAsync(string key, ViewerSceneRequest request)
    {
        try
        {
            var result = await builder.BuildAsync(request, CancellationToken.None).ConfigureAwait(false);
            var stored = result with { CacheKey = key };
            cache[key] = stored;
            order.Enqueue(key);
            while (cache.Count > maximumCachedScenes && order.TryDequeue(out var oldest))
            {
                cache.TryRemove(oldest, out _);
            }

            return stored;
        }
        finally
        {
            inflight.TryRemove(key, out _);
        }
    }

    /// <summary>
    /// Clears the shared cache. Intended for diagnostics and tests.
    /// </summary>
    public void ClearCache()
    {
        cache.Clear();
        while (order.TryDequeue(out _))
        {
        }
    }

    private static string Key(ViewerSceneRequest request)
    {
        var extra = request.Source switch
        {
            ProjectSceneSource source => $"{source.Project.Metadata.ProjectId}:{RuntimeHelpers.GetHashCode(source.Project)}:{source.ParameterizationTemplateId}:{source.Occupancy}:{source.Overlay.Enabled}:{source.Overlay.TemplateId}",
            StructureSceneSource source => $"{RuntimeHelpers.GetHashCode(source.PreviewProject)}:{source.Preview.PositionList.Length}:{source.SelectedSiteId}:{string.Join(',', source.HighlightedPositionPs.Order())}",
            TransitionSceneSource source => $"{RuntimeHelpers.GetHashCode(source.Project)}:{source.Transition.Kind}:{source.Transition.Id}:{source.Mode}:{string.Join(',', source.SelectedPathIndices ?? [])}",
            ClusterSceneSource source => $"{RuntimeHelpers.GetHashCode(source.Project)}:{source.ClusterId}:{source.SelectedOffsetIndex}:{source.Preview.Points.Length}",
            EnergyShellSceneSource source => $"{RuntimeHelpers.GetHashCode(source.Project)}:{source.Shell.CenterSiteId}:{source.Shell.Points.Length}:{source.SelectedFilterIndex}:{source.CutoffAngstrom}",
            LatticePreviewSceneSource source => $"{RuntimeHelpers.GetHashCode(source.Project)}:{source.Lattice?.SizeA}x{source.Lattice?.SizeB}x{source.Lattice?.SizeC}:{source.Lattice?.Particles.Length}",
            _ => request.Source.GetType().Name,
        };
        var presentation = request.Presentation;
        var overlay = presentation.Overlay;
        var styleCount = (presentation.StyleOverrides?.ByCategory.Count ?? 0) + (presentation.StyleOverrides?.ByObjectId.Count ?? 0);
        return $"{extra}:{presentation.Mode}:{presentation.ShowCell}:{presentation.ShowAtoms}:{presentation.ShowTransitions}:{presentation.ShowPairs}:{presentation.ShowClusters}:{presentation.ShowLabels}:{presentation.ShowIndices}:{presentation.TransitionPathMode}:{presentation.Quality}:{overlay?.Enabled}:{overlay?.TemplateId}:{styleCount}";
    }
}
