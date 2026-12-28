// SPDX-License-Identifier: MIT

namespace Mocassin.Rendering.Backend.Sessions;

/// <summary>
/// Default in-memory registry of per-window render sessions.
/// </summary>
public sealed class RenderWindowSessionService : IRenderWindowSessionService
{
    private readonly Dictionary<RenderWindowId, RenderWindowSession> sessions = [];
    private int disposed;

    /// <summary>
    /// Gets the number of render-window sessions currently tracked by the service.
    /// </summary>
    public int SessionCount => sessions.Count;

    /// <summary>
    /// Gets the existing session for a window or creates and tracks a new session.
    /// </summary>
    /// <param name="window">The window identifier and platform.</param>
    /// <returns>The session associated with the window.</returns>
    /// <exception cref="ObjectDisposedException">The service has been disposed.</exception>
    public IRenderWindowSession GetOrCreate(RenderWindowDescriptor window)
    {
        ArgumentNullException.ThrowIfNull(window);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
        if (!sessions.TryGetValue(window.WindowId, out var session))
        {
            session = new RenderWindowSession(window);
            sessions.Add(window.WindowId, session);
        }

        return session;
    }

    /// <summary>
    /// Removes and disposes the session for one window identifier, if it exists.
    /// </summary>
    /// <param name="windowId">The window identifier to release.</param>
    public void Destroy(RenderWindowId windowId)
    {
        if (sessions.Remove(windowId, out var session))
        {
            session.Dispose();
        }
    }

    /// <summary>
    /// Disposes all tracked sessions and clears the registry. Repeated calls are no-ops.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
        {
            return;
        }

        foreach (var session in sessions.Values)
        {
            session.Dispose();
        }

        sessions.Clear();
    }
}
