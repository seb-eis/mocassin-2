// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Rendering.Cameras;
using Mocassin.Rendering.Scenes;

namespace Mocassin.Rendering.Export;

/// <summary>
/// Deterministic, versioned scene summary data for accessibility and export.
/// </summary>
/// <param name="Version">The summary schema version, currently <c>viewer-scene-summary/1</c>.</param>
/// <param name="Categories">Category counts in ordinal key order.</param>
/// <param name="VisibleCategories">The visible category names in their scene order.</param>
/// <param name="Camera">The serialized camera state.</param>
/// <param name="RenderBox">The serialized fractional render box.</param>
/// <param name="Options">The serialized guide and overlay flags.</param>
/// <param name="RendererMode">The active renderer mode label.</param>
/// <param name="RendererFallbackReason">The fallback reason, or <see langword="null"/> when not in fallback.</param>
public sealed record SceneSummary(
    string Version,
    ImmutableArray<CategoryCount> Categories,
    ImmutableArray<string> VisibleCategories,
    CameraSummary Camera,
    RenderBoxSummary RenderBox,
    CameraOptionsSummary Options,
    string RendererMode,
    string? RendererFallbackReason)
{
    /// <summary>
    /// Builds a scene summary from rendering primitives.
    /// </summary>
    /// <param name="scene">The scene.</param>
    /// <param name="camera">The active camera.</param>
    /// <param name="rendererMode">The active renderer mode label.</param>
    /// <param name="rendererFallbackReason">The fallback reason, if any.</param>
    /// <returns>The deterministic summary with ordinal-sorted category counts.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="scene"/> or <paramref name="camera"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="rendererMode"/> is empty or whitespace.</exception>
    public static SceneSummary From(Scene scene, Camera camera, string rendererMode, string? rendererFallbackReason)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(camera);
        ArgumentException.ThrowIfNullOrWhiteSpace(rendererMode);
        var counts = scene.Nodes
            .Where(static node => node.IsVisible)
            .GroupBy(static node => node.Category, StringComparer.Ordinal)
            .OrderBy(static group => group.Key, StringComparer.Ordinal)
            .Select(static group => new CategoryCount(
                group.Key,
                group.Count(),
                group.Sum(static node => node.Instances?.Instances.Length ?? 1)))
            .ToImmutableArray();
        var visibleCategories = scene.VisibleCategories.IsDefault ? [] : scene.VisibleCategories;
        return new SceneSummary(
            "viewer-scene-summary/1",
            counts,
            visibleCategories,
            new CameraSummary(
                [camera.Position.X, camera.Position.Y, camera.Position.Z],
                [camera.Target.X, camera.Target.Y, camera.Target.Z],
                [camera.Up.X, camera.Up.Y, camera.Up.Z],
                camera.Projection.ToString(),
                camera.FieldOfViewDegrees,
                camera.NearPlane,
                camera.FarPlane),
            new RenderBoxSummary(
                [scene.Box.FractionalMin.X, scene.Box.FractionalMin.Y, scene.Box.FractionalMin.Z],
                [scene.Box.FractionalMax.X, scene.Box.FractionalMax.Y, scene.Box.FractionalMax.Z],
                scene.Box.IsVisible),
            new CameraOptionsSummary(
                scene.Guides.Axes,
                scene.Guides.ViewCube,
                scene.Guides.ScaleBar,
                scene.Guides.RenderBox,
                scene.Guides.SiteLabels,
                scene.Guides.Indices),
            rendererMode,
            rendererFallbackReason);
    }
}

/// <summary>
/// One category occurrence count in a scene summary.
/// </summary>
/// <param name="Category">The category name.</param>
/// <param name="Nodes">The number of visible scene nodes in the category.</param>
/// <param name="Instances">The number of instances or single nodes counted in the category.</param>
public sealed record CategoryCount(string Category, int Nodes, int Instances);

/// <summary>
/// Serialized camera state in scene summary form.
/// </summary>
/// <param name="Position">The camera position as X, Y, Z world coordinates.</param>
/// <param name="Target">The camera target as X, Y, Z world coordinates.</param>
/// <param name="Up">The camera up vector as X, Y, Z world coordinates.</param>
/// <param name="Projection">The projection mode name.</param>
/// <param name="FieldOfViewDegrees">The vertical field of view in degrees.</param>
/// <param name="NearPlane">The near clipping distance.</param>
/// <param name="FarPlane">The far clipping distance.</param>
public sealed record CameraSummary(
    double[] Position,
    double[] Target,
    double[] Up,
    string Projection,
    double FieldOfViewDegrees,
    double NearPlane,
    double FarPlane);

/// <summary>
/// Serialized fractional render box in scene summary form.
/// </summary>
/// <param name="Min">The minimum fractional corner as A, B, C coordinates.</param>
/// <param name="Max">The maximum fractional corner as A, B, C coordinates.</param>
/// <param name="Visible">Whether the render box is visible.</param>
public sealed record RenderBoxSummary(double[] Min, double[] Max, bool Visible);

/// <summary>
/// Serialized guide and overlay flags in scene summary form.
/// </summary>
/// <param name="Axes">Whether the axes triad is shown.</param>
/// <param name="ViewCube">Whether the view cube is shown.</param>
/// <param name="ScaleBar">Whether the scale bar is shown.</param>
/// <param name="RenderBox">Whether the render box is shown.</param>
/// <param name="SiteLabels">Whether site labels are shown.</param>
/// <param name="Indices">Whether position indices are shown.</param>
public sealed record CameraOptionsSummary(
    bool Axes,
    bool ViewCube,
    bool ScaleBar,
    bool RenderBox,
    bool SiteLabels,
    bool Indices);
