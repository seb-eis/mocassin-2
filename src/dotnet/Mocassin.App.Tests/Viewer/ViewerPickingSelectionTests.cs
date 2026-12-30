// SPDX-License-Identifier: MIT

using System.Numerics;
using Mocassin.App.Tests.Editors.Parameterization;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Viewer;
using Mocassin.App.ViewModels.Viewer.Scene;
using Mocassin.App.ViewModels.Editors;
using Mocassin.Core.Diagnostics;
using Mocassin.Packages.Visualization;
using Mocassin.Rendering.Cameras;
using Mocassin.Rendering.Picking;
using Mocassin.Rendering.Scenes;

namespace Mocassin.App.Tests.Viewer;

/// <summary>
/// CPU picking, typed tag selection, inspector data, stale handling, and selection adapter synchronization.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ViewerPickingSelectionTests
{
    [Fact]
    public async Task CpuPickReturnsAtomTagAndSelectionSyncsCallbackAndBus()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var bus = new ProjectObjectSelection();
        var selected = new List<SceneTag?>();
        var instance = ViewerTestSupport.CreateLoadedInstance(entry, ViewerTestSupport.ProjectRequest(entry, ViewerScenePresentation.Embedded with { ShowPairs = false, ShowClusters = false, ShowTransitions = false }), bus);
        instance.ConfigureSelection(new ViewerSelectionAdapter(selected.Add));
        var atomNode = instance.Scene!.Nodes.First(static node => node.Category == "Atom" && node.Instances is not null);
        var world = atomNode.Instances!.Instances[0].Translation;
        var clip = Vector4.Transform(new Vector4(world, 1f), instance.Camera.GetMatrices(1f).ViewProjection);
        var ndc = new Vector3(clip.X, clip.Y, clip.Z) / clip.W;

        var hit = instance.Pick(ndc.X, ndc.Y, 1f);

        Assert.NotNull(hit);
        Assert.Equal("cellSite", hit!.Tag!.Domain);
        Assert.NotNull(instance.SelectedTag);
        Assert.Same(hit.Tag, instance.SelectedTag);
        Assert.Same(hit.Tag, bus.Current);
        Assert.Contains(selected, tag => Equals(tag, hit.Tag));
    }

    [Fact]
    public async Task NamedTagCasesExposeInspectorIdentityAndStaleDrop()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var site = entry.Project.Structure.Sites.First();
        var cluster = entry.Project.Model.Clusters.Single();
        var instance = ViewerTestSupport.CreateLoadedInstance(entry);
        var document = ViewerTestSupport.CreateDocument(entry);
        await document.EnsureInitializedAsync();

        var pairTag = new SceneTag(
            "pair",
            site.Id.Value,
            "geometry-1",
            $"energy:energy-1;centerSite:{site.Id.Value:D};partnerSite:{site.Id.Value:D}");
        instance.SetSelectedTag(pairTag);
        Assert.Equal("pair", instance.SelectedTag?.Domain);
        Assert.Equal("geometry-1", instance.SelectedTag?.StableId);
        Assert.Contains("energy-1", instance.SelectedTag?.Detail);

        var clusterTag = new SceneTag("cluster", cluster.Id.Value, "cluster-energy", "offset:0");
        instance.SetSelectedTag(clusterTag);
        Assert.Equal("cluster", instance.SelectedTag?.Domain);
        Assert.Equal("cluster-energy", instance.SelectedTag?.StableId);

        var occupancyTag = new SceneTag(
            "cellSite",
            site.Id.Value,
            "particle-1",
            "occupancy:JobLattice",
            new SceneLocation(1, 0, 1, 3, 17, 2));
        instance.SetSelectedTag(occupancyTag);
        Assert.Equal(17, instance.SelectedTag?.Location?.LinearIndex);
        Assert.Equal("occupancy:JobLattice", instance.SelectedTag?.Detail);

        var dopingTag = new SceneTag("doping", Guid.NewGuid(), Detail: "doping");
        instance.SetSelectedTag(dopingTag);
        Assert.Equal("doping", instance.SelectedTag?.Domain);

        var inspector = document.CreateInspector(new Mocassin.App.ViewModels.Navigation.InspectorSelection(
            document.Key,
            entry.Id,
            [new Mocassin.Core.Diagnostics.ModelPath("cellSite", site.Id.Value)],
            "cellSite"));
        var summary = Assert.IsType<Mocassin.App.ViewModels.Shell.InspectorSummaryViewModel>(inspector);
        Assert.Contains(summary.Details, detail => detail.Contains("3D Viewer", StringComparison.OrdinalIgnoreCase) || detail.Contains("Selected", StringComparison.OrdinalIgnoreCase));

        var staleInstance = ViewerTestSupport.CreateLoadedInstance(entry);
        staleInstance.ConfigureSelection(new ViewerSelectionAdapter(), _ => false);
        staleInstance.SetSelectedTag(occupancyTag);
        Assert.Null(staleInstance.SelectedTag);
        Assert.Contains("no longer exists", staleInstance.StatusMessage, StringComparison.OrdinalIgnoreCase);

        var deletedInstance = ViewerTestSupport.CreateLoadedInstance(entry);
        var deleted = new SceneTag("cellSite", Guid.NewGuid(), Detail: "deleted");
        deletedInstance.SetSelectedTag(deleted);
        deletedInstance.ConfigureSelection(new ViewerSelectionAdapter(), _ => false);
        deletedInstance.SetSelectedTag(deleted);
        Assert.Null(deletedInstance.SelectedTag);
        Assert.False(deletedInstance.HasSelection);
    }

    [Fact]
    public async Task PicksPairTagShowsInspectorAndNavigatesToParameterizationRowOrCentreSite()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var request = ViewerTestSupport.ProjectRequest(entry, ViewerScenePresentation.Embedded with
        {
            ShowCell = false,
            ShowAtoms = false,
            ShowPairs = true,
            ShowClusters = false,
            ShowTransitions = false,
        });
        var instance = ViewerTestSupport.CreateLoadedInstance(entry, request);
        var pairNode = instance.Scene!.Nodes.First(node =>
            node.Category == "Pair" &&
            node.Tag?.Detail?.Contains("energy:", StringComparison.Ordinal) == true &&
            !node.Tag.Detail.StartsWith("partnerOf:", StringComparison.Ordinal));
        var fullHits = PickAllAtNode(instance.Scene, instance.Camera, pairNode);
        Assert.Contains(fullHits, result => Equals(result.Tag, pairNode.Tag));
        var hit = PickSingleNode(pairNode);
        Assert.NotNull(hit);
        Assert.NotNull(hit!.Tag);
        Assert.Equal("pair", hit.Tag!.Domain);
        Assert.Equal(pairNode.Tag!.ObjectId, hit.Tag.ObjectId);
        Assert.Contains("energy:", hit.Tag.Detail, StringComparison.Ordinal);
        Assert.True(hit.Distance >= 0f);

        instance.SetSelectedTag(hit.Tag);
        Assert.Equal(hit.Tag, instance.SelectedTag);
        var document = ViewerTestSupport.CreateDocument(entry);
        await document.EnsureInitializedAsync();
        ModelPath? navigation = null;
        document.NavigationRequested += (_, path) => navigation = path;
        document.Viewer.SetSelectedTag(hit.Tag);
        document.Viewer.ActivateSelection();
        Assert.NotNull(navigation);
        Assert.True(
            navigation!.Domain == ModelEditorDomains.Parameterization ||
            navigation.Domain == ModelEditorDomains.CellSite);
        if (navigation.Domain == ModelEditorDomains.Parameterization)
        {
            Assert.Contains("PairSets/", navigation.Property, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task PicksChiralPartnerMarkerResolvesPartnerGeometryAndSharedEnergyRow()
    {
        var entry = await ParameterizationTestSupport.LoadChiralParametersAsync();
        var request = ViewerTestSupport.ProjectRequest(entry, ViewerScenePresentation.Embedded with
        {
            ShowCell = false,
            ShowAtoms = false,
            ShowPairs = true,
            ShowClusters = false,
            ShowTransitions = false,
            ShowPairEquivalents = false,
        });
        var instance = ViewerTestSupport.CreateLoadedInstance(entry, request);
        var pairNodes = instance.Scene!.Nodes.Where(static node => node.Category == "Pair").ToArray();
        var marker = pairNodes.FirstOrDefault(node => node.Tag?.Detail?.StartsWith("partnerOf:", StringComparison.Ordinal) == true);
        Assert.NotNull(marker);

        var hit = PickSingleNode(marker!);
        Assert.NotNull(hit);
        Assert.NotNull(hit!.Tag);
        Assert.Equal("pair", hit.Tag!.Domain);
        Assert.StartsWith("partnerOf:", hit.Tag.Detail);
        Assert.Contains("energy:", hit.Tag.Detail);
        var energyId = DetailValue(hit.Tag.Detail, "energy");
        Assert.False(string.IsNullOrWhiteSpace(energyId));
        Assert.Contains("partnerOf:", marker.Tag!.Detail);
        Assert.NotEqual(
            pairNodes.First(static node => node.Tag?.Detail?.StartsWith("partnerOf:", StringComparison.Ordinal) != true
                && node.Tag?.Detail?.Contains("energy:", StringComparison.Ordinal) == true).Tag!.StableId,
            hit.Tag.StableId);

        var document = ViewerTestSupport.CreateDocument(entry);
        await document.EnsureInitializedAsync();
        ModelPath? navigation = null;
        document.NavigationRequested += (_, path) => navigation = path;
        document.Viewer.SetSelectedTag(hit.Tag);
        document.Viewer.ActivateSelection();
        Assert.NotNull(navigation);
        Assert.True(
            navigation!.Domain == ModelEditorDomains.Parameterization ||
            navigation.Domain == ModelEditorDomains.CellSite);
    }

    [Fact]
    public async Task PicksOccupancyTagShowsCellLinearPositionAndNavigatesToSiteEditor()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "jobs", "ceria-temperature-sweep.mocprj");
        var job = entry.Project.JobTemplates.Single();
        var presentation = ViewerScenePresentation.Embedded with
        {
            ShowCell = false,
            ShowAtoms = true,
            ShowTransitions = false,
            ShowPairs = false,
            ShowClusters = false,
            RenderBox = new Mocassin.Core.Model.RenderBoxSettings([0, 0, 0], [4, 4, 4], true),
        };
        var request = ViewerTestSupport.ProjectRequest(
            entry,
            presentation,
            occupancy: new ViewerOccupancyRequest.JobLattice(job.Id, 0, 0, 0));
        var result = await ViewerTestSupport.CreateSceneService().GetSceneAsync(request);
        Assert.NotNull(result.Lattice);
        var instance = ViewerTestSupport.CreateLoadedInstance(entry, request);
        var atomNode = instance.Scene!.Nodes.First(static node => node.Category == "Atom" && node.Instances is not null && node.Instances.Instances.Length > 0);
        var target = atomNode.Instances!.Instances.First(static item => item.Tag?.Location is { CellA: > 0 });
        Assert.Equal("cellSite", target.Tag!.Domain);
        Assert.Contains($"occupancy:{result.Lattice!.Kind}", target.Tag.Detail, StringComparison.Ordinal);
        Assert.NotNull(target.Tag.Location);
        Assert.True(target.Tag.Location!.LinearIndex >= target.Tag.Location.PositionP);

        var fullHits = PickAllAtWorld(instance.Scene, instance.Camera, target.Translation);
        Assert.Contains(fullHits, result => Equals(result.Tag, target.Tag));
        var hit = PickSingleInstance(atomNode, target);
        Assert.NotNull(hit);
        Assert.Equal(target.Tag, hit!.Tag);
        Assert.Equal(target.Tag.Location, hit.Tag!.Location);

        var document = ViewerTestSupport.CreateDocument(entry);
        await document.EnsureInitializedAsync();
        ModelPath? navigation = null;
        document.NavigationRequested += (_, path) => navigation = path;
        document.Viewer.SetSelectedTag(hit.Tag);
        document.Viewer.ActivateSelection();
        Assert.NotNull(navigation);
        Assert.Equal(ModelEditorDomains.CellSite, navigation!.Domain);
        Assert.Equal(target.Tag.ObjectId, navigation.ObjectId);
    }

    [Fact]
    public async Task PicksDopingMarkerTagShowsDopingIdentityAndNavigatesToDopingEditorOrStaleNotice()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "lattice", "bzo-doping.mocprj");
        var doping = entry.Project.Dopings.FirstOrDefault();
        Assert.NotNull(doping);
        var tag = new SceneTag("doping", doping!.Id.Value, Detail: "doping");
        var markerNode = new SceneNode
        {
            NodeId = "doping-marker",
            Kind = SceneNodeKind.Atom,
            Mesh = MeshFactory.Create(MeshKind.UnitSphere),
            Material = new Material(new RenderColor(240, 130, 220)),
            Tag = tag,
            Bounds = new Bounds3(-Vector3.One, Vector3.One),
        };
        var scene = SingleNodeScene(markerNode);
        var camera = new Camera(new Vector3(0, 0, 5), Vector3.Zero, Vector3.UnitY, ProjectionMode.Perspective);
        var picker = new Picker(scene);
        var hit = picker.Pick(camera, 0, 0, 1);
        Assert.NotNull(hit);
        Assert.Equal(tag, hit!.Tag);

        var instance = ViewerTestSupport.CreateLoadedInstance(entry);
        instance.SetSelectedTag(hit.Tag);
        Assert.Equal("doping", instance.SelectedTag?.Domain);
        Assert.Equal(doping.Id.Value, instance.SelectedTag?.ObjectId);

        var document = ViewerTestSupport.CreateDocument(entry);
        await document.EnsureInitializedAsync();
        ModelPath? navigation = null;
        document.NavigationRequested += (_, path) => navigation = path;
        document.Viewer.SetSelectedTag(hit.Tag);
        document.Viewer.ActivateSelection();
        Assert.NotNull(navigation);
        Assert.Equal(ModelEditorDomains.Doping, navigation!.Domain);
        Assert.Equal(doping.Id.Value, navigation.ObjectId);

        var stale = new SceneTag("doping", Guid.NewGuid(), Detail: "doping");
        document.Viewer.SetSelectedTag(stale);
        Assert.Null(document.Viewer.SelectedTag);
        Assert.Contains("no longer exists", document.Viewer.StatusMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PicksSpecificSupercellAtomCopyIncludesCellLinearIndexAndSelectionStaleness()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "jobs", "ceria-temperature-sweep.mocprj");
        var job = entry.Project.JobTemplates.Single();
        var presentation = ViewerScenePresentation.Embedded with
        {
            ShowCell = false,
            ShowAtoms = true,
            ShowTransitions = false,
            ShowPairs = false,
            ShowClusters = false,
            RenderBox = new Mocassin.Core.Model.RenderBoxSettings([0, 0, 0], [4, 4, 4], true),
        };
        var request = ViewerTestSupport.ProjectRequest(
            entry,
            presentation,
            occupancy: new ViewerOccupancyRequest.JobLattice(job.Id, 0, 0, 0));
        var result = await ViewerTestSupport.CreateSceneService().GetSceneAsync(request);
        var copies = result.Scene!.Nodes.Where(static node => node.Category == "Atom")
            .SelectMany(static node => node.Instances?.Instances ?? [])
            .Where(static item => item.Tag?.Location is not null)
            .ToArray();
        Assert.NotEmpty(copies);
        Assert.True(copies.Any(static item => item.Tag!.Location!.CellA > 0), "Supercell lattice evidence requires nonzero cell copies.");
        Assert.Equal(copies.Length, copies.Select(static item => item.Tag!.Location!.LinearIndex).Distinct().Count());
        var specific = copies.First(static item => item.Tag!.Location!.CellA > 0);
        var atomNode = result.Scene.Nodes.First(node => node.Category == "Atom" && node.Instances!.Instances.Contains(specific));
        var instance = ViewerTestSupport.CreateLoadedInstance(entry, request);
        var hits = PickAllAtWorld(instance.Scene!, instance.Camera, specific.Translation);
        Assert.Contains(hits, result => Equals(result.Tag, specific.Tag));
        var hit = PickSingleInstance(atomNode, specific);
        Assert.NotNull(hit);
        Assert.Equal(specific.Tag, hit!.Tag);
        Assert.Equal(specific.Tag!.Location, hit.Tag!.Location);

        instance.SetSelectedTag(hit.Tag);
        Assert.Equal(specific.Tag.Location, instance.SelectedTag?.Location);
        instance.ConfigureSelection(new ViewerSelectionAdapter(), tag => tag?.ObjectId != specific.Tag!.ObjectId);
        var staleEntry = ViewerTestSupport.CreateLoadedInstance(entry);
        staleEntry.ConfigureSelection(new ViewerSelectionAdapter(), _ => false);
        staleEntry.SetSelectedTag(hit.Tag);
        Assert.Null(staleEntry.SelectedTag);
        Assert.Contains("no longer exists", staleEntry.StatusMessage, StringComparison.OrdinalIgnoreCase);
    }

    private static PickResult? PickSingleNode(SceneNode node) =>
        new Picker(SingleNodeScene(node)).Pick(
            new Camera(new Vector3(0, 0, 0) + NodeCenter(node) + new Vector3(0, 0, 6), NodeCenter(node), Vector3.UnitY, ProjectionMode.Perspective),
            0,
            0,
            1);

    private static PickResult? PickSingleInstance(SceneNode node, InstanceTransform instance)
    {
        var translation = instance.Translation;
        var single = new SceneNode
        {
            NodeId = node.NodeId,
            Kind = node.Kind,
            Transform = node.Transform,
            Mesh = node.Mesh,
            Material = node.Material,
            Tag = instance.Tag ?? node.Tag,
            IsVisible = node.IsVisible,
            IsPickable = node.IsPickable,
            Instances = new InstanceBuffer(node.Mesh.Key, [instance]),
            Category = node.Category,
            Bounds = node.Bounds,
        };
        var world = Vector3.Transform(translation, node.Transform.Matrix);
        var camera = new Camera(world + new Vector3(0, 0, 4), world, Vector3.UnitY, ProjectionMode.Perspective);
        return new Picker(SingleNodeScene(single)).Pick(camera, 0, 0, 1);
    }

    private static IReadOnlyList<PickResult> PickAllAtNode(Scene scene, Camera camera, SceneNode node)
    {
        var center = NodeCenter(node);
        return PickAllAtWorld(scene, camera, center);
    }

    private static IReadOnlyList<PickResult> PickAllAtWorld(Scene scene, Camera camera, Vector3 world)
    {
        var aspect = 1f;
        var clip = Vector4.Transform(new Vector4(world, 1f), camera.GetMatrices(aspect).ViewProjection);
        if (clip.W <= 1e-6f)
        {
            return [];
        }

        var ndc = new Vector3(clip.X / clip.W, clip.Y / clip.W, clip.Z / clip.W);
        return new Picker(scene).PickAll(camera, ndc.X, ndc.Y, aspect);
    }

    private static Vector3 NodeCenter(SceneNode node)
    {
        if (node.Kind == SceneNodeKind.Polygon && node.Mesh.Kind == MeshKind.Polygon)
        {
            return Vector3.Transform(new Vector3(0.5f, 0.288f, 0f), node.Transform.Matrix);
        }

        if (node.Mesh.Kind == MeshKind.Polygon)
        {
            return Vector3.Transform(new Vector3(0.5f, 0.288f, 0f), node.Transform.Matrix);
        }

        if (node.Mesh.Kind is MeshKind.UnitCylinder or MeshKind.UnitArrow or MeshKind.LineSegment)
        {
            return Vector3.Transform(Vector3.Zero, node.Transform.Matrix);
        }

        return Vector3.Transform(Vector3.Zero, node.Transform.Matrix);
    }

    private static Scene SingleNodeScene(SceneNode node) => new()
    {
        Nodes = [node],
        Box = new RenderBox(new Vector3(-10), new Vector3(10), true, Matrix4x4.Identity),
        Lighting = Lighting.Default,
    };

    private static string? DetailValue(string? detail, string key)
    {
        if (string.IsNullOrWhiteSpace(detail))
        {
            return null;
        }

        var prefix = key + ":";
        foreach (var part in detail.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.StartsWith(prefix, StringComparison.Ordinal))
            {
                return part[prefix.Length..];
            }
        }

        return null;
    }
}
