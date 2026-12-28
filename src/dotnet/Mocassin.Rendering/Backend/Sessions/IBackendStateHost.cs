// SPDX-License-Identifier: MIT

#pragma warning disable CS1591 // Internal host seam for session-shared render state.

namespace Mocassin.Rendering.Backend.Sessions;

internal interface IBackendStateHost
{
    public T GetOrCreateState<T>(string key, Func<T> factory) where T : class, IDisposable;
}
