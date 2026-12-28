// SPDX-License-Identifier: MIT

using Mocassin.Rendering.Backend.Sessions;

namespace Mocassin.Rendering.Backend;

/// <summary>
/// One acquired backend lease belonging to a render-window session.
/// </summary>
/// <remarks>
/// Disposing a lease is idempotent, disposes the owned backend, releases the lease's budget and admission slot,
/// and raises <see cref="Disposed"/> once. Disposing the last lease of a window session disposes shared session
/// state and releases the shared device pool.
/// </remarks>
public interface IRenderBackendLease : IDisposable
{
    /// <summary>
    /// Gets the unique identifier of this lease.
    /// </summary>
    public Guid LeaseId { get; }

    /// <summary>
    /// Gets the render-window identifier that owns this lease.
    /// </summary>
    public RenderWindowId WindowId { get; }

    /// <summary>
    /// Gets the backend owned by this lease.
    /// </summary>
    public IRenderBackend Backend { get; }

    /// <summary>
    /// Gets a value indicating whether this lease has been disposed.
    /// </summary>
    public bool IsDisposed { get; }

    /// <summary>
    /// Raised once after the lease has been disposed and its backend released.
    /// </summary>
    public event EventHandler? Disposed;
}
