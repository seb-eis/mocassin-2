// SPDX-License-Identifier: MIT

namespace Mocassin.Rendering.Backend.Sessions;

/// <summary>
/// Internal host seam that lets backends created in one window share disposable device state (such as the
/// Vulkan device pool) through the owning render-window session.
/// </summary>
internal interface IBackendStateHost
{
    /// <summary>
    /// Gets an existing shared state for <paramref name="key"/> or creates and stores it with
    /// <paramref name="factory"/>.
    /// </summary>
    /// <typeparam name="T">The disposable state type.</typeparam>
    /// <param name="key">The stable state key within the window session.</param>
    /// <param name="factory">The factory invoked when no matching state exists.</param>
    /// <returns>The shared state instance.</returns>
    public T GetOrCreateState<T>(string key, Func<T> factory) where T : class, IDisposable;
}
