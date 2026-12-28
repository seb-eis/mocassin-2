// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using Mocassin.App.ViewModels.Viewer.Scene;
using Mocassin.Packages.Visualization;
using Mocassin.Rendering.Cameras;
using Mocassin.Rendering.Scenes;
using RenderScene = Mocassin.Rendering.Scenes.Scene;

namespace Mocassin.App.ViewModels.Viewer.Overlay;

/// <summary>
/// Pure builder for labels, indices, selection outlines, guides, legend, and hover text.
/// </summary>
internal static class ViewerOverlayBuilder
{
    private const uint selectionColor = 0xFFFFBE46;
    private const uint hoverColor = 0xFF8FD3FF;
    private const uint guideColor = 0xFFB8C0CC;
    private const uint axisXColor = 0xFFE05A5A;
    private const uint axisYColor = 0xFF5AC97A;
    private const uint axisZColor = 0xFF5A8FE0;
    private const uint textColor = 0xFFE6EAF0;
    private const uint mutedColor = 0xFF9AA4B2;

    /// <summary>
    /// Builds a deterministic overlay model for a scene, camera, viewport, and selection.
    /// </summary>
    /// <param name="scene">The render scene, or null to return the empty overlay.</param>
    /// <param name="camera">The active camera, or null to return the empty overlay.</param>
    /// <param name="viewportWidth">The viewport width in pixels; must be positive.</param>
    /// <param name="viewportHeight">The viewport height in pixels; must be positive.</param>
    /// <param name="selection">The current selection and hover state, if any.</param>
    /// <param name="presentation">Optional presentation flags that may enable labels or indices.</param>
    /// <param name="energy">Optional energy snapshot contributing legend rows.</param>
    /// <param name="rendererMode">Optional renderer mode label for the legend.</param>
    /// <param name="result">Optional scene result contributing warnings and occupancy legend rows.</param>
    /// <returns>
    /// The overlay primitives in viewport pixel coordinates, including labels, guides, selection markers,
    /// render-box edges, and legend rows. Live-only hover text is included when a hovered tag has detail.
    /// </returns>
    public static ViewerOverlayModel Build(
        RenderScene? scene,
        Camera? camera,
        int viewportWidth,
        int viewportHeight,
        ViewerSelection? selection = null,
        ViewerScenePresentation? presentation = null,
        ViewerEnergySnapshot? energy = null,
        string? rendererMode = null,
        ViewerSceneResult? result = null)
    {
        if (scene is null || camera is null || viewportWidth <= 0 || viewportHeight <= 0)
        {
            return ViewerOverlayModel.Empty;
        }

        var texts = ImmutableArray.CreateBuilder<ViewerOverlayText>();
        var lines = ImmutableArray.CreateBuilder<ViewerOverlayLine>();
        var markers = ImmutableArray.CreateBuilder<ViewerOverlayMarker>();
        var legend = ImmutableArray.CreateBuilder<ViewerLegendRow>();
        var matrices = camera.GetMatrices(viewportWidth / (float)viewportHeight);
        var guides = scene.Guides;
        var showLabels = guides.SiteLabels || guides.Indices || presentation?.ShowLabels == true || presentation?.ShowIndices == true;
        if (showLabels)
        {
            foreach (var label in scene.Labels.OrderBy(static label => label.Priority).ThenBy(static label => label.Text, StringComparer.Ordinal))
            {
                var anchor = Vector3.Transform(Vector3.Zero, label.Anchor.Matrix);
                if (TryProject(anchor, matrices, viewportWidth, viewportHeight, out var x, out var y))
                {
                    texts.Add(new ViewerOverlayText(x + 6, y - 8, label.Text, textColor, label.Priority));
                }
            }
        }

        if (guides.Axes)
        {
            AddAxes(lines, texts, camera, viewportWidth, viewportHeight);
        }

        if (guides.ScaleBar)
        {
            AddScaleBar(lines, texts, camera, viewportWidth, viewportHeight);
        }

        if (guides.ViewCube)
        {
            AddViewCube(lines, texts, camera, viewportWidth, viewportHeight);
        }

        if (guides.RenderBox && scene.Box.IsVisible)
        {
            AddRenderBox(scene, matrices, lines, viewportWidth, viewportHeight);
        }

        if (selection is not null)
        {
            foreach (var tag in selection.Tags)
            {
                AddTagMarkers(scene, matrices, viewportWidth, viewportHeight, tag, markers, true);
            }

            if (selection.Hovered is { } hovered)
            {
                AddTagMarkers(scene, matrices, viewportWidth, viewportHeight, hovered, markers, false);
                if (!string.IsNullOrWhiteSpace(hovered.Detail))
                {
                    texts.Add(new ViewerOverlayText(12, viewportHeight - 18, $"{hovered.Domain}: {hovered.Detail}", hoverColor, 100));
                }
            }
        }

        legend.Add(new ViewerLegendRow(
            "Renderer",
            rendererMode ?? (result?.UsesDefaultOccupancy == true ? "Default occupancy fallback" : "Ready")));
        foreach (var warning in result?.Warnings.IsDefaultOrEmpty == false ? result.Warnings : [])
        {
            legend.Add(new ViewerLegendRow("Warning", warning));
        }

        if (result?.Lattice is { } lattice)
        {
            legend.Add(new ViewerLegendRow(
                "Occupancy",
                string.Create(CultureInfo.InvariantCulture, $"{lattice.Kind} {lattice.SizeA}×{lattice.SizeB}×{lattice.SizeC}")));
        }

        if (energy is not null)
        {
            legend.Add(new ViewerLegendRow(
                "Energy",
                string.Create(CultureInfo.InvariantCulture, $"{energy.MinimumEnergyEv:0.###} … {energy.MaximumEnergyEv:0.###} eV")));
            legend.Add(new ViewerLegendRow("Zero", "neutral"));
            if (!string.IsNullOrWhiteSpace(energy.TemplateName))
            {
                legend.Add(new ViewerLegendRow("Template", energy.TemplateName));
            }
        }

        return new ViewerOverlayModel(
            viewportWidth,
            viewportHeight,
            texts.ToImmutable(),
            lines.ToImmutable(),
            markers.ToImmutable(),
            legend.ToImmutable());
    }

    private static void AddTagMarkers(
        RenderScene scene,
        CameraMatrices matrices,
        int width,
        int height,
        SceneTag tag,
        ImmutableArray<ViewerOverlayMarker>.Builder markers,
        bool selected)
    {
        foreach (var node in scene.Nodes)
        {
            if (node.Instances is { } instances)
            {
                foreach (var instance in instances.Instances)
                {
                    if (Matches(instance.Tag ?? node.Tag, tag) &&
                        TryProject(Vector3.Transform(instance.Translation, node.Transform.Matrix), matrices, width, height, out var x, out var y))
                    {
                        markers.Add(new ViewerOverlayMarker(x, y, selected ? 12 : 8, selected ? selectionColor : hoverColor, selected ? "selection" : "hover"));
                        return;
                    }
                }
            }
            else if (Matches(node.Tag, tag) && !node.Bounds.IsEmpty &&
                     TryProject(Vector3.Transform(node.Bounds.Center, node.Transform.Matrix), matrices, width, height, out var x, out var y))
            {
                markers.Add(new ViewerOverlayMarker(x, y, selected ? 12 : 8, selected ? selectionColor : hoverColor, selected ? "selection" : "hover"));
                return;
            }
        }
    }

    private static bool Matches(SceneTag? candidate, SceneTag target)
    {
        if (candidate is null)
        {
            return false;
        }

        return Equals(candidate, target) ||
               (target.ObjectId is not null &&
                candidate.ObjectId == target.ObjectId &&
                string.Equals(candidate.Domain, target.Domain, StringComparison.Ordinal));
    }

    private static void AddAxes(
        ImmutableArray<ViewerOverlayLine>.Builder lines,
        ImmutableArray<ViewerOverlayText>.Builder texts,
        Camera camera,
        int width,
        int height)
    {
        var origin = new Vector2(54, height - 54);
        var view = camera.GetMatrices(width / (float)height).View;
        var right = new Vector3(view.M11, view.M21, view.M31);
        var up = new Vector3(view.M12, view.M22, view.M32);
        var axes = new (Vector3 Direction, uint Color, string Label)[]
        {
            (Vector3.UnitX, axisXColor, "a"),
            (Vector3.UnitY, axisYColor, "b"),
            (Vector3.UnitZ, axisZColor, "c"),
        };
        foreach (var (direction, color, label) in axes)
        {
            var screen = new Vector2(Vector3.Dot(direction, right), -Vector3.Dot(direction, up));
            var end = origin + (screen * 28f);
            lines.Add(new ViewerOverlayLine(origin.X, origin.Y, end.X, end.Y, color, 2.0));
            texts.Add(new ViewerOverlayText(end.X + 3, end.Y - 7, label, color, 50));
        }
    }

    private static void AddScaleBar(
        ImmutableArray<ViewerOverlayLine>.Builder lines,
        ImmutableArray<ViewerOverlayText>.Builder texts,
        Camera camera,
        int width,
        int height)
    {
        var distance = Math.Max(Vector3.Distance(camera.Position, camera.Target), 0.1f);
        var fov = MathF.PI * (float)camera.FieldOfViewDegrees / 180f;
        var worldSpan = 2f * distance * MathF.Tan(fov * 0.5f);
        var pixelsPerAngstrom = height / Math.Max(worldSpan, 1e-4f);
        var candidate = 1.0;
        while (candidate * pixelsPerAngstrom < 50)
        {
            candidate *= 2;
        }

        while (candidate * pixelsPerAngstrom > 140 && candidate > 0.01)
        {
            candidate *= 0.5;
        }

        var pixels = (float)(candidate * pixelsPerAngstrom);
        var x0 = width - pixels - 20;
        var y0 = height - 26;
        lines.Add(new ViewerOverlayLine(x0, y0, x0 + pixels, y0, guideColor, 2.0));
        lines.Add(new ViewerOverlayLine(x0, y0 - 4, x0, y0 + 4, guideColor, 2.0));
        lines.Add(new ViewerOverlayLine(x0 + pixels, y0 - 4, x0 + pixels, y0 + 4, guideColor, 2.0));
        texts.Add(new ViewerOverlayText(x0, y0 - 20, string.Create(CultureInfo.InvariantCulture, $"{candidate:0.##} Å"), mutedColor, 40));
    }

    private static void AddViewCube(
        ImmutableArray<ViewerOverlayLine>.Builder lines,
        ImmutableArray<ViewerOverlayText>.Builder texts,
        Camera camera,
        int width,
        int height)
    {
        var matrix = camera.GetMatrices(width / (float)height).View;
        var center = new Vector2(width - 46, 46);
        var corners = new Vector2[8];
        for (var index = 0; index < 8; index++)
        {
            var corner = new Vector3(
                (index & 1) == 0 ? -1 : 1,
                (index & 2) == 0 ? -1 : 1,
                (index & 4) == 0 ? -1 : 1);
            var rotated = Vector3.TransformNormal(corner, matrix);
            corners[index] = center + new Vector2(rotated.X, -rotated.Y) * 14f;
        }

        foreach (var (a, b) in new[]
                 {
                     (0, 1), (0, 2), (0, 4), (1, 3), (1, 5), (2, 3),
                     (2, 6), (3, 7), (4, 5), (4, 6), (5, 7), (6, 7),
                 })
        {
            lines.Add(new ViewerOverlayLine(corners[a].X, corners[a].Y, corners[b].X, corners[b].Y, guideColor, 1.2));
        }

        texts.Add(new ViewerOverlayText(center.X - 12, center.Y + 28, "View cube", mutedColor, 30));
    }

    private static void AddRenderBox(
        RenderScene scene,
        CameraMatrices matrices,
        ImmutableArray<ViewerOverlayLine>.Builder lines,
        int width,
        int height)
    {
        var points = new (double X, double Y)?[8];
        for (var index = 0; index < 8; index++)
        {
            var fractional = new Vector3(
                (index & 1) == 0 ? scene.Box.FractionalMin.X : scene.Box.FractionalMax.X,
                (index & 2) == 0 ? scene.Box.FractionalMin.Y : scene.Box.FractionalMax.Y,
                (index & 4) == 0 ? scene.Box.FractionalMin.Z : scene.Box.FractionalMax.Z);
            var cartesian = Vector3.Transform(fractional, scene.Box.CellBasis);
            if (TryProject(cartesian, matrices, width, height, out var x, out var y))
            {
                points[index] = (x, y);
            }
        }

        foreach (var (a, b) in new[]
                 {
                     (0, 1), (0, 2), (0, 4), (1, 3), (1, 5), (2, 3),
                     (2, 6), (3, 7), (4, 5), (4, 6), (5, 7), (6, 7),
                 })
        {
            if (points[a] is { } start && points[b] is { } end)
            {
                lines.Add(new ViewerOverlayLine(start.X, start.Y, end.X, end.Y, guideColor, 1.0));
            }
        }
    }

    private static bool TryProject(
        Vector3 world,
        CameraMatrices matrices,
        int width,
        int height,
        out double x,
        out double y)
    {
        var clip = Vector4.Transform(new Vector4(world, 1f), matrices.ViewProjection);
        if (clip.W <= 1e-6f)
        {
            x = 0;
            y = 0;
            return false;
        }

        var ndc = new Vector3(clip.X, clip.Y, clip.Z) / clip.W;
        if (ndc.Z < -2f || ndc.Z > 2f || ndc.X < -2f || ndc.X > 2f || ndc.Y < -2f || ndc.Y > 2f)
        {
            x = 0;
            y = 0;
            return false;
        }

        x = (ndc.X * 0.5 + 0.5) * width;
        y = (0.5 - ndc.Y * 0.5) * height;
        return true;
    }
}
