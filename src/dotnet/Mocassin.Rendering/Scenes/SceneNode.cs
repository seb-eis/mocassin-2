// SPDX-License-Identifier: MIT

#pragma warning disable CS1591 // Public rendering contracts are documented in the design and XML summaries.
namespace Mocassin.Rendering.Scenes;
/// <summary>SceneNode.</summary>
public sealed class SceneNode
{
    /// <summary>NodeId.</summary>
    public required string NodeId { get; init; }
    /// <summary>Kind.</summary>
    public SceneNodeKind Kind { get; init; }
    /// <summary>Transform.</summary>
    public Transform Transform { get; init; } = Transform.Identity;
    /// <summary>Material.</summary>
    public required Material Material { get; init; }
    /// <summary>Mesh.</summary>
    public required Mesh Mesh { get; init; }
    /// <summary>Tag.</summary>
    public SceneTag? Tag { get; init; }
    /// <summary>IsVisible.</summary>
    public bool IsVisible { get; init; } = true;
    /// <summary>IsPickable.</summary>
    public bool IsPickable { get; init; } = true;
    /// <summary>Instances.</summary>
    public InstanceBuffer? Instances { get; init; }
    /// <summary>Category.</summary>
    public string Category { get; init; } = "General";
    /// <summary>Bounds.</summary>
    public Bounds3 Bounds { get; init; }
}
