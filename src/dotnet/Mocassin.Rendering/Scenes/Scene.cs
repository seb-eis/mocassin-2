// SPDX-License-Identifier: MIT

#pragma warning disable CS1591 // Public rendering contracts are documented in the design and XML summaries.
using System.Collections.Immutable;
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
        var transform = style.Scale is { } scale
            ? new Transform(node.Transform.Matrix * System.Numerics.Matrix4x4.CreateScale(scale))
            : node.Transform;
        return new SceneNode
        {
            NodeId = node.NodeId,
            Kind = node.Kind,
            Transform = transform,
            Material = material,
            Mesh = node.Mesh,
            Tag = node.Tag,
            IsVisible = style.Visible ?? node.IsVisible,
            IsPickable = node.IsPickable,
            Instances = node.Instances,
            Category = node.Category,
            Bounds = node.Bounds
        };
    }
}
