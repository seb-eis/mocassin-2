// SPDX-License-Identifier: MIT

#pragma warning disable CS1591 // Public rendering contracts are documented in the design and XML summaries.
using System.Collections.Immutable;
using System.Numerics;
namespace Mocassin.Rendering.Scenes;
/// <summary>Scene.</summary>
public sealed class Scene
{
    /// <summary>Nodes.</summary>
    public required ImmutableArray<SceneNode> Nodes { get; init; }
    /// <summary>Box.</summary>
    public required RenderBox Box { get; init; }
    /// <summary>Lighting.</summary>
    public required Lighting Lighting { get; init; }
    /// <summary>Guides.</summary>
    public SceneGuides Guides { get; init; } = SceneGuides.None;
    /// <summary>Labels.</summary>
    public ImmutableArray<SceneLabel> Labels { get; init; } = [];
    /// <summary>VisibleCategories.</summary>
    public ImmutableArray<string> VisibleCategories { get; init; } = [];
    /// <summary>EstimatedGpuBytes.</summary>
    public long EstimatedGpuBytes { get; init; }
    /// <summary>WithStyleOverrides.</summary>
    public Scene WithStyleOverrides(ViewerStyleOverrides styles)
    {
        ArgumentNullException.ThrowIfNull(styles);
        var nodes = Nodes.Select(node => Apply(node, styles)).ToImmutableArray();
        return new Scene
        {
            Nodes = nodes,
            Box = Box,
            Lighting = Lighting,
            Guides = Guides,
            Labels = Labels,
            VisibleCategories = VisibleCategories,
            EstimatedGpuBytes = EstimatedGpuBytes
        };
    }
    private static SceneNode Apply(SceneNode node, ViewerStyleOverrides styles)
    {
        ViewerObjectStyle? style = null;
        if (node.Tag?.ObjectId is { } id && styles.ByObjectId.TryGetValue(id, out var byId))
        {
            style = byId;
        }
        else if (styles.ByCategory.TryGetValue(node.Category, out var byCategory))
        {
            style = byCategory;
        }

        if (style is null)
        {
            return node;
        }

        var material = node.Material with
        {
            Color = style.Color ?? node.Material.Color,
            Roughness = style.Roughness ?? node.Material.Roughness,
            Metallic = style.Metallic ?? node.Material.Metallic,
            Opacity = style.Opacity ?? node.Material.Opacity,
            Wireframe = style.Wireframe ?? node.Material.Wireframe,
        };
        var instances = node.Instances;
        Matrix4x4 transformMatrix = node.Transform.Matrix;
        if (instances is not null)
        {
            if (style.Color is not null || style.Scale is not null)
            {
                var items = instances.Instances.Select(item =>
                {
                    var changed = item;
                    if (style.Color is { } color)
                    {
                        changed = changed with { Color = color };
                    }

                    if (style.Scale is { } scale)
                    {
                        changed = changed with { Scale = changed.Scale * scale };
                    }

                    return changed;
                }).ToImmutableArray();
                instances = instances with { Instances = items };
            }
        }
        else if (style.Scale is { } scale)
        {
            var center = node.Mesh.Bounds.IsEmpty ? Vector3.Zero : node.Mesh.Bounds.Center;
            var localScale = Matrix4x4.CreateTranslation(-center) *
                Matrix4x4.CreateScale(scale) *
                Matrix4x4.CreateTranslation(center);
            transformMatrix = localScale * node.Transform.Matrix;
        }

        return new SceneNode
        {
            NodeId = node.NodeId,
            Kind = node.Kind,
            Transform = new Transform(transformMatrix),
            Material = material,
            Mesh = node.Mesh,
            Tag = node.Tag,
            IsVisible = style.Visible ?? node.IsVisible,
            IsPickable = node.IsPickable,
            Instances = instances,
            Category = node.Category,
            Bounds = node.Bounds
        };
    }
}
