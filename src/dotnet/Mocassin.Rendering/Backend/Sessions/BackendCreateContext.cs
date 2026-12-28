// SPDX-License-Identifier: MIT

namespace Mocassin.Rendering.Backend.Sessions;

/// <summary>
/// Internal create context bound to one render-window session, exposing the session's shared-state host to
/// backends created under a lease.
/// </summary>
internal sealed class BackendCreateContext : IRenderBackendCreateContext, IBackendStateHost
{
    private readonly RenderWindowSession session;

    /// <summary>
    /// Initializes a create context bound to one render-window session.
    /// </summary>
    /// <param name="session">The owning window session that holds shared state.</param>
    /// <param name="windowId">The render-window identifier.</param>
    /// <param name="platform">The host platform for the session.</param>
    /// <param name="budgetBytes">The GPU budget reserved for the new lease.</param>
    public BackendCreateContext(RenderWindowSession session, RenderWindowId windowId, RenderSurfacePlatform platform, int budgetBytes)
    {
        this.session = session;
        WindowId = windowId;
        Platform = platform;
        BudgetBytes = budgetBytes;
    }

    /// <inheritdoc />
    public RenderWindowId WindowId { get; }

    /// <inheritdoc />
    public RenderSurfacePlatform Platform { get; }

    /// <inheritdoc />
    public int BudgetBytes { get; }

    /// <inheritdoc />
    public T GetOrCreateState<T>(string key, Func<T> factory) where T : class, IDisposable => session.GetOrCreateState(key, factory);
}
