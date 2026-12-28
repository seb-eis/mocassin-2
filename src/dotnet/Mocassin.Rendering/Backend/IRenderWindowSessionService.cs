// SPDX-License-Identifier: MIT

using Mocassin.Rendering.Backend.Sessions;

namespace Mocassin.Rendering.Backend;

/// <summary>
/// Registry that owns one <see cref="IRenderWindowSession"/> per render window identifier.
/// </summary>
/// <remarks>
/// The application host keeps one service for its lifetime; windows obtain their session through
/// <see cref="GetOrCreate"/> and may destroy it explicitly. Disposing the service disposes and removes every
/// remaining session.
/// </remarks>
public interface IRenderWindowSessionService : IDisposable
{
    /// <summary>
    /// Gets an existing session or creates a new one for the supplied window descriptor.
    /// </summary>
    /// <param name="window">The window identifier and platform.</param>
    /// <returns>The session associated with the window.</returns>
    public IRenderWindowSession GetOrCreate(RenderWindowDescriptor window);

    /// <summary>
    /// Disposes and removes the session for one window identifier, if present.
    /// </summary>
    /// <param name="windowId">The window identifier to release.</param>
    public void Destroy(RenderWindowId windowId);

    /// <summary>
    /// Gets the number of sessions currently tracked by the service.
    /// </summary>
    public int SessionCount { get; }
}
