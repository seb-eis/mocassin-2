// SPDX-License-Identifier: MIT

using Mocassin.Rendering.Scenes;

namespace Mocassin.App.ViewModels.Viewer;

/// <summary>
/// Shared project-object selection bus used by viewers, editors, the tree, and the inspector.
/// </summary>
/// <remarks>
/// Used for the full viewer's host-level synchronization only; embedded previews keep their selection local.
/// Publishes equality-suppressed changes and may be invoked from the UI thread.
/// </remarks>
internal interface IProjectObjectSelection
{
    /// <summary>
    /// Gets the current selected tag, if any.
    /// </summary>
    public SceneTag? Current { get; }

    /// <summary>
    /// Raised when the selection changes.
    /// </summary>
    public event EventHandler<SceneTag?>? SelectionChanged;

    /// <summary>
    /// Publishes one selected tag. Null clears the selection.
    /// </summary>
    public void Publish(SceneTag? tag);
}

/// <summary>
/// Default equality-suppressed project-object selection bus.
/// </summary>
internal sealed class ProjectObjectSelection : IProjectObjectSelection
{
    private SceneTag? current;

    /// <inheritdoc />
    public SceneTag? Current => current;

    /// <inheritdoc />
    public event EventHandler<SceneTag?>? SelectionChanged;

    /// <inheritdoc />
    public void Publish(SceneTag? tag)
    {
        if (Equals(current, tag))
        {
            return;
        }

        current = tag;
        SelectionChanged?.Invoke(this, tag);
    }
}
