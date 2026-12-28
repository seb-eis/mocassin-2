// SPDX-License-Identifier: MIT

using System.Collections.Concurrent;
using Mocassin.App.ViewModels.Settings;
using Mocassin.App.ViewModels.Viewer.Scene.Cache;
using Mocassin.App.ViewModels.Viewer.Settings;

namespace Mocassin.App.ViewModels.Viewer.Scene;

/// <summary>
/// Shared immutable scene cache and cancellation-aware scene build coordinator.
/// </summary>
/// <remarks>
/// Requests are normalized (embedded previews adopt the app-local embedded quality setting), keyed by
/// deterministic content hashes, deduplicated while in flight, and retained in a bounded 64-entry cache. The
/// service is safe for concurrent lookups; embedded-quality changes are raised when the app-local setting changes.
/// </remarks>
internal sealed class ViewerSceneService
{
    private const int maximumCachedScenes = 64;
    private readonly ViewerSceneBuilder builder;
    private readonly ISettingsService? settingsService;
    private readonly object subscriberSync = new();
    private EventHandler? embeddedQualityChanged;
    private ViewerQualityPreset? lastEmbeddedQuality;
    private readonly ConcurrentDictionary<string, ViewerSceneResult> cache = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Lazy<Task<ViewerSceneResult>>> inflight = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> order = new();

    /// <summary>
    /// Initializes the scene service.
    /// </summary>
    public ViewerSceneService(ViewerSceneBuilder? builder = null, ISettingsService? settingsService = null)
    {
        this.builder = builder ?? new ViewerSceneBuilder();
        this.settingsService = settingsService;
        if (settingsService is not null)
        {
            lastEmbeddedQuality = settingsService.Current.Viewer.EmbeddedPreviewQuality;
            settingsService.Changed += OnSettingsChanged;
        }
    }

    /// <summary>Raised when the app-local embedded-preview quality setting changes.</summary>
    public event EventHandler? EmbeddedQualityChanged
    {
        add
        {
            lock (subscriberSync)
            {
                embeddedQualityChanged += value;
            }
        }

        remove
        {
            lock (subscriberSync)
            {
                embeddedQualityChanged -= value;
            }
        }
    }

    /// <summary>Gets the number of active embedded-quality subscribers. Intended for diagnostics and tests.</summary>
    internal int EmbeddedQualitySubscriberCount
    {
        get
        {
            lock (subscriberSync)
            {
                return embeddedQualityChanged?.GetInvocationList().Length ?? 0;
            }
        }
    }

    /// <summary>
    /// Gets the number of cached scene results. Intended for diagnostics and tests.
    /// </summary>
    public int CachedSceneCount => cache.Count;

    /// <summary>
    /// Builds or reuses the immutable scene synchronously.
    /// </summary>
    /// <param name="request">The scene source, presentation, and selection request.</param>
    /// <param name="cancellationToken">The cancellation token for the initial check and build.</param>
    /// <returns>The cached or newly built immutable scene result.</returns>
    public ViewerSceneResult GetScene(ViewerSceneRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        request = Normalize(request);
        var key = Key(request);
        if (cache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var lazy = inflight.GetOrAdd(
            key,
            _ => new Lazy<Task<ViewerSceneResult>>(
                () => BuildAndCacheAsync(key, request, cancellationToken),
                LazyThreadSafetyMode.ExecutionAndPublication));
        return lazy.Value.GetAwaiter().GetResult();
    }

    /// <summary>
    /// Builds or reuses the immutable scene for a request.
    /// </summary>
    /// <param name="request">The scene source, presentation, and selection request.</param>
    /// <param name="cancellationToken">The cancellation token for the waiter and the shared build.</param>
    /// <returns>The cached or newly built immutable scene result.</returns>
    public async Task<ViewerSceneResult> GetSceneAsync(
        ViewerSceneRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        request = Normalize(request);
        var key = Key(request);
        if (cache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var lazy = inflight.GetOrAdd(
            key,
            _ => new Lazy<Task<ViewerSceneResult>>(
                () => BuildAndCacheAsync(key, request, cancellationToken),
                LazyThreadSafetyMode.ExecutionAndPublication));
        try
        {
            return await lazy.Value.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            RequestCancellation(lazy.Value);
            throw;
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

    /// <summary>
    /// Computes the deterministic content cache key for a request.
    /// </summary>
    /// <param name="request">The scene request to hash.</param>
    /// <returns>The stable cache key string.</returns>
    public static string Key(ViewerSceneRequest request) => ViewerSceneCacheKey.Compute(request);

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        var quality = settings.Viewer.EmbeddedPreviewQuality;
        if (quality == lastEmbeddedQuality)
        {
            return;
        }

        lastEmbeddedQuality = quality;
        EventHandler? handler;
        lock (subscriberSync)
        {
            handler = embeddedQualityChanged;
        }

        handler?.Invoke(this, EventArgs.Empty);
    }

    private ViewerSceneRequest Normalize(ViewerSceneRequest request)
    {
        if (settingsService is null || request.Presentation.Mode != ViewerSceneMode.EmbeddedPreview)
        {
            return request;
        }

        var quality = settingsService.Current.Viewer.EmbeddedPreviewQuality switch
        {
            ViewerQualityPreset.Low => 0,
            ViewerQualityPreset.High => 2,
            _ => 1,
        };
        return request.Presentation.Quality == quality
            ? request
            : request with { Presentation = request.Presentation with { Quality = quality } };
    }

    private async Task<ViewerSceneResult> BuildAndCacheAsync(
        string key,
        ViewerSceneRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = await builder.BuildAsync(request, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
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

    private static void RequestCancellation(Task<ViewerSceneResult> task)
    {
        // WaitAsync only cancels the waiter; the builder observes the linked token passed above. Observe any
        // eventual fault/cancellation so a canceled request never leaves an unobserved task exception.
        _ = task.ContinueWith(
            static completed => _ = completed.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }
}
