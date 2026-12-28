// SPDX-License-Identifier: MIT

#pragma warning disable CS1591 // Public rendering contracts are documented in the design and XML summaries.
using Mocassin.Rendering.Backend.Sessions;

namespace Mocassin.Rendering.Backend;
/// <summary>IRenderBackendFactory.</summary>
public interface IRenderBackendFactory
{
    public string BackendId { get; }
    public RenderBackendKind Kind { get; }
    public int Priority { get; }
    public RenderBackendProbe Probe(RenderEnvironment environment);
    public IRenderBackend Create(IRenderBackendCreateContext context);
}
