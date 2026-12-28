// SPDX-License-Identifier: MIT

#pragma warning disable CS1591 // Public rendering contracts are documented in the design and XML summaries.

using System.Collections.Immutable;
using Mocassin.Rendering.Cameras;
using Mocassin.Rendering.Scenes;


namespace Mocassin.Rendering.Export;

/// <summary>
/// Deterministic, versioned scene summary data for accessibility and export.
/// </summary>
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
    /// <returns>The summary.</returns>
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
/// One category occurrence count.
/// </summary>
public sealed record CategoryCount(string Category, int Nodes, int Instances);

/// <summary>
/// Serialized camera state.
/// </summary>
public sealed record CameraSummary(
    double[] Position,
    double[] Target,
    double[] Up,
    string Projection,
    double FieldOfViewDegrees,
    double NearPlane,
    double FarPlane);

/// <summary>
/// Serialized fractional render box.
/// </summary>
public sealed record RenderBoxSummary(double[] Min, double[] Max, bool Visible);

/// <summary>
/// Serialized guide and overlay flags.
/// </summary>
public sealed record CameraOptionsSummary(
    bool Axes,
    bool ViewCube,
    bool ScaleBar,
    bool RenderBox,
    bool SiteLabels,
    bool Indices);
