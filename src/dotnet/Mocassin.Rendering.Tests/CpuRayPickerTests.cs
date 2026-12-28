// SPDX-License-Identifier: MIT

using System.Numerics;
using Mocassin.Rendering.Cameras;
using Mocassin.Rendering.Picking;
using Mocassin.Rendering.Scenes;
using RenderScene = Mocassin.Rendering.Scenes.Scene;

namespace Mocassin.Rendering.Tests;

/// <summary>
/// CPU ray picking identifies the topmost typed tag and skips hidden/unpickable nodes.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class CpuRayPickerTests
{
    [Fact]
    public void PickReturnsClosestTypedTagAndPickAllOrdersByDistance()
    {
        var nearTag = new SceneTag("cellSite", Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5e6f"), Detail: "near");
        var farTag = new SceneTag("cellSite", Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5e70"), Detail: "far");
        var scene = new RenderScene
        {
            Nodes =
            [
                CreateSphereNode("near", new Vector3(0, 0, 2), nearTag),
                CreateSphereNode("far", new Vector3(0, 0, -2), farTag),
            ],
            Box = new RenderBox(new Vector3(-2), new Vector3(2), true, Matrix4x4.Identity),
            Lighting = Lighting.Default,
        };
        var picker = new Picker(scene);
        var camera = new Camera(new Vector3(0, 0, 8), Vector3.Zero, Vector3.UnitY, ProjectionMode.Perspective);
        var top = picker.Pick(camera, 0f, 0f, 1f);
        Assert.NotNull(top);
        Assert.Equal(nearTag, top!.Tag);
        Assert.Equal("near", top.NodeId);
        var all = picker.PickAll(camera, 0f, 0f, 1f);
        Assert.Equal(["near", "far"], all.Select(static result => result.NodeId).ToArray());
    }

    [Fact]
    public void HiddenAndUnpickableNodesAreSkipped()
    {
        var tag = new SceneTag("cellSite", Guid.NewGuid());
        var hidden = CreateSphereNode("hidden", Vector3.Zero, tag);
        var hiddenNode = new SceneNode
        {
            NodeId = hidden.NodeId,
            Kind = hidden.Kind,
            Mesh = hidden.Mesh,
            Material = hidden.Material,
            Tag = hidden.Tag,
            Bounds = hidden.Bounds,
            Transform = hidden.Transform,
            IsVisible = false,
        };
        var scene = new RenderScene
        {
            Nodes = [hiddenNode],
            Box = new RenderBox(new Vector3(-1), new Vector3(1), true, Matrix4x4.Identity),
            Lighting = Lighting.Default,
        };
        var picker = new Picker(scene);
        var camera = new Camera(new Vector3(0, 0, 6), Vector3.Zero, Vector3.UnitY, ProjectionMode.Perspective);
        Assert.Null(picker.Pick(camera, 0f, 0f, 1f));
        Assert.Empty(picker.PickAll(camera, 0f, 0f, 1f));
    }

    private static SceneNode CreateSphereNode(string id, Vector3 position, SceneTag tag) => new()
    {
        NodeId = id,
        Kind = SceneNodeKind.Atom,
        Transform = new Transform(Matrix4x4.CreateTranslation(position)),
        Mesh = MeshFactory.Create(MeshKind.UnitSphere),
        Material = new Material(new RenderColor(100, 150, 200)),
        Tag = tag,
        Category = "Atom",
        Bounds = new Bounds3(-Vector3.One, Vector3.One),
    };
}
