// SPDX-License-Identifier: MIT

namespace Mocassin.Rendering.Backend.Sessions;

/// <summary>
/// Window-session lease that owns one backend, releases its budget and admission slot on disposal, and notifies
/// the owning session exactly once.
/// </summary>
internal sealed class RenderBackendLease : IRenderBackendLease
{
    private readonly RenderWindowSession session;
    private int disposed;

    /// <summary>
    /// Initializes a lease for one backend owned by a render-window session.
    /// </summary>
    /// <param name="session">The session that tracks this lease.</param>
    /// <param name="backend">The backend owned by the lease.</param>
    /// <param name="budgetBytes">The GPU budget reserved by the lease.</param>
    /// <param name="countsTowardGpuLimit">Whether the lease consumes a visible GPU slot and shared GPU pool budget.</param>
    public RenderBackendLease(
        RenderWindowSession session,
        IRenderBackend backend,
        int budgetBytes,
        bool countsTowardGpuLimit = true)
    {
        this.session = session;
        Backend = backend;
        LeaseId = Guid.NewGuid();
        WindowId = session.WindowId;
        BudgetBytes = budgetBytes;
        CountsTowardGpuLimit = countsTowardGpuLimit;
    }

    /// <inheritdoc />
    public Guid LeaseId { get; }

    /// <inheritdoc />
    public RenderWindowId WindowId { get; }

    /// <inheritdoc />
    public IRenderBackend Backend { get; }

    /// <summary>
    /// Gets the GPU budget in bytes reserved by this lease.
    /// </summary>
    internal int BudgetBytes { get; }

    /// <summary>
    /// Gets a value indicating whether this lease consumes a GPU admission slot and shared GPU pool budget.
    /// </summary>
    internal bool CountsTowardGpuLimit { get; }

    /// <inheritdoc />
    public bool IsDisposed => Volatile.Read(ref disposed) != 0;

    /// <inheritdoc />
    public event EventHandler? Disposed;

    /// <summary>
    /// Disposes the owned backend, releases the lease from its window session, and raises <see cref="Disposed"/>.
    /// Repeated calls are no-ops.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
        {
            return;
        }

        try
        {
            Backend.Dispose();
        }
        finally
        {
            session.Release(this);
            Disposed?.Invoke(this, EventArgs.Empty);
        }
    }
}
