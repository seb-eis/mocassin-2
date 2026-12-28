// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using Mocassin.Core.Geometry;
using Mocassin.Rendering.Scenes;
using Mocassin.Symmetry.Geometry;

namespace Mocassin.App.ViewModels.Viewer.Scene;

/// <summary>
/// Shared palette, color parsing, transform, geometry, and placement helpers for <see cref="ViewerSceneBuilder"/>.
/// </summary>
internal partial class ViewerSceneBuilder
{
    private static readonly RenderColor[] palette =
    [
        new(126, 200, 80),
        new(214, 93, 93),
        new(72, 147, 224),
        new(230, 185, 74),
        new(171, 116, 214),
        new(65, 196, 183),
        new(236, 138, 42),
        new(180, 180, 180),
    ];

    private static readonly RenderColor unstableColor = new(160, 160, 176, 150);
    private static readonly RenderColor highlightColor = new(255, 190, 70);

    private static RenderColor SpeciesColor(string key, int ordinal, bool colorBlindSafe)
    {
        if (colorBlindSafe)
        {
            var cb = new[]
            {
                new RenderColor(0, 114, 178), new RenderColor(213, 94, 0),
                new RenderColor(0, 158, 115), new RenderColor(204, 121, 167),
                new RenderColor(230, 159, 0), new RenderColor(86, 180, 233),
            };
            return cb[Math.Abs(key.Aggregate(23, static (hash, ch) => (hash * 31) + ch)) % cb.Length];
        }

        return palette[Math.Abs(ordinal) % palette.Length];
    }

    private static RenderColor ParseColor(string? color, RenderColor fallback)
    {
        if (string.IsNullOrWhiteSpace(color))
        {
            return fallback;
        }

        var text = color.Trim();
        if (text.StartsWith('#'))
        {
            text = text[1..];
        }
        else
        {
            return text.ToLowerInvariant() switch
            {
                "red" => new RenderColor(214, 64, 64),
                "green" => new RenderColor(86, 176, 86),
                "blue" => new RenderColor(64, 116, 214),
                "white" => new RenderColor(240, 240, 240),
                "black" => new RenderColor(0, 0, 0),
                "gray" or "grey" => new RenderColor(128, 128, 128),
                _ => fallback,
            };
        }

        if ((text.Length is not (6 or 8) || !uint.TryParse(text, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var value)))
        {
            return fallback;
        }

        return text.Length == 8
            ? new RenderColor((byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value)
            : new RenderColor((byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }

    private static Transform SegmentTransform(Vector3 start, Vector3 end, float radius)
    {
        var delta = end - start;
        var length = delta.Length();
        if (length < 1e-5f)
        {
            return Transform.Identity;
        }

        var direction = delta / length;
        var rotation = FromToRotation(Vector3.UnitX, direction);
        var midpoint = (start + end) * 0.5f;
        return Transform.FromTranslationRotationScale(midpoint, rotation, new Vector3(length, radius, radius));
    }

    private static Quaternion FromToRotation(Vector3 from, Vector3 to)
    {
        var dot = Vector3.Dot(from, to);
        if (dot > 0.99999f)
        {
            return Quaternion.Identity;
        }

        if (dot < -0.99999f)
        {
            return Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI);
        }

        var axis = Vector3.Normalize(Vector3.Cross(from, to));
        return Quaternion.CreateFromAxisAngle(axis, MathF.Acos(Math.Clamp(dot, -1f, 1f)));
    }

    private static Matrix4x4 CellMatrix(CellGeometry geometry)
    {
        var a = geometry.A;
        var b = geometry.B;
        var c = geometry.C;
        return new Matrix4x4(
            (float)a.X, (float)a.Y, (float)a.Z, 0f,
            (float)b.X, (float)b.Y, (float)b.Z, 0f,
            (float)c.X, (float)c.Y, (float)c.Z, 0f,
            0f, 0f, 0f, 1f);
    }

    private static Vector3 Cartesian(CellGeometry geometry, Fractional3 fractional)
    {
        var point = geometry.ToCartesian(fractional);
        return new Vector3((float)point.X, (float)point.Y, (float)point.Z);
    }

    private static string StableIdOf(Guid id) => id.ToString("D");
    private static void AddEnergyShell(
        EnergyShellSceneSource source,
        CellGeometry geometry,
        ViewerScenePresentation presentation,
        List<SceneNode> nodes,
        ref Bounds3 bounds,
        StructureContext descriptor,
        List<string> warnings)
    {
        var shell = source.Shell;
        var siteColor = new RenderColor(96, 178, 224);
        var centerPoints = new List<Vector3>();
        var effectiveFilterIndices = source.EffectiveFilterStagedIndices.IsDefault
            ? Enumerable.Range(0, source.EffectiveFilters.Count).ToImmutableArray()
            : source.EffectiveFilterStagedIndices;
        var effectiveFilterSet = effectiveFilterIndices.ToHashSet();
        foreach (var centerP in shell.CenterPs)
        {
            var position = source.Structure.PositionList.FirstOrDefault(candidate => candidate.P == centerP);
            if (position is null)
            {
                continue;
            }

            var point = Cartesian(geometry, position.Fractional);
            centerPoints.Add(point);
            var centerTag = new SceneTag(
                "cellSite",
                shell.CenterSiteId.Value,
                shell.CenterSiteId.Value.ToString("D"),
                "shell:centre");
            nodes.Add(new SceneNode
            {
                NodeId = string.Create(CultureInfo.InvariantCulture, $"shell:center:{centerP}"),
                Kind = SceneNodeKind.Atom,
                Mesh = MeshFactory.Create(MeshKind.UnitSphere, presentation.Quality),
                Material = new Material(siteColor, Preset: MaterialPreset.Highlight),
                Tag = centerTag,
                Transform = new Transform(Matrix4x4.CreateTranslation(point)),
                Category = "Overlay",
                Bounds = new Bounds3(-Vector3.One, Vector3.One),
            });
            bounds = bounds.Include(point - new Vector3(0.45f));
            bounds = bounds.Include(point + new Vector3(0.45f));
        }

        var removedByEffective = 0;
        foreach (var point in shell.Points)
        {
            if (!point.Cartesian.IsFinite)
            {
                continue;
            }

            var world = new Vector3((float)point.Cartesian.X, (float)point.Cartesian.Y, (float)point.Cartesian.Z);
            var selectedFilter = source.SelectedFilterIndex is { } index && point.FilterIndices.Contains(index);
            var effectiveFiltered = point.FilterIndices.Any(effectiveFilterSet.Contains);
            if (effectiveFiltered)
            {
                removedByEffective++;
            }

            var filtered = selectedFilter || effectiveFiltered;
            var color = selectedFilter
                ? new RenderColor(232, 120, 76)
                : effectiveFiltered ? new RenderColor(216, 158, 80) : new RenderColor(102, 196, 130);
            var tag = new SceneTag(
                "cellSite",
                point.SiteId.Value,
                point.SiteId.Value.ToString("D"),
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"shell:centerP:{point.CenterP};distanceAngstrom:{point.DistanceAngstrom:0.###};filtered:{effectiveFiltered};filters:{string.Join(',', point.FilterIndices)};selectedFilter:{selectedFilter};effectiveFilters:{effectiveFilterIndices.Length}"),
                new SceneLocation(point.Offset.A, point.Offset.B, point.Offset.C, point.PartnerP, point.PartnerP, 0));
            nodes.Add(new SceneNode
            {
                NodeId = string.Create(CultureInfo.InvariantCulture, $"shell:point:{point.CenterP}:{point.SiteId.Value}:{point.PartnerP}:{point.Offset}"),
                Kind = SceneNodeKind.Atom,
                Mesh = MeshFactory.Create(MeshKind.UnitSphere, presentation.Quality),
                Material = new Material(color, Opacity: filtered ? 0.55f : 1f, Preset: filtered ? MaterialPreset.Unstable : MaterialPreset.Standard),
                Tag = tag,
                Transform = new Transform(
                    Matrix4x4.CreateTranslation(world) *
                    Matrix4x4.CreateScale(filtered ? 0.22f : 0.3f)),
                Category = "Overlay",
                Bounds = new Bounds3(-Vector3.One, Vector3.One),
            });
            bounds = bounds.Include(world - new Vector3(0.3f));
            bounds = bounds.Include(world + new Vector3(0.3f));
            if (centerPoints.Count > 0)
            {
                var centerIndex = Math.Max(0, Array.IndexOf(shell.CenterPs.ToArray(), point.CenterP));
                var center = centerPoints[Math.Min(centerIndex, centerPoints.Count - 1)];
                var lineMesh = MeshFactory.Create(MeshKind.LineSegment, presentation.Quality);
                AddSegmentNode(
                    nodes,
                    ref bounds,
                    "Overlay",
                    $"shell:link:{point.CenterP}:{point.SiteId.Value}:{point.PartnerP}:{point.Offset}",
                    SceneNodeKind.Bond,
                    center,
                    world,
                    lineMesh,
                    new Material(color, Opacity: filtered ? 0.45f : 0.7f),
                    tag,
                    0.07f * (float)Math.Clamp(presentation.BondRadius, 0.25, 4.0));
            }
        }

        if (effectiveFilterIndices.Length > 0)
        {
            warnings.Add(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Radial shell: {removedByEffective} of {shell.Points.Length} image(s) removed by {effectiveFilterIndices.Length} effective filter(s)."));
        }

        if (centerPoints.Count > 0 && source.CutoffAngstrom > 0)
        {
            var center = centerPoints[0];
            var radius = (float)source.CutoffAngstrom;
            var mesh = MeshFactory.Create(MeshKind.LineSegment, 0);
            var shellMaterial = new Material(new RenderColor(190, 190, 200), Opacity: 0.55f, Preset: MaterialPreset.Wireframe);
            // 3D cutoff shell: three great-circle rings (XY, XZ, YZ) plus the cutoff bounding cube.
            AddShellRing(nodes, mesh, shellMaterial, center, radius, 0, 1, 2, "xy");
            AddShellRing(nodes, mesh, shellMaterial, center, radius, 0, 2, 1, "xz");
            AddShellRing(nodes, mesh, shellMaterial, center, radius, 1, 2, 0, "yz");
            AddCutoffCube(nodes, mesh, shellMaterial, center, radius);
        }
    }

    private static void AddShellRing(
        List<SceneNode> nodes,
        Mesh mesh,
        Material material,
        Vector3 center,
        float radius,
        int axisU,
        int axisV,
        int fixedAxis,
        string name)
    {
        const int segments = 32;
        var previous = RingPoint(0);
        for (var index = 1; index <= segments; index++)
        {
            var current = RingPoint(index);
            nodes.Add(new SceneNode
            {
                NodeId = string.Create(CultureInfo.InvariantCulture, $"shell:cutoff:{name}:{index}"),
                Kind = SceneNodeKind.Polygon,
                Transform = SegmentTransform(previous, current, 0.025f),
                Mesh = mesh,
                Material = material,
                Category = "Overlay",
                IsPickable = false,
                Bounds = new Bounds3(Vector3.Min(previous, current), Vector3.Max(previous, current)),
            });
            previous = current;
        }

        Vector3 RingPoint(int step)
        {
            var angle = MathF.Tau * step / segments;
            var u = MathF.Cos(angle) * radius;
            var v = MathF.Sin(angle) * radius;
            var point = center;
            if (axisU == 0)
            {
                point.X += u;
            }
            else if (axisU == 1)
            {
                point.Y += u;
            }
            else
            {
                point.Z += u;
            }

            if (axisV == 0)
            {
                point.X += v;
            }
            else if (axisV == 1)
            {
                point.Y += v;
            }
            else
            {
                point.Z += v;
            }

            _ = fixedAxis;
            return point;
        }
    }

    private static void AddCutoffCube(List<SceneNode> nodes, Mesh mesh, Material material, Vector3 center, float radius)
    {
        var corners = new Vector3[8];
        for (var index = 0; index < 8; index++)
        {
            corners[index] = center + new Vector3(
                (index & 1) == 0 ? -radius : radius,
                (index & 2) == 0 ? -radius : radius,
                (index & 4) == 0 ? -radius : radius);
        }

        var edges = new (int A, int B)[]
        {
            (0, 1), (0, 2), (0, 4), (1, 3), (1, 5), (2, 3),
            (2, 6), (3, 7), (4, 5), (4, 6), (5, 7), (6, 7),
        };
        var ordinal = 0;
        foreach (var (a, b) in edges)
        {
            nodes.Add(new SceneNode
            {
                NodeId = string.Create(CultureInfo.InvariantCulture, $"shell:cutoff:box:{ordinal++}"),
                Kind = SceneNodeKind.Polygon,
                Transform = SegmentTransform(corners[a], corners[b], 0.02f),
                Mesh = mesh,
                Material = material,
                Category = "Overlay",
                IsPickable = false,
                Bounds = new Bounds3(Vector3.Min(corners[a], corners[b]), Vector3.Max(corners[a], corners[b])),
            });
        }
    }
}
