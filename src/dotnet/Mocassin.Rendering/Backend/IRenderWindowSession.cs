// SPDX-License-Identifier: MIT

using Mocassin.Rendering.Backend.Sessions;

namespace Mocassin.Rendering.Backend;

/// <summary>
/// Per-window render session that shares one device pool and enforces lease, budget, and recovery policy.
/// </summary>
/// <remarks>
/// Every viewer host in one window acquires and disposes an <see cref="IRenderBackendLease"/> through this session.
/// Up to four visible GPU leases are admitted per window within the shared-pool memory budget. Software leases are
/// admitted independently: they do not consume GPU slots or the shared GPU pool budget. Shared GPU state is
/// released when the last GPU-counting lease is released, even while software leases remain. A context loss
/// triggers at most one shared device recreation; a second loss marks the backend unrecoverable so the host can
/// switch to the software fallback. Disposing the session disposes all active leases and shared state.
/// </remarks>
public interface IRenderWindowSession : IDisposable
{
    /// <summary>
    /// Gets the window identifier owned by this session.
    /// </summary>
    public RenderWindowId WindowId { get; }

    /// <summary>
    /// Gets the host platform validated against every acquired surface.
    /// </summary>
    public RenderSurfacePlatform Platform { get; }

    /// <summary>
    /// Gets the number of leases (GPU and software) currently held by this session.
    /// </summary>
    public int ActiveLeaseCount { get; }

    /// <summary>
    /// Gets the total GPU budget in bytes currently reserved by active GPU leases; software leases are excluded.
    /// </summary>
    public long EstimatedGpuBytes { get; }

    /// <summary>
    /// Acquires one lease and initializes its backend for the supplied surface.
    /// </summary>
    /// <param name="factory">The backend factory to invoke.</param>
    /// <param name="surface">The surface platform and dimensions for the lease.</param>
    /// <param name="budgetBytes">The positive GPU memory budget for this lease.</param>
    /// <returns>The acquired lease or a neutral failure result with a reason code and message.</returns>
    public RenderLeaseResult AcquireLease(IRenderBackendFactory factory, RenderSurface surface, int budgetBytes);

    /// <summary>
    /// Raised when any backend in this session reports a status change or device recovery.
    /// </summary>
    public event EventHandler<RenderBackendStatusChangedEventArgs>? StatusChanged;
}
