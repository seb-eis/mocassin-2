// SPDX-License-Identifier: MIT

#pragma warning disable CS1591 // Internal create context bound to one render-window session.

namespace Mocassin.Rendering.Backend.Sessions;

internal sealed class BackendCreateContext : IRenderBackendCreateContext, IBackendStateHost
{
    private readonly RenderWindowSession session;

    public BackendCreateContext(RenderWindowSession session, RenderWindowId windowId, RenderSurfacePlatform platform, int budgetBytes)
    {
        this.session = session;
        WindowId = windowId;
        Platform = platform;
        BudgetBytes = budgetBytes;
    }

    public RenderWindowId WindowId { get; }
    public RenderSurfacePlatform Platform { get; }
    public int BudgetBytes { get; }
    public T GetOrCreateState<T>(string key, Func<T> factory) where T : class, IDisposable => session.GetOrCreateState(key, factory);
}
