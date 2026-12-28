// SPDX-License-Identifier: MIT

namespace Mocassin.Rendering.Scenes;

/// <summary>
/// Overlay guide flags rendered from the active camera and viewport as non-pickable primitives.
/// </summary>
/// <param name="Axes">Whether the axes triad is shown.</param>
/// <param name="ViewCube">Whether the orientation view cube is shown.</param>
/// <param name="ScaleBar">Whether the scale bar is shown.</param>
/// <param name="RenderBox">Whether the render-box frame is shown.</param>
/// <param name="SiteLabels">Whether site labels are shown.</param>
/// <param name="Indices">Whether position indices are shown.</param>
public sealed record SceneGuides(bool Axes = false, bool ViewCube = false, bool ScaleBar = false, bool RenderBox = false,
    bool SiteLabels = false, bool Indices = false)
{
    /// <summary>
    /// Gets the guides configuration with every guide disabled.
    /// </summary>
    public static SceneGuides None { get; } = new();
}
