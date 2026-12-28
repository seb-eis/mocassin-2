// SPDX-License-Identifier: MIT

#pragma warning disable CS1591 // Public rendering contracts are documented in the design and XML summaries.
using Mocassin.Rendering.Backend.Sessions;

namespace Mocassin.Rendering.Backend;
/// <summary>IDisposable.</summary>
public interface IRenderWindowSession : IDisposable
{
    public RenderWindowId WindowId { get; }
    public RenderSurfacePlatform Platform { get; }
    public int ActiveLeaseCount { get; }
    public long EstimatedGpuBytes { get; }
    public RenderLeaseResult AcquireLease(IRenderBackendFactory factory, RenderSurface surface, int budgetBytes);
    public event EventHandler<RenderBackendStatusChangedEventArgs>? StatusChanged;
}
