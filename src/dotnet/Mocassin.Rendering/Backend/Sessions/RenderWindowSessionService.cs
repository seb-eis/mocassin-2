// SPDX-License-Identifier: MIT

#pragma warning disable CS1591 // Public rendering contracts are documented in the design and XML summaries.
namespace Mocassin.Rendering.Backend.Sessions;
/// <summary>IRenderWindowSessionService.</summary>
public sealed class RenderWindowSessionService : IRenderWindowSessionService
{
    private readonly Dictionary<RenderWindowId, RenderWindowSession> sessions = [];
    private int disposed;
    /// <summary>SessionCount.</summary>
    public int SessionCount => sessions.Count;
    /// <summary>GetOrCreate.</summary>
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
    /// <summary>Destroy.</summary>
    public void Destroy(RenderWindowId windowId)
    {
        if (sessions.Remove(windowId, out var session))
        {
            session.Dispose();
        }
    }
    /// <summary>Dispose.</summary>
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
