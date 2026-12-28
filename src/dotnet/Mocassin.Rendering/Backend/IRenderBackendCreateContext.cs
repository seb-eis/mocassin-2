// SPDX-License-Identifier: MIT

using Mocassin.Rendering.Backend.Sessions;

namespace Mocassin.Rendering.Backend;

/// <summary>
/// Creation context passed to <see cref="IRenderBackendFactory.Create"/> for one render-window session.
/// </summary>
/// <remarks>
/// The context binds the new backend to its owning window session so per-window device pools and other shared
/// state can be reused across every lease in that window.
/// </remarks>
public interface IRenderBackendCreateContext
{
    /// <summary>
    /// Gets the identifier of the render-window session that owns the created backend.
    /// </summary>
    public RenderWindowId WindowId { get; }

    /// <summary>
    /// Gets the host platform for the render-window session.
    /// </summary>
    public RenderSurfacePlatform Platform { get; }

    /// <summary>
    /// Gets the GPU memory budget in bytes for this lease.
    /// </summary>
    public int BudgetBytes { get; }
}
