// SPDX-License-Identifier: MIT

using System.Collections.Concurrent;
using Mocassin.App.ViewModels.Settings;
using Mocassin.App.ViewModels.Viewer.Settings;

using Mocassin.App.ViewModels.Viewer.Scene.Cache;

namespace Mocassin.App.ViewModels.Viewer.Scene;

/// <summary>
/// Shared immutable scene cache and cancellation-aware scene build coordinator.
/// </summary>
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
