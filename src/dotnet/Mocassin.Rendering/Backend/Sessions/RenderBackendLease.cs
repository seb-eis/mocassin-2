// SPDX-License-Identifier: MIT

#pragma warning disable CS1591 // Public rendering contracts are documented in the design and XML summaries.
namespace Mocassin.Rendering.Backend.Sessions;

internal sealed class RenderBackendLease : IRenderBackendLease
{
    private readonly RenderWindowSession session;
    private int disposed;
    /// <summary>RenderBackendLease.</summary>
    public RenderBackendLease(RenderWindowSession session, IRenderBackend backend, int budgetBytes)
    { this.session = session; Backend = backend; LeaseId = Guid.NewGuid(); WindowId = session.WindowId; BudgetBytes = budgetBytes; }
    /// <summary>LeaseId.</summary>
    public Guid LeaseId { get; }
    /// <summary>WindowId.</summary>
    public RenderWindowId WindowId { get; }
    /// <summary>Backend.</summary>
    public IRenderBackend Backend { get; }
    internal int BudgetBytes { get; }
    /// <summary>IsDisposed.</summary>
    public bool IsDisposed => Volatile.Read(ref disposed) != 0;
    /// <summary>Disposed.</summary>
    public event EventHandler? Disposed;
    /// <summary>Dispose.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
        {
            return;
        }

        try { Backend.Dispose(); } finally { session.Release(this); Disposed?.Invoke(this, EventArgs.Empty); }
    }
}
