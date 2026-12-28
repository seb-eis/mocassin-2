// SPDX-License-Identifier: MIT

using System.Numerics;
using Mocassin.Rendering.Cameras;
using Mocassin.Rendering.Scenes;

namespace Mocassin.Rendering.Picking;

/// <summary>
/// Deterministic CPU ray picker over scene primitives with a bounding-volume hierarchy.
/// </summary>
/// <remarks>
/// Construct the picker once for an immutable scene. Label nodes are never pickable. Sphere, impostor sphere,
/// cylinder, arrow, polygon, line-segment, and bounds primitives use analytic intersection in local space and
/// respect instance transforms; hits are sorted nearest-first and honor <see cref="PickOptions"/> visibility and
/// pickability filters.
/// </remarks>
public sealed class Picker
{
    private readonly Scene scene;
    private readonly Primitive[] primitives;
    private readonly BvhNode[] nodes;
    private int lastVisitedPrimitives;

    /// <summary>
    /// Builds a picker for one immutable scene.
    /// </summary>
    /// <param name="scene">The scene to pick against.</param>
    public Picker(Scene scene)
    {
        this.scene = scene ?? throw new ArgumentNullException(nameof(scene));
        primitives = BuildPrimitives();
        nodes = BuildHierarchy(primitives);
    }

    /// <summary>Gets the number of leaf primitives tested by the most recent pick (BVH pruning diagnostic).</summary>
    internal int LastVisitedPrimitives => Volatile.Read(ref lastVisitedPrimitives);

    /// <summary>
    /// Picks the closest topmost primitive hit by a camera ray.
    /// </summary>
    /// <param name="camera">The camera used to build the world ray.</param>
    /// <param name="ndcX">The horizontal normalized device coordinate in -1..1.</param>
    /// <param name="ndcY">The vertical normalized device coordinate in -1..1, positive up.</param>
    /// <param name="aspect">The viewport width divided by height.</param>
    /// <param name="options">Optional visibility, pickability, and tolerance filters.</param>
    /// <returns>The nearest hit, or <see langword="null"/> when the ray hits nothing.</returns>
    public PickResult? Pick(Camera camera, float ndcX, float ndcY, float aspect, PickOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(camera);
        if (options == default)
        {
            options = new PickOptions(true, true, 0f);
        }

        var ray = camera.GetRay(ndcX, ndcY, aspect);
        var best = FindClosest(ray, options, stopAfterFirst: false);
        return best;
    }

    /// <summary>
    /// Returns every primitive hit by a camera ray sorted from nearest to farthest.
    /// </summary>
    /// <param name="camera">The camera used to build the world ray.</param>
    /// <param name="ndcX">The horizontal normalized device coordinate in -1..1.</param>
    /// <param name="ndcY">The vertical normalized device coordinate in -1..1, positive up.</param>
    /// <param name="aspect">The viewport width divided by height.</param>
    /// <param name="options">Optional visibility, pickability, and tolerance filters.</param>
    /// <returns>All hits ordered by increasing distance along the ray.</returns>
    public IReadOnlyList<PickResult> PickAll(Camera camera, float ndcX, float ndcY, float aspect, PickOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(camera);
        if (options == default)
        {
            options = new PickOptions(true, true, 0f);
        }

        var ray = camera.GetRay(ndcX, ndcY, aspect);
        var results = new List<PickResult>();
        if (nodes.Length == 0)
        {
            Volatile.Write(ref lastVisitedPrimitives, 0);
            return results;
        }

        var visited = 0;
        var stack = new Stack<int>();
        stack.Push(0);
        while (stack.Count > 0)
        {
            var nodeIndex = stack.Pop();
            ref readonly var node = ref nodes[nodeIndex];
            if (!IntersectsBounds(ray, node.Bounds))
            {
                continue;
            }

            if (node.Left < 0)
            {
                for (var index = node.Start; index < node.Start + node.Count; index++)
                {
                    visited++;
                    var primitive = primitives[index];
                    if (!IsEligible(primitive, options))
                    {
                        continue;
                    }

                    if (Intersect(ray, primitive, options.NormalizedRadius, out var t))
                    {
                        results.Add(CreateResult(primitive, ray, t));
                    }
                }

                continue;
            }

            stack.Push(node.Right);
            stack.Push(node.Left);
        }

        Volatile.Write(ref lastVisitedPrimitives, visited);
        return results.OrderBy(static result => result.Distance).ToList();
    }

    private PickResult? FindClosest(Ray3 ray, PickOptions options, bool stopAfterFirst)
    {
        if (nodes.Length == 0)
        {
            return null;
        }

        PickResult? best = null;
        var visited = 0;
        var stack = new Stack<int>();
        stack.Push(0);
        while (stack.Count > 0)
        {
            var nodeIndex = stack.Pop();
            ref readonly var node = ref nodes[nodeIndex];
            if (!IntersectsBounds(ray, node.Bounds))
            {
                continue;
            }

            if (node.Left < 0)
            {
                for (var index = node.Start; index < node.Start + node.Count; index++)
                {
                    visited++;
                    var primitive = primitives[index];
                    if (!IsEligible(primitive, options))
                    {
                        continue;
                    }

                    if (!Intersect(ray, primitive, options.NormalizedRadius, out var t))
                    {
                        continue;
                    }

                    if (best is null || t < best.Distance)
                    {
                        best = CreateResult(primitive, ray, t);
                        if (stopAfterFirst)
                        {
                            return best;
                        }
                    }
                }

                continue;
            }

            stack.Push(node.Right);
            stack.Push(node.Left);
        }

        Volatile.Write(ref lastVisitedPrimitives, visited);
        return best;
    }

    private static bool IsEligible(Primitive primitive, PickOptions options)
    {
        if (primitive.Node.Kind == SceneNodeKind.Label)
        {
            return false;
        }

        if (options.VisibleOnly && !primitive.Node.IsVisible)
        {
            return false;
        }

        return !options.PickableOnly || primitive.Node.IsPickable;
    }

    private static PickResult CreateResult(Primitive primitive, Ray3 ray, float distance)
    {
        var worldPoint = ray.Origin + (ray.Direction * distance);
        return new PickResult(
            primitive.Tag,
            primitive.Node.NodeId,
            worldPoint,
            distance,
            primitive.InstanceIndex,
            primitive.Node.Kind);
    }

    private Primitive[] BuildPrimitives()
    {
        var entries = new List<Primitive>();
        foreach (var node in scene.Nodes)
        {
            if (node.Kind == SceneNodeKind.Label)
            {
                continue;
            }

            if (node.Instances is { } instances)
            {
                for (var index = 0; index < instances.Instances.Length; index++)
                {
                    var instance = instances.Instances[index];
                    var matrix = Matrix4x4.CreateScale(instance.Scale) *
                        Matrix4x4.CreateFromQuaternion(instance.Rotation) *
                        Matrix4x4.CreateTranslation(instance.Translation) *
                        node.Transform.Matrix;
                    entries.Add(CreatePrimitive(
                        node,
                        instance.Tag ?? node.Tag,
                        index,
                        matrix,
                        instance.Color ?? node.Material.Color));
                }
            }
            else
            {
                entries.Add(CreatePrimitive(
                    node,
                    node.Tag,
                    0,
                    node.Transform.Matrix,
                    node.Material.Color));
            }
        }

        return [.. entries];
    }

    private static Primitive CreatePrimitive(
        SceneNode node,
        SceneTag? tag,
        int instanceIndex,
        Matrix4x4 matrix,
        RenderColor color)
    {
        var localBounds = node.Mesh.Bounds.IsEmpty
            ? new Bounds3(new Vector3(-0.5f), new Vector3(0.5f))
            : node.Mesh.Bounds;
        var bounds = TransformBounds(localBounds, matrix);
        var radius = Math.Max(0.01f, Math.Max(
            Vector3.TransformNormal(Vector3.UnitX, matrix).Length(),
            Math.Max(
                Vector3.TransformNormal(Vector3.UnitY, matrix).Length(),
                Vector3.TransformNormal(Vector3.UnitZ, matrix).Length())));
        return new Primitive(node, tag, instanceIndex, matrix, InvertOrIdentity(matrix), bounds, radius);
    }

    private static Bounds3 TransformBounds(Bounds3 local, Matrix4x4 matrix)
    {
        var bounds = Bounds3.Empty;
        for (var index = 0; index < 8; index++)
        {
            var corner = new Vector3(
                (index & 1) == 0 ? local.Min.X : local.Max.X,
                (index & 2) == 0 ? local.Min.Y : local.Max.Y,
                (index & 4) == 0 ? local.Min.Z : local.Max.Z);
            bounds = bounds.Include(Vector3.Transform(corner, matrix));
        }

        return bounds;
    }

    private static Matrix4x4 InvertOrIdentity(Matrix4x4 matrix) =>
        Matrix4x4.Invert(matrix, out var inverse) ? inverse : Matrix4x4.Identity;

    private static BvhNode[] BuildHierarchy(Primitive[] entries)
    {
        if (entries.Length == 0)
        {
            return [];
        }

        var indices = Enumerable.Range(0, entries.Length).ToArray();
        var nodes = new List<BvhNode>(entries.Length * 2);
        BuildNode(indices, 0, entries.Length, entries, nodes);
        var ordered = indices.Select(index => entries[index]).ToArray();
        Array.Copy(ordered, entries, entries.Length);
        return [.. nodes];
    }

    private static int BuildNode(int[] indices, int start, int count, Primitive[] entries, List<BvhNode> nodes)
    {
        var bounds = Bounds3.Empty;
        for (var index = start; index < start + count; index++)
        {
            bounds = bounds.Include(entries[indices[index]].Bounds);
        }

        var nodeIndex = nodes.Count;
        nodes.Add(new BvhNode(bounds, start, count, -1, -1));
        if (count <= 4)
        {
            return nodeIndex;
        }

        var extent = bounds.Size;
        var axis = extent.X >= extent.Y && extent.X >= extent.Z ? 0 : extent.Y >= extent.Z ? 1 : 2;
        Array.Sort(indices, start, count, Comparer<int>.Create((left, right) =>
        {
            var a = entries[left].Bounds.Center;
            var b = entries[right].Bounds.Center;
            return (axis switch { 0 => a.X.CompareTo(b.X), 1 => a.Y.CompareTo(b.Y), _ => a.Z.CompareTo(b.Z) });
        }));
        var leftCount = count / 2;
        var left = BuildNode(indices, start, leftCount, entries, nodes);
        var right = BuildNode(indices, start + leftCount, count - leftCount, entries, nodes);
        nodes[nodeIndex] = nodes[nodeIndex] with { Left = left, Right = right };
        return nodeIndex;
    }

    private static bool Intersect(Ray3 ray, Primitive primitive, float normalizedRadius, out float distance)
    {
        var tolerance = Math.Max(0f, normalizedRadius);
        var kind = primitive.Node.Mesh.Kind;
        if (kind is MeshKind.UnitSphere or MeshKind.ImpostorSphere)
        {
            return IntersectLocalSphere(ray, primitive, tolerance, out distance);
        }

        if (kind == MeshKind.LineSegment || primitive.Node.Mesh.Indices.Length == 2)
        {
            return IntersectWorldSegment(ray, primitive, tolerance, out distance);
        }

        return kind switch
        {
            MeshKind.UnitCylinder => IntersectLocalCylinder(ray, primitive, -0.5f, 0.5f, 1f, tolerance, out distance),
            MeshKind.UnitArrow => IntersectLocalCylinder(ray, primitive, -0.5f, 1f, 1f, tolerance, out distance),
            MeshKind.Polygon => IntersectLocalPolygon(ray, primitive, tolerance, out distance),
            _ => IntersectLocalBounds(ray, primitive, out distance),
        };
    }

    private static bool IntersectLocalSphere(Ray3 ray, Primitive primitive, float tolerance, out float distance)
    {
        var origin = Vector3.Transform(ray.Origin, primitive.Inverse);
        var direction = Vector3.TransformNormal(ray.Direction, primitive.Inverse);
        var radius = 1f + (2f * tolerance);
        var a = Vector3.Dot(direction, direction);
        var b = 2f * Vector3.Dot(origin, direction);
        var c = Vector3.Dot(origin, origin) - (radius * radius);
        var discriminant = (b * b) - (4f * a * c);
        if (discriminant < 0f || MathF.Abs(a) < 1e-9f)
        {
            distance = 0f;
            return false;
        }

        var root = MathF.Sqrt(discriminant);
        var t0 = (-b - root) / (2f * a);
        var t1 = (-b + root) / (2f * a);
        var t = t0 >= 0f ? t0 : t1;
        if (t < 0f)
        {
            distance = 0f;
            return false;
        }

        distance = t;
        return true;
    }

    private static bool IntersectWorldSegment(Ray3 ray, Primitive primitive, float tolerance, out float distance)
    {
        var start = Vector3.Transform(new Vector3(-0.5f, 0f, 0f), primitive.Matrix);
        var end = Vector3.Transform(new Vector3(0.5f, 0f, 0f), primitive.Matrix);
        var axis = end - start;
        var length = axis.Length();
        if (length < 1e-6f)
        {
            distance = 0f;
            return false;
        }

        var radius = Math.Max(0.015f, Math.Max(
            Vector3.TransformNormal(Vector3.UnitY, primitive.Matrix).Length(),
            Vector3.TransformNormal(Vector3.UnitZ, primitive.Matrix).Length()));
        radius += tolerance * length;
        if (!ClosestRaySegment(ray, start, end, out var rayT, out var segmentT))
        {
            distance = 0f;
            return false;
        }

        var rayPoint = ray.Origin + (ray.Direction * rayT);
        var segmentPoint = start + (axis * segmentT);
        var distanceToSegment = Vector3.Distance(rayPoint, segmentPoint);
        if (distanceToSegment > radius)
        {
            distance = 0f;
            return false;
        }

        distance = Math.Max(0f, rayT);
        return true;
    }

    private static bool ClosestRaySegment(Ray3 ray, Vector3 start, Vector3 end, out float rayT, out float segmentT)
    {
        var segment = end - start;
        var segmentLengthSquared = segment.LengthSquared();
        if (segmentLengthSquared < 1e-9f)
        {
            rayT = Vector3.Dot(start - ray.Origin, ray.Direction);
            segmentT = 0f;
            return rayT >= 0f;
        }

        var w0 = ray.Origin - start;
        var a = Vector3.Dot(ray.Direction, ray.Direction);
        var b = Vector3.Dot(ray.Direction, segment);
        var c = Vector3.Dot(segment, segment);
        var d = Vector3.Dot(ray.Direction, w0);
        var e = Vector3.Dot(segment, w0);
        var denominator = (a * c) - (b * b);
        rayT = denominator > 1e-8f ? Math.Clamp(((b * e) - (c * d)) / denominator, 0f, float.MaxValue) : 0f;
        segmentT = Math.Clamp(((a * e) - (b * d)) / Math.Max(denominator, 1e-8f), 0f, 1f);
        if (denominator <= 1e-8f)
        {
            rayT = Math.Max(0f, -d / Math.Max(a, 1e-8f));
            segmentT = 0f;
        }

        return rayT >= 0f;
    }

    private static bool IntersectLocalCylinder(
        Ray3 ray,
        Primitive primitive,
        float minX,
        float maxX,
        float radius,
        float tolerance,
        out float distance)
    {
        var origin = Vector3.Transform(ray.Origin, primitive.Inverse);
        var direction = Vector3.TransformNormal(ray.Direction, primitive.Inverse);
        radius *= 1f + (2f * tolerance);
        var a = (direction.Y * direction.Y) + (direction.Z * direction.Z);
        var b = 2f * ((origin.Y * direction.Y) + (origin.Z * direction.Z));
        var c = (origin.Y * origin.Y) + (origin.Z * origin.Z) - (radius * radius);
        var best = float.PositiveInfinity;
        if (a > 1e-9f)
        {
            var discriminant = (b * b) - (4f * a * c);
            if (discriminant >= 0f)
            {
                var root = MathF.Sqrt(discriminant);
                foreach (var t in new[] { (-b - root) / (2f * a), (-b + root) / (2f * a) })
                {
                    if (t >= 0f)
                    {
                        var x = origin.X + (direction.X * t);
                        if (x >= minX && x <= maxX)
                        {
                            best = Math.Min(best, t);
                        }
                    }
                }
            }
        }

        if (MathF.Abs(direction.X) > 1e-8f)
        {
            foreach (var planeX in new[] { minX, maxX })
            {
                var t = (planeX - origin.X) / direction.X;
                if (t < 0f)
                {
                    continue;
                }

                var y = origin.Y + (direction.Y * t);
                var z = origin.Z + (direction.Z * t);
                if ((y * y) + (z * z) <= radius * radius)
                {
                    best = Math.Min(best, t);
                }
            }
        }

        if (float.IsPositiveInfinity(best))
        {
            distance = 0f;
            return false;
        }

        distance = best;
        return true;
    }

    private static bool IntersectLocalPolygon(Ray3 ray, Primitive primitive, float tolerance, out float distance)
    {
        var origin = Vector3.Transform(ray.Origin, primitive.Inverse);
        var direction = Vector3.TransformNormal(ray.Direction, primitive.Inverse);
        var v0 = new Vector3(0f, 0f, 0f);
        var v1 = new Vector3(1f, 0f, 0f);
        var v2 = new Vector3(0.5f, 0.866f, 0f);
        var edge1 = v1 - v0;
        var edge2 = v2 - v0;
        var p = Vector3.Cross(direction, edge2);
        var determinant = Vector3.Dot(edge1, p);
        if (MathF.Abs(determinant) < 1e-7f)
        {
            distance = 0f;
            return false;
        }

        var inverse = 1f / determinant;
        var tvec = origin - v0;
        var u = Vector3.Dot(tvec, p) * inverse;
        var q = Vector3.Cross(tvec, edge1);
        var v = Vector3.Dot(direction, q) * inverse;
        var t = Vector3.Dot(edge2, q) * inverse;
        if (u < -tolerance || v < -tolerance || (u + v) > 1f + tolerance || t < 0f)
        {
            distance = 0f;
            return false;
        }

        distance = t;
        return true;
    }

    private static bool IntersectLocalBounds(Ray3 ray, Primitive primitive, out float distance)
    {
        var origin = Vector3.Transform(ray.Origin, primitive.Inverse);
        var direction = Vector3.TransformNormal(ray.Direction, primitive.Inverse);
        var bounds = primitive.Node.Mesh.Bounds.IsEmpty
            ? new Bounds3(new Vector3(-0.5f), new Vector3(0.5f))
            : primitive.Node.Mesh.Bounds;
        var tMin = 0f;
        var tMax = float.PositiveInfinity;
        for (var axis = 0; axis < 3; axis++)
        {
            var o = axis switch { 0 => origin.X, 1 => origin.Y, _ => origin.Z };
            var d = axis switch { 0 => direction.X, 1 => direction.Y, _ => direction.Z };
            var min = axis switch { 0 => bounds.Min.X, 1 => bounds.Min.Y, _ => bounds.Min.Z };
            var max = axis switch { 0 => bounds.Max.X, 1 => bounds.Max.Y, _ => bounds.Max.Z };
            if (MathF.Abs(d) < 1e-8f)
            {
                if (o < min || o > max)
                {
                    distance = 0f;
                    return false;
                }

                continue;
            }

            var a = (min - o) / d;
            var b = (max - o) / d;
            if (a > b)
            {
                (a, b) = (b, a);
            }

            tMin = MathF.Max(tMin, a);
            tMax = MathF.Min(tMax, b);
            if (tMin > tMax)
            {
                distance = 0f;
                return false;
            }
        }

        distance = tMin;
        return tMax >= 0f;
    }

    private static bool IntersectsBounds(Ray3 ray, Bounds3 bounds)
    {
        if (bounds.IsEmpty)
        {
            return false;
        }

        var tMin = 0f;
        var tMax = float.PositiveInfinity;
        for (var axis = 0; axis < 3; axis++)
        {
            var o = axis switch { 0 => ray.Origin.X, 1 => ray.Origin.Y, _ => ray.Origin.Z };
            var d = axis switch { 0 => ray.Direction.X, 1 => ray.Direction.Y, _ => ray.Direction.Z };
            var min = axis switch { 0 => bounds.Min.X, 1 => bounds.Min.Y, _ => bounds.Min.Z };
            var max = axis switch { 0 => bounds.Max.X, 1 => bounds.Max.Y, _ => bounds.Max.Z };
            if (MathF.Abs(d) < 1e-8f)
            {
                if (o < min || o > max)
                {
                    return false;
                }

                continue;
            }

            var a = (min - o) / d;
            var b = (max - o) / d;
            if (a > b)
            {
                (a, b) = (b, a);
            }

            tMin = MathF.Max(tMin, a);
            tMax = MathF.Min(tMax, b);
            if (tMin > tMax)
            {
                return false;
            }
        }

        return tMax >= 0f;
    }

    /// <summary>
    /// One pickable primitive captured from a scene node or instance with its world bounds and transform.
    /// </summary>
    private readonly record struct Primitive(
        SceneNode Node,
        SceneTag? Tag,
        int InstanceIndex,
        Matrix4x4 Matrix,
        Matrix4x4 Inverse,
        Bounds3 Bounds,
        float Radius);

    /// <summary>
    /// One bounding-volume hierarchy node; negative child indices mark a leaf range in the ordered primitive list.
    /// </summary>
    private readonly record struct BvhNode(
        Bounds3 Bounds,
        int Start,
        int Count,
        int Left,
        int Right);
}
