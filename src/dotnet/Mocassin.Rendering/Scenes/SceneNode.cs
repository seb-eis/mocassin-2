// SPDX-License-Identifier: MIT

namespace Mocassin.Rendering.Scenes;

/// <summary>
/// One drawable scene node combining a local transform, material, mesh, optional instances, and typing metadata.
/// </summary>
public sealed class SceneNode
{
    /// <summary>
    /// Gets the stable node identifier unique within its scene.
    /// </summary>
    public required string NodeId { get; init; }

    /// <summary>
    /// Gets the semantic node kind used by renderers, picking, and overlays.
    /// </summary>
    public SceneNodeKind Kind { get; init; }

    /// <summary>
    /// Gets the world transform applied to the mesh, or as the node-level transform for instanced geometry.
    /// </summary>
    public Transform Transform { get; init; } = Transform.Identity;

    /// <summary>
    /// Gets the material used when no per-instance color overrides it.
    /// </summary>
    public required Material Material { get; init; }

    /// <summary>
    /// Gets the canonical unit mesh drawn by this node.
    /// </summary>
    public required Mesh Mesh { get; init; }

    /// <summary>
    /// Gets the optional typed tag used by picking, selection, and navigation.
    /// </summary>
    public SceneTag? Tag { get; init; }

    /// <summary>
    /// Gets a value indicating whether the node is visible; invisible nodes are skipped by renderers and picking.
    /// </summary>
    public bool IsVisible { get; init; } = true;

    /// <summary>
    /// Gets a value indicating whether the node participates in CPU ray picking.
    /// </summary>
    public bool IsPickable { get; init; } = true;

    /// <summary>
    /// Gets the optional instanced geometry buffer; when present, the node's mesh is drawn once per instance.
    /// </summary>
    public InstanceBuffer? Instances { get; init; }

    /// <summary>
    /// Gets the category name used for grouping, visibility filtering, and style overrides.
    /// </summary>
    public string Category { get; init; } = "General";

    /// <summary>
    /// Gets the world-space axis-aligned bounds used for culling and spatial indexing.
    /// </summary>
    public Bounds3 Bounds { get; init; }
}
