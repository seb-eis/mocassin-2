// SPDX-License-Identifier: MIT

using Mocassin.Rendering.Backend;
using Mocassin.Rendering.Backend.Sessions;

namespace Mocassin.App.Views.Platform;

/// <summary>
/// One window's visible-host admission, budget enforcement, and software fallback policy.
/// </summary>
/// <remarks>
/// At most four visible GPU hosts are admitted per window; full viewers reserve a 500 MB lease budget and embedded
/// previews 48 MB. Admission and release are lock-protected, and acquisition falls back to the software backend
/// when the preferred renderer is unavailable, over the host cap, or fails to lease.
/// </remarks>
internal sealed class ViewerWindowScheduler
{
    private readonly IReadOnlyList<IRenderBackendFactory> factories;
    private readonly RenderSurfacePlatform platform;
    private readonly RenderEnvironment environment;
    private readonly object sync = new();
    private int visibleHosts;
    private int visibleSoftwareHosts;

    /// <summary>
    /// Initializes the scheduler for one window.
    /// </summary>
    public ViewerWindowScheduler(
        IReadOnlyList<IRenderBackendFactory> factories,
        RenderSurfacePlatform platform,
        RenderEnvironment environment)
    {
        this.factories = factories ?? throw new ArgumentNullException(nameof(factories));
        this.platform = platform;
        this.environment = environment ?? throw new ArgumentNullException(nameof(environment));
    }

    /// <summary>Gets the maximum number of visible GPU leases per window.</summary>
    public const int MaximumVisibleHosts = 4;

    /// <summary>Gets the full-viewer GPU budget in bytes.</summary>
    public const int FullBudgetBytes = 500 * 1024 * 1024;

    /// <summary>Gets the embedded-preview GPU budget in bytes.</summary>
    public const int PreviewBudgetBytes = 48 * 1024 * 1024;

    /// <summary>Gets the number of currently admitted visible hosts.</summary>
    public int VisibleHostCount
    {
        get
        {
            lock (sync)
            {
                return visibleHosts + visibleSoftwareHosts;
            }
        }
    }

    /// <summary>Gets the number of visible hosts holding a GPU lease slot.</summary>
    public int VisibleGpuHostCount
    {
        get
        {
            lock (sync)
            {
                return visibleHosts;
            }
        }
    }

    /// <summary>
    /// Acquires one lease through the per-window session, applying budget, admission, and fallback policy.
    /// </summary>
    /// <param name="context">The owning window context.</param>
    /// <param name="surface">The surface platform and dimensions for the host.</param>
    /// <param name="isPreview">Whether the host is a compact embedded preview using the preview budget.</param>
    /// <returns>The acquired lease and effective selection.</returns>
    /// <exception cref="InvalidOperationException">No software fallback could acquire a lease.</exception>
    public AcquiredRenderLease Acquire(
        WindowRenderContext context,
        RenderSurface surface,
        bool isPreview)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(surface);
        var overCap = false;
        lock (sync)
        {
            overCap = visibleHosts >= MaximumVisibleHosts;
        }

        var budget = isPreview ? PreviewBudgetBytes : FullBudgetBytes;
        var selection = overCap
            ? null
            : RenderBackendPolicy.Select(
                new RenderBackendSelectionRequest(platform, factories, environment));
        var windowSession = context.SessionService.GetOrCreate(
            new RenderWindowDescriptor(context.WindowId, platform));
        RenderLeaseResult? result = null;
        if (selection is not null)
        {
            result = windowSession.AcquireLease(selection.Factory, surface, budget);
        }

        if (selection is null || !result!.IsSuccess || result.Lease is null)
        {
            var software = context.Factories
                .Where(static factory => factory.Kind == RenderBackendKind.Software2D)
                .ToList();
            if (software.Count > 0)
            {
                var fallbackFactory = software[0];
                var fallbackSelection = new RenderBackendSelection(
                    fallbackFactory,
                    fallbackFactory.BackendId,
                    fallbackFactory.Kind,
                    overCap ? "VisibleGpuHostCapReached" : result!.ReasonCode ?? "BackendLeaseFailed",
                    platform == RenderSurfacePlatform.MacOS
                        ? "2D projection (software renderer)"
                        : "2D projection (software fallback)",
                    overCap
                        ? "The per-window visible GPU host cap was reached; this host uses the software fallback."
                        : result!.Message ?? "The preferred renderer could not be acquired; the software fallback is active.",
                    platform != RenderSurfacePlatform.MacOS,
                    platform == RenderSurfacePlatform.MacOS);
                result = windowSession.AcquireLease(fallbackFactory, surface, budget);
                if (result.IsSuccess && result.Lease is not null)
                {
                    lock (sync)
                    {
                        if (overCap)
                        {
                            visibleSoftwareHosts++;
                        }
                        else
                        {
                            visibleHosts++;
                        }
                    }

                    return new AcquiredRenderLease(result.Lease, fallbackSelection, !overCap);
                }
            }

            throw new InvalidOperationException(result?.Message ?? "The render backend lease could not be acquired.");
        }

        lock (sync)
        {
            visibleHosts++;
        }

        return new AcquiredRenderLease(result.Lease, selection!);
    }

    /// <summary>
    /// Acquires a software-fallback lease after a previously acquired backend reported device loss or failure.
    /// </summary>
    /// <param name="context">The owning window context.</param>
    /// <param name="surface">The surface platform and dimensions for the host.</param>
    /// <param name="isPreview">Whether the host is a compact embedded preview using the preview budget.</param>
    /// <returns>The acquired software lease and fallback selection.</returns>
    /// <exception cref="InvalidOperationException">
    /// No software factory is registered, the GPU host cap is reached, or the lease cannot be acquired.
    /// </exception>
    public AcquiredRenderLease AcquireSoftwareFallback(
        WindowRenderContext context,
        RenderSurface surface,
        bool isPreview)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(surface);
        var budget = isPreview ? PreviewBudgetBytes : FullBudgetBytes;
        var fallbackFactory = factories.FirstOrDefault(
            static factory => factory.Kind == RenderBackendKind.Software2D)
            ?? throw new InvalidOperationException("No software render backend factory is registered.");
        lock (sync)
        {
            if (visibleHosts >= MaximumVisibleHosts)
            {
                throw new InvalidOperationException("At most four visible GPU viewer hosts are admitted per window.");
            }
        }

        var windowSession = context.SessionService.GetOrCreate(
            new RenderWindowDescriptor(context.WindowId, platform));
        var result = windowSession.AcquireLease(fallbackFactory, surface, budget);
        if (!result.IsSuccess || result.Lease is null)
        {
            throw new InvalidOperationException(result.Message ?? "The software fallback lease could not be acquired.");
        }

        var isPlatformDefault = platform == RenderSurfacePlatform.MacOS;
        var selection = new RenderBackendSelection(
            fallbackFactory,
            fallbackFactory.BackendId,
            fallbackFactory.Kind,
            "BackendRecoveredToSoftwareFallback",
            isPlatformDefault ? "2D projection (software renderer)" : "2D projection (software fallback)",
            isPlatformDefault
                ? "macOS uses the built-in 2D projection renderer; a native Metal renderer is deferred."
                : "The preferred renderer failed; the viewer is using the 2D projection fallback.",
            !isPlatformDefault,
            isPlatformDefault);
        lock (sync)
        {
            visibleHosts++;
        }

        return new AcquiredRenderLease(result.Lease, selection);
    }

    /// <summary>
    /// Releases one visible host admission slot.
    /// </summary>
    /// <param name="countsTowardGpuLimit">Whether the lease held a GPU admission slot.</param>
    public void Release(bool countsTowardGpuLimit = true)
    {
        lock (sync)
        {
            if (countsTowardGpuLimit)
            {
                visibleHosts = Math.Max(0, visibleHosts - 1);
            }
            else
            {
                visibleSoftwareHosts = Math.Max(0, visibleSoftwareHosts - 1);
            }
        }
    }
}

/// <summary>
/// One acquired backend lease and its effective selection.
/// </summary>
/// <param name="Lease">The acquired backend lease owned by the calling host.</param>
/// <param name="Selection">The effective backend selection including fallback metadata.</param>
/// <param name="CountsTowardGpuLimit">Whether releasing the lease frees a GPU host slot rather than a software slot.</param>
internal sealed record AcquiredRenderLease(
    IRenderBackendLease Lease,
    RenderBackendSelection Selection,
    bool CountsTowardGpuLimit = true);
