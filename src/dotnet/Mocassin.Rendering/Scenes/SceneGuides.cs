// SPDX-License-Identifier: MIT

#pragma warning disable CS1591 // Public rendering contracts are documented in the design and XML summaries.
namespace Mocassin.Rendering.Scenes;
/// <summary>SceneGuides.</summary>
public sealed record SceneGuides(bool Axes = false, bool ViewCube = false, bool ScaleBar = false, bool RenderBox = false,
    bool SiteLabels = false, bool Indices = false)
{
    /// <summary>None.</summary>
    public static SceneGuides None { get; } = new();
}
