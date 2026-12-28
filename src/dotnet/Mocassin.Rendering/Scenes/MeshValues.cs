// SPDX-License-Identifier: MIT

#pragma warning disable CS1591 // Public rendering contracts are documented in the design and XML summaries.

using System.Collections.Immutable;
using System.Numerics;

namespace Mocassin.Rendering.Scenes;

/// <summary>MeshKind.</summary>
public enum MeshKind { UnitSphere, UnitCylinder, UnitArrow, Polygon, LineSegment, ImpostorSphere }
/// <summary>MeshKey.</summary>
public sealed record MeshKey(MeshKind Kind, int SubdivisionLevel);
/// <summary>MeshVertex.</summary>
public sealed record MeshVertex(Vector3 Position, Vector3 Normal, Vector2 Uv);
/// <summary>Mesh.</summary>
public sealed record Mesh(MeshKey Key, MeshKind Kind, int SubdivisionLevel, ImmutableArray<MeshVertex> Vertices,
    ImmutableArray<int> Indices, Bounds3 Bounds);
/// <summary>InstanceTransform.</summary>
public sealed record InstanceTransform(Vector3 Translation, Quaternion Rotation, Vector3 Scale, RenderColor? Color = null,
    SceneTag? Tag = null);
/// <summary>InstanceBuffer.</summary>
public sealed record InstanceBuffer(MeshKey MeshKey, ImmutableArray<InstanceTransform> Instances, bool IsStatic = true);

/// <summary>MeshFactory.</summary>
public static class MeshFactory
{
    /// <summary>Create.</summary>
    public static Mesh Create(MeshKind kind, int subdivisionLevel = 1)
    {
        var level = Math.Clamp(subdivisionLevel, 0, 4);
        return kind switch
        {
            MeshKind.LineSegment => Line(),
            MeshKind.UnitCylinder => Cylinder(level),
            MeshKind.UnitArrow => Arrow(level),
            MeshKind.Polygon => Polygon(),
            MeshKind.ImpostorSphere => Impostor(),
            _ => Sphere(level),
        };
    }

    private static Mesh Sphere(int level)
    {
        var segments = level == 0 ? 6 : Math.Min(24, 8 + (level * 4));
        var rings = Math.Max(4, segments / 2);
        var vertices = ImmutableArray.CreateBuilder<MeshVertex>();
        var indices = ImmutableArray.CreateBuilder<int>();
        for (var ring = 0; ring <= rings; ring++)
        {
            var phi = MathF.PI * ring / rings;
            var y = MathF.Cos(phi);
            var radius = MathF.Sin(phi);
            for (var segment = 0; segment <= segments; segment++)
            {
                var theta = 2f * MathF.PI * segment / segments;
                var normal = new Vector3(radius * MathF.Cos(theta), y, radius * MathF.Sin(theta));
                vertices.Add(new MeshVertex(normal, normal, new Vector2((float)segment / segments, (float)ring / rings)));
            }
        }

        for (var ring = 0; ring < rings; ring++)
        {
            for (var segment = 0; segment < segments; segment++)
            {
                var a = (ring * (segments + 1)) + segment;
                var b = a + segments + 1;
                indices.Add(a);
                indices.Add(b);
                indices.Add(a + 1);
                indices.Add(a + 1);
                indices.Add(b);
                indices.Add(b + 1);
            }
        }

        var kind = level == 0 ? MeshKind.ImpostorSphere : MeshKind.UnitSphere;
        return new Mesh(new MeshKey(kind, level), kind, level, vertices.ToImmutable(), indices.ToImmutable(),
            new Bounds3(-Vector3.One, Vector3.One));
    }

    private static Mesh Cylinder(int level)
    {
        var segments = level == 0 ? 6 : Math.Min(20, 8 + (level * 3));
        var vertices = ImmutableArray.CreateBuilder<MeshVertex>();
        var indices = ImmutableArray.CreateBuilder<int>();
        for (var segment = 0; segment <= segments; segment++)
        {
            var theta = 2f * MathF.PI * segment / segments;
            var normal = new Vector3(0f, MathF.Cos(theta), MathF.Sin(theta));
            vertices.Add(new MeshVertex(new Vector3(-0.5f, normal.Y, normal.Z), normal, new Vector2((float)segment / segments, 0f)));
            vertices.Add(new MeshVertex(new Vector3(0.5f, normal.Y, normal.Z), normal, new Vector2((float)segment / segments, 1f)));
        }

        for (var segment = 0; segment < segments; segment++)
        {
            var a = segment * 2;
            indices.Add(a);
            indices.Add(a + 2);
            indices.Add(a + 1);
            indices.Add(a + 1);
            indices.Add(a + 2);
            indices.Add(a + 3);
        }

        return new Mesh(new MeshKey(MeshKind.UnitCylinder, level), MeshKind.UnitCylinder, level,
            vertices.ToImmutable(), indices.ToImmutable(),
            new Bounds3(new Vector3(-0.5f, -1f, -1f), new Vector3(0.5f, 1f, 1f)));
    }

    private static Mesh Arrow(int level)
    {
        var cylinder = Cylinder(level);
        var vertices = cylinder.Vertices.ToBuilder();
        var indices = cylinder.Indices.ToBuilder();
        var baseIndex = vertices.Count;
        vertices.Add(new MeshVertex(new Vector3(1f, 0f, 0f), Vector3.UnitX, new Vector2(1f, 0.5f)));
        vertices.Add(new MeshVertex(new Vector3(0.55f, 0.7f, 0f), Vector3.UnitX, new Vector2(0.75f, 0f)));
        vertices.Add(new MeshVertex(new Vector3(0.55f, -0.7f, 0f), Vector3.UnitX, new Vector2(0.75f, 1f)));
        indices.Add(baseIndex);
        indices.Add(baseIndex + 1);
        indices.Add(baseIndex + 2);
        return new Mesh(new MeshKey(MeshKind.UnitArrow, level), MeshKind.UnitArrow, level,
            vertices.ToImmutable(), indices.ToImmutable(), new Bounds3(new Vector3(-0.5f), new Vector3(1f)));
    }

    private static Mesh Polygon()
    {
        var vertices = ImmutableArray.Create(
            new MeshVertex(new Vector3(0f, 0f, 0f), Vector3.UnitZ, new Vector2(0.5f, 0.5f)),
            new MeshVertex(new Vector3(1f, 0f, 0f), Vector3.UnitZ, new Vector2(1f, 0.5f)),
            new MeshVertex(new Vector3(0.5f, 0.866f, 0f), Vector3.UnitZ, new Vector2(0.5f, 1f)));
        return new Mesh(new MeshKey(MeshKind.Polygon, 1), MeshKind.Polygon, 1, vertices,
            [0, 1, 2], new Bounds3(Vector3.Zero, new Vector3(1f, 0.866f, 0f)));
    }

    private static Mesh Line()
    {
        var vertices = ImmutableArray.Create(
            new MeshVertex(new Vector3(-0.5f, 0f, 0f), Vector3.UnitY, Vector2.Zero),
            new MeshVertex(new Vector3(0.5f, 0f, 0f), Vector3.UnitY, Vector2.UnitX));
        return new Mesh(new MeshKey(MeshKind.LineSegment, 1), MeshKind.LineSegment, 1, vertices,
            [0, 1], new Bounds3(new Vector3(-0.5f, 0f, 0f), new Vector3(0.5f, 0f, 0f)));
    }

    private static Mesh Impostor() => Sphere(0);
}
