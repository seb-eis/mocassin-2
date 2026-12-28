// SPDX-License-Identifier: MIT

#pragma warning disable CS1591 // Public rendering contracts are documented in the design and XML summaries.
using Mocassin.Rendering.Backend.Sessions;

namespace Mocassin.Rendering.Backend;
/// <summary>IRenderBackendCreateContext.</summary>
public interface IRenderBackendCreateContext
{
    public RenderWindowId WindowId { get; }
    public RenderSurfacePlatform Platform { get; }
    public int BudgetBytes { get; }
}
