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

    [Fact]
    public void AnalyticPruningSkipsLabelsHonorsRadiusAndUsesBvhCandidateBounds()
    {
        var segmentTag = new SceneTag("pair", Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5e6f"), Detail: "segment");
        var rotated = Transform.FromTranslationRotationScale(
            new Vector3(0, 0, 0),
            Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 3f),
            new Vector3(4f, 0.4f, 0.4f));
        var segment = new SceneNode
        {
            NodeId = "segment",
            Kind = SceneNodeKind.Bond,
            Transform = rotated,
            Mesh = MeshFactory.Create(MeshKind.UnitCylinder),
            Material = new Material(new RenderColor(200, 100, 80)),
            Tag = segmentTag,
            Bounds = new Bounds3(new Vector3(-2, -2, -2), new Vector3(2, 2, 2)),
        };
        var label = new SceneNode
        {
            NodeId = "label",
            Kind = SceneNodeKind.Label,
            Transform = new Transform(Matrix4x4.CreateTranslation(0, 0, 2)),
            Mesh = MeshFactory.Create(MeshKind.UnitSphere),
            Material = new Material(new RenderColor(255, 255, 255)),
            Tag = new SceneTag("cellSite", Guid.NewGuid(), Detail: "label"),
            IsPickable = true,
            Bounds = new Bounds3(new Vector3(-2), new Vector3(2)),
        };
        var sphereTag = new SceneTag("cellSite", Guid.NewGuid(), Detail: "sphere");
        var sphere = new SceneNode
        {
            NodeId = "sphere",
            Kind = SceneNodeKind.Atom,
            Transform = new Transform(Matrix4x4.CreateTranslation(0, 0, 4)),
            Mesh = MeshFactory.Create(MeshKind.UnitSphere),
            Material = new Material(new RenderColor(100, 150, 200)),
            Tag = sphereTag,
            Bounds = new Bounds3(-Vector3.One, Vector3.One),
        };
        var scene = new RenderScene
        {
            Nodes = [segment, label, sphere],
            Box = new RenderBox(new Vector3(-5), new Vector3(5), true, Matrix4x4.Identity),
            Lighting = Lighting.Default,
        };
        var picker = new Picker(scene);
        var camera = new Camera(new Vector3(0, 0, 8), Vector3.Zero, Vector3.UnitY, ProjectionMode.Perspective);
        var allHits = picker.PickAll(camera, 0f, 0f, 1f);
        Assert.DoesNotContain(allHits, result => result.NodeId == label.NodeId);
        Assert.Contains(allHits, result => result.Tag == segmentTag);

        // The segment is off-centre at a normalized offset; the radius option broadens the hit.
        var offAxis = new Camera(new Vector3(0, 1.3f, 8), new Vector3(0, 1.3f, 0), Vector3.UnitY, ProjectionMode.Perspective);
        var narrow = picker.PickAll(offAxis, 0f, 0f, 1f, new PickOptions(true, true, 0f));
        var wide = picker.PickAll(offAxis, 0f, 0f, 1f, new PickOptions(true, true, 0.6f));
        Assert.True(wide.Count >= narrow.Count);
        Assert.Contains(wide, result => result.Tag == segmentTag);
        Assert.True(picker.LastVisitedPrimitives <= 3);

        // A large scene is pruned by the BVH rather than scanning every primitive.
        var nodes = new List<SceneNode>(20_000)
        {
            sphere,
        };
        for (var index = 1; index < 20_000; index++)
        {
            nodes.Add(CreateSphereNode(
                "node:" + index,
                new Vector3(50f + (index % 100), 50f + (index / 100), 0f),
                new SceneTag("cellSite", Guid.NewGuid())));
        }

        var largeScene = new RenderScene
        {
            Nodes = [.. nodes],
            Box = new RenderBox(new Vector3(-100), new Vector3(200), true, Matrix4x4.Identity),
            Lighting = Lighting.Default,
        };
        var largePicker = new Picker(largeScene);
        var hit = largePicker.Pick(camera, 0f, 0f, 1f);
        Assert.NotNull(hit);
        Assert.Equal("sphere", hit!.NodeId);
        Assert.True(largePicker.LastVisitedPrimitives < 500, $"BVH visited {largePicker.LastVisitedPrimitives} primitives.");
    }

}
