// SPDX-License-Identifier: MIT

#pragma warning disable CS1591 // Public rendering contracts are documented in the design and XML summaries.
using Mocassin.Rendering.Backend.Sessions;

namespace Mocassin.Rendering.Backend;
/// <summary>IDisposable.</summary>
public interface IRenderBackendLease : IDisposable
{
    public Guid LeaseId { get; }
    public RenderWindowId WindowId { get; }
    public IRenderBackend Backend { get; }
    public bool IsDisposed { get; }
    public event EventHandler? Disposed;
}
