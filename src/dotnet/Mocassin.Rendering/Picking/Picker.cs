// SPDX-License-Identifier: MIT

#pragma warning disable CS1591 // Public rendering contracts are documented in the design and XML summaries.
using System.Numerics;
using Mocassin.Rendering.Cameras;
using Mocassin.Rendering.Scenes;

namespace Mocassin.Rendering.Picking;

/// <summary>Picker.</summary>
public sealed class Picker
{
    private readonly Scene scene;
    /// <summary>Picker.</summary>
    public Picker(Scene scene) { this.scene = scene ?? throw new ArgumentNullException(nameof(scene)); }

    /// <summary>Pick.</summary>
    public PickResult? Pick(Camera camera, float ndcX, float ndcY, float aspect, PickOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(camera);
        if (options == default)
        {
            options = new PickOptions(true, true, 0f);
        }

        var ray = camera.GetRay(ndcX, ndcY, aspect);
        PickResult? best = null;
        foreach (var node in scene.Nodes)
        {
            if (options.VisibleOnly && !node.IsVisible)
            {
                continue;
            }

            if (options.PickableOnly && !node.IsPickable)
            {
                continue;
            }

            if (node.Kind == SceneNodeKind.Label)
            {
                continue;
            }

            if (node.Instances is { } instances)
            {
                for (var i = 0; i < instances.Instances.Length; i++)
                {
                    var inst = instances.Instances[i];
                    var world = Vector3.Transform(inst.Translation, node.Transform.Matrix);
                    var scale = Math.Max(Math.Max(Math.Abs(inst.Scale.X), Math.Abs(inst.Scale.Y)), Math.Abs(inst.Scale.Z));
                    var radius = Math.Max(node.Bounds.Radius, 0.1f) * scale;
                    var hit = IntersectSphere(ray, world, radius);
                    if (hit is { } t && (best is null || t < best.Distance))
                    {
                        best = new PickResult(inst.Tag ?? node.Tag, node.NodeId, ray.Origin + ray.Direction * t, t, i, node.Kind);
                    }
                }
            }
            else
            {
                var center = Vector3.Transform(node.Bounds.IsEmpty ? Vector3.Zero : node.Bounds.Center, node.Transform.Matrix);
                var radius = Math.Max(node.Bounds.Radius, 0.1f) * Math.Max(1f, node.Transform.Matrix.GetDeterminant() > 0 ? MathF.Pow(MathF.Abs(node.Transform.Matrix.GetDeterminant()), 1f / 3f) : 1f);
                var hit = IntersectSphere(ray, center, radius);
                if (hit is { } t && (best is null || t < best.Distance))
                {
                    best = new PickResult(node.Tag, node.NodeId, ray.Origin + ray.Direction * t, t, 0, node.Kind);
                }
            }
        }
        return best;
    }

    /// <summary>PickAll.</summary>
    public IReadOnlyList<PickResult> PickAll(Camera camera, float ndcX, float ndcY, float aspect, PickOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(camera);
        if (options == default)
        {
            options = new PickOptions(true, true, 0f);
        }

        var results = new List<PickResult>();
        var ray = camera.GetRay(ndcX, ndcY, aspect);
        foreach (var node in scene.Nodes)
        {
            if (!node.IsVisible && options.VisibleOnly || !node.IsPickable && options.PickableOnly)
            {
                continue;
            }

            if (node.Instances is { } instances)
            {
                for (var i = 0; i < instances.Instances.Length; i++)
                {
                    var inst = instances.Instances[i];
                    var world = Vector3.Transform(inst.Translation, node.Transform.Matrix);
                    var scale = Math.Max(Math.Max(Math.Abs(inst.Scale.X), Math.Abs(inst.Scale.Y)), Math.Abs(inst.Scale.Z));
                    if (IntersectSphere(ray, world, Math.Max(node.Bounds.Radius, 0.1f) * scale) is { } t)
                    {
                        results.Add(new PickResult(inst.Tag ?? node.Tag, node.NodeId, ray.Origin + ray.Direction * t, t, i, node.Kind));
                    }
                }
            }
            else
            {
                var center = Vector3.Transform(node.Bounds.IsEmpty ? Vector3.Zero : node.Bounds.Center, node.Transform.Matrix);
                if (IntersectSphere(ray, center, Math.Max(node.Bounds.Radius, 0.1f)) is { } t)
                {
                    results.Add(new PickResult(node.Tag, node.NodeId, ray.Origin + ray.Direction * t, t, 0, node.Kind));
                }
            }
        }
        return results.OrderBy(r => r.Distance).ToList();
    }

    private static float? IntersectSphere(Ray3 ray, Vector3 center, float radius)
    {
        var oc = ray.Origin - center;
        var b = Vector3.Dot(oc, ray.Direction);
        var c = Vector3.Dot(oc, oc) - radius * radius;
        var disc = b * b - c;
        if (disc < 0f)
        {
            return null;
        }

        var sqrt = MathF.Sqrt(disc);
        var t = -b - sqrt;
        if (t < 0f)
        {
            t = -b + sqrt;
        }

        return t >= 0f ? t : null;
    }
}
