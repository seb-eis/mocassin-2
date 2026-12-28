// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Rendering.Scenes;

namespace Mocassin.App.ViewModels.Viewer;

/// <summary>
/// The typed selection and hover state of one viewer instance.
/// </summary>
/// <param name="Tags">The selected tags in click order.</param>
/// <param name="Hovered">The currently hovered tag, if any.</param>
internal sealed record ViewerSelection(
    ImmutableArray<SceneTag> Tags,
    SceneTag? Hovered)
{
    /// <summary>
    /// Gets the empty selection.
    /// </summary>
    public static ViewerSelection Empty { get; } = new([], null);

    /// <summary>
    /// Gets the primary selected tag, if any.
    /// </summary>
    public SceneTag? Primary => Tags.IsDefaultOrEmpty ? null : Tags[^1];

    /// <summary>
    /// Gets a value indicating whether a tag is selected.
    /// </summary>
    public bool Contains(SceneTag? tag) => tag is not null && !Tags.IsDefaultOrEmpty && Tags.Contains(tag);
}
