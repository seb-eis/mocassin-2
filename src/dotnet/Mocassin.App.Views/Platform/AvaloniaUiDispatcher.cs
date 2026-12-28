// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Threading;
using Mocassin.App.ViewModels.Shell;

namespace Mocassin.App.Views.Platform;

/// <summary>
/// Avalonia implementation of the UI-thread dispatcher boundary.
/// </summary>
/// <remarks>
/// The dispatcher is taken from the live <see cref="Application"/> rather than the static
/// <see cref="Dispatcher.UIThread"/> getter. Reading <c>Dispatcher.UIThread</c> when no UI dispatcher exists creates
/// one on the calling thread, so a non-dispatched test or background host call would claim the UI dispatcher for an
/// arbitrary thread. When there is no application there is no UI thread to marshal to, and dispatch falls back to
/// running inline on the caller.
/// </remarks>
internal sealed class AvaloniaUiDispatcher : IUiDispatcher
{
    private static Dispatcher? GetDispatcher() => Application.Current?.Dispatcher;

    /// <inheritdoc />
    public bool IsOnUiThread => GetDispatcher()?.CheckAccess() ?? false;

    /// <inheritdoc />
    public void Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        var dispatcher = GetDispatcher();
        if (dispatcher is null)
        {
            action();
            return;
        }

        dispatcher.Post(action);
    }

    /// <inheritdoc />
    public Task InvokeAsync(Action action, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        var dispatcher = GetDispatcher();
        if (dispatcher is null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            action();
            return Task.CompletedTask;
        }

        return dispatcher.InvokeAsync(action, DispatcherPriority.Normal, cancellationToken).GetTask();
    }

    /// <inheritdoc />
    public Task<T> InvokeAsync<T>(Func<T> function, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(function);
        var dispatcher = GetDispatcher();
        if (dispatcher is null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(function());
        }

        return dispatcher.InvokeAsync(function, DispatcherPriority.Normal, cancellationToken).GetTask();
    }
}
