// SPDX-License-Identifier: MIT

#pragma warning disable CS1591 // Public rendering contracts are documented in the design and XML summaries.
using Mocassin.Rendering.Backend.Sessions;

namespace Mocassin.Rendering.Backend;
/// <summary>IDisposable.</summary>
public interface IRenderWindowSessionService : IDisposable
{
    public IRenderWindowSession GetOrCreate(RenderWindowDescriptor window);
    public void Destroy(RenderWindowId windowId);
    public int SessionCount { get; }
}
