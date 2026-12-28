// SPDX-License-Identifier: MIT

using Mocassin.Rendering.Backend.Sessions;

namespace Mocassin.Rendering.Backend;

/// <summary>
/// Factory contract for one rendering backend implementation.
/// </summary>
/// <remarks>
/// Factories are registered in a deterministic order and probed by <see cref="RenderBackendPolicy"/>. A factory
/// must be safe to probe without creating a window, swapchain, or persistent device; creation happens only when a
/// session acquires a lease.
/// </remarks>
public interface IRenderBackendFactory
{
    /// <summary>
    /// Gets the stable backend identifier used in selections, diagnostics, and logs.
    /// </summary>
    public string BackendId { get; }

    /// <summary>
    /// Gets the backend kind used for policy and fallback classification.
    /// </summary>
    public RenderBackendKind Kind { get; }

    /// <summary>
    /// Gets the selection priority; higher values are preferred when a backend is available.
    /// </summary>
    public int Priority { get; }

    /// <summary>
    /// Probes whether this backend can run in the supplied environment without creating a persistent device.
    /// </summary>
    /// <param name="environment">The platform and optional environment metadata.</param>
    /// <returns>The probe result with an availability flag, reason code, and detail.</returns>
    public RenderBackendProbe Probe(RenderEnvironment environment);

    /// <summary>
    /// Creates a new uninitialized backend bound to the supplied window-session context.
    /// </summary>
    /// <param name="context">The window id, platform, and lease budget.</param>
    /// <returns>A new backend owned by the caller.</returns>
    public IRenderBackend Create(IRenderBackendCreateContext context);
}
