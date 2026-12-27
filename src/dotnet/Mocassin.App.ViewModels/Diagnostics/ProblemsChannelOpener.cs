// SPDX-License-Identifier: MIT

namespace Mocassin.App.ViewModels.Diagnostics;

/// <summary>
/// App-local bridge that lets editor view models activate the shell-owned Problems console channel.
/// </summary>
internal sealed class ProblemsChannelOpener
{
    private Action? open;

    /// <summary>
    /// Attaches the shell activation action.
    /// </summary>
    /// <param name="action">The action that selects and reveals the Problems channel.</param>
    public void Attach(Action action)
    {
        open = action ?? throw new ArgumentNullException(nameof(action));
    }

    /// <summary>
    /// Activates the Problems channel when the shell has attached.
    /// </summary>
    public void Open() => open?.Invoke();
}
