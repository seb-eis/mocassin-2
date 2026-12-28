// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Numerics;

namespace Mocassin.Rendering.Scenes;

/// <summary>
/// Canonical unit-mesh kind used by renderers, pickers, and mesh caching.
/// </summary>
public enum MeshKind
{
    /// <summary>Unit sphere centered at the origin with radius one in local units.</summary>
    UnitSphere,

    /// <summary>Unit cylinder with axis along X from -0.5 to 0.5 and radius one in Y/Z.</summary>
    UnitCylinder,

    /// <summary>Unit arrow along +X from -0.5 to 1 with a cylindrical shaft and a triangular head.</summary>
    UnitArrow,

    /// <summary>Unit triangle in the XY plane with vertices (0,0,0), (1,0,0), and (0.5, 0.866, 0).</summary>
    Polygon,

    /// <summary>Unit line segment along X from -0.5 to 0.5.</summary>
    LineSegment,

    /// <summary>Lowest-subdivision sphere intended for impostor or reduced-quality drawing.</summary>
    ImpostorSphere,
}

/// <summary>
/// Cache key for one mesh kind and subdivision level.
/// </summary>
/// <param name="Kind">The canonical mesh kind.</param>
/// <param name="SubdivisionLevel">The clamped subdivision level in 0..4.</param>
public sealed record MeshKey(MeshKind Kind, int SubdivisionLevel);

/// <summary>
/// One mesh vertex in local mesh coordinates.
/// </summary>
/// <param name="Position">The vertex position in the canonical mesh's local unit.</param>
/// <param name="Normal">The unit vertex normal in local space.</param>
/// <param name="Uv">The texture coordinate used for basic material shading.</param>
public sealed record MeshVertex(Vector3 Position, Vector3 Normal, Vector2 Uv);

/// <summary>
/// Immutable triangle or line mesh geometry in canonical local coordinates.
/// </summary>
/// <param name="Key">The cache key identifying the kind and subdivision level.</param>
/// <param name="Kind">The mesh kind.</param>
/// <param name="SubdivisionLevel">The clamped subdivision level.</param>
/// <param name="Vertices">The mesh vertices.</param>
/// <param name="Indices">Triangle or line-segment index buffer; line meshes use pairs.</param>
/// <param name="Bounds">The local axis-aligned bounds used for culling and picking.</param>
public sealed record Mesh(MeshKey Key, MeshKind Kind, int SubdivisionLevel, ImmutableArray<MeshVertex> Vertices,
    ImmutableArray<int> Indices, Bounds3 Bounds);

/// <summary>
/// One per-instance local transform and optional color/tag override.
/// </summary>
/// <param name="Translation">The local translation applied before the node transform.</param>
/// <param name="Rotation">The local rotation applied before translation.</param>
/// <param name="Scale">The local non-uniform scale applied before rotation.</param>
/// <param name="Color">The optional per-instance color override.</param>
/// <param name="Tag">The optional per-instance tag override used by picking and selection.</param>
public sealed record InstanceTransform(Vector3 Translation, Quaternion Rotation, Vector3 Scale, RenderColor? Color = null,
    SceneTag? Tag = null);

/// <summary>
/// Instanced geometry buffer sharing one mesh and key across optional per-instance transforms.
/// </summary>
/// <param name="MeshKey">The key of the mesh drawn for every instance.</param>
/// <param name="Instances">The per-instance transforms and optional overrides.</param>
/// <param name="IsStatic">Whether the instances are expected to remain static for backend caching.</param>
public sealed record InstanceBuffer(MeshKey MeshKey, ImmutableArray<InstanceTransform> Instances, bool IsStatic = true);

/// <summary>
/// Deterministic factory for canonical unit meshes shared by the software and Vulkan backends.
/// </summary>
public static class MeshFactory
{
    /// <summary>
    /// Creates a canonical unit mesh for a kind and clamped subdivision level.
    /// </summary>
    /// <param name="kind">The mesh kind to create.</param>
    /// <param name="subdivisionLevel">The requested subdivision level, clamped to 0..4.</param>
    /// <returns>The deterministic immutable mesh and its cache key.</returns>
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
