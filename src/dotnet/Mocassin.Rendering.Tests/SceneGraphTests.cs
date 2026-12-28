// SPDX-License-Identifier: MIT

using System.Numerics;
using Mocassin.Rendering.Scenes;

namespace Mocassin.Rendering.Tests;

/// <summary>
/// Scene graph construction, mesh contracts, render-box fractional semantics, and immutable style overrides.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class SceneGraphTests
{
    [Fact]
    public void MeshFactoryProducesDifferentNonEmptyPrimitives()
    {
        foreach (var kind in Enum.GetValues<MeshKind>())
        {
            var mesh = MeshFactory.Create(kind, 1);
            Assert.Equal(kind, mesh.Kind);
            Assert.NotEmpty(mesh.Vertices);
            Assert.NotEmpty(mesh.Indices);
            Assert.False(mesh.Bounds.IsEmpty);
        }

        Assert.NotEqual(
            MeshFactory.Create(MeshKind.UnitSphere).Vertices.Length,
            MeshFactory.Create(MeshKind.LineSegment).Vertices.Length);
    }

    [Fact]
    public void RenderBoxUsesFractionalCoordinatesAndCartesianBounds()
    {
        var box = new RenderBox(
            new Vector3(-1, -1, -1),
            new Vector3(1, 1, 1),
            true,
            Matrix4x4.CreateScale(4f));
        Assert.True(box.ContainsFractional(new Vector3(0.5f, 0.5f, 0.5f)));
        Assert.False(box.ContainsFractional(new Vector3(2f, 0f, 0f)));
        Assert.True(box.IntersectsFractional(new Vector3(-2f), new Vector3(0.2f)));
        var bounds = box.ToCartesianBounds();
        Assert.Equal(-4f, bounds.Min.X, 3);
        Assert.Equal(4f, bounds.Max.X, 3);
    }

    [Fact]
    public void StyleOverridesRebuildOnlyMaterialsAndVisibilityWithoutMutatingBase()
    {
        var node = new SceneNode
        {
            NodeId = "atom:1",
            Kind = SceneNodeKind.Atom,
            Mesh = MeshFactory.Create(MeshKind.UnitSphere),
            Material = new Material(new RenderColor(10, 20, 30), Opacity: 1f),
            Tag = new SceneTag("cellSite", Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5e6f")),
            Category = "Atom",
            Bounds = new Bounds3(-Vector3.One, Vector3.One),
        };
        var scene = new Scene
        {
            Nodes = [node],
            Box = new RenderBox(Vector3.Zero, Vector3.One, false, Matrix4x4.Identity),
            Lighting = Lighting.Default,
        };
        var id = node.Tag!.ObjectId!.Value;
        var overrides = new ViewerStyleOverrides(
            new Dictionary<string, ViewerObjectStyle> { ["Atom"] = new(Color: new RenderColor(1, 2, 3)) },
            new Dictionary<Guid, ViewerObjectStyle>
            {
                [id] = new ViewerObjectStyle(Visible: false, Color: new RenderColor(200, 100, 50), Opacity: 0.5f, Roughness: 0.25f, Scale: 1.5f),
            });
        var styled = scene.WithStyleOverrides(overrides);
        var styledNode = Assert.Single(styled.Nodes);
        Assert.False(styledNode.IsVisible);
        Assert.Equal(new RenderColor(200, 100, 50), styledNode.Material.Color);
        Assert.Equal(0.5f, styledNode.Material.Opacity);
        Assert.Equal(0.25f, styledNode.Material.Roughness);
        Assert.True(scene.Nodes[0].IsVisible);
        Assert.Equal(new RenderColor(10, 20, 30), scene.Nodes[0].Material.Color);
        Assert.Equal(Matrix4x4.Identity, node.Transform.Matrix);
    }

    [Fact]
    public void BoundsAccumulatesPointsAndReportsIntersection()
    {
        var bounds = Bounds3.Empty.Include(new Vector3(-1, -2, -3)).Include(new Vector3(4, 5, 6));
        Assert.False(bounds.IsEmpty);
        Assert.Equal(new Vector3(1.5f, 1.5f, 1.5f), bounds.Center);
        Assert.Equal(new Vector3(5, 7, 9), bounds.Size);
        Assert.True(bounds.Intersects(new Bounds3(Vector3.Zero, new Vector3(100))));
        Assert.False(bounds.Intersects(new Bounds3(new Vector3(10), new Vector3(11))));
    }
}
