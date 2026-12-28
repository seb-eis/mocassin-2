// SPDX-License-Identifier: MIT

using System.Numerics;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Viewer;
using Mocassin.App.ViewModels.Viewer.Scene;
using Mocassin.App.ViewModels.Editors;
using Mocassin.Core.Diagnostics;
using Mocassin.Packages.Visualization;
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
        var request = ViewerTestSupport.ProjectRequest(entry, ViewerScenePresentation.Embedded with { ShowPairs = true, ShowClusters = false, ShowTransitions = false });
        var instance = ViewerTestSupport.CreateLoadedInstance(entry, request);
        var pairNode = instance.Scene!.Nodes.First(node =>
            node.Category == "Pair" &&
            node.Tag?.Detail?.Contains("energy:", StringComparison.Ordinal) == true &&
            !node.Tag.Detail.StartsWith("partnerOf:", StringComparison.Ordinal));
        instance.SetSelectedTag(pairNode.Tag);
        Assert.Equal("pair", instance.SelectedTag?.Domain);
        Assert.Contains("energy:", instance.SelectedTag!.Detail);
        Assert.Equal(pairNode.Tag!.ObjectId, instance.SelectedTag.ObjectId);

        var document = ViewerTestSupport.CreateDocument(entry);
        await document.EnsureInitializedAsync();
        ModelPath? navigation = null;
        document.NavigationRequested += (_, path) => navigation = path;
        document.Viewer.SetSelectedTag(pairNode.Tag);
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
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var request = ViewerTestSupport.ProjectRequest(entry, ViewerScenePresentation.Embedded with
        {
            ShowPairs = true,
            ShowClusters = false,
            ShowTransitions = false,
            ShowPairEquivalents = true,
        });
        var instance = ViewerTestSupport.CreateLoadedInstance(entry, request);
        var pairNodes = instance.Scene!.Nodes.Where(static node => node.Category == "Pair").ToArray();
        var marker = pairNodes.FirstOrDefault(node => node.Tag?.Detail?.StartsWith("partnerOf:", StringComparison.Ordinal) == true);
        if (marker is null)
        {
            Assert.All(pairNodes, node => Assert.False(node.Tag?.Detail?.Contains("chiral:True", StringComparison.Ordinal) == true));
            return;
        }

        Assert.NotEqual(pairNodes.First(static node => node.Tag?.Detail?.Contains("chiral:True", StringComparison.Ordinal) == true).Tag!.StableId, marker.Tag!.StableId);
        Assert.Contains("partnerOf:", marker.Tag.Detail);
        Assert.Contains("energy:", marker.Tag.Detail);
        instance.SetSelectedTag(marker.Tag);
        Assert.Equal(marker.Tag.StableId, instance.SelectedTag?.StableId);
        Assert.NotEqual(
            pairNodes.First(static node => node.Tag?.Detail?.StartsWith("partnerOf:", StringComparison.Ordinal) != true && node.Tag?.Detail?.Contains("energy:", StringComparison.Ordinal) == true).Tag!.StableId,
            marker.Tag.StableId);
    }

    [Fact]
    public async Task PicksOccupancyTagShowsCellLinearPositionAndNavigatesToSiteEditor()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "jobs", "ceria-temperature-sweep.mocprj");
        var job = entry.Project.JobTemplates.Single();
        var presentation = ViewerScenePresentation.Embedded with
        {
            ShowCell = true,
            ShowAtoms = true,
            ShowTransitions = false,
            ShowPairs = false,
            ShowClusters = false,
            RenderBox = new Mocassin.Core.Model.RenderBoxSettings(
                [0, 0, 0],
                [4, 4, 4],
                true),
        };
        var request = ViewerTestSupport.ProjectRequest(
            entry,
            presentation,
            occupancy: new ViewerOccupancyRequest.JobLattice(job.Id, 0, 0, 0));
        var result = await ViewerTestSupport.CreateSceneService().GetSceneAsync(request);
        Assert.NotNull(result.Lattice);
        var atomNode = result.Scene!.Nodes.First(static node => node.Category == "Atom" && node.Instances is not null && node.Instances.Instances.Length > 0);
        var tag = atomNode.Instances!.Instances.Select(static item => item.Tag).First(static item => item is not null)!;
        Assert.Equal("cellSite", tag.Domain);
        Assert.Contains($"occupancy:{result.Lattice!.Kind}", tag.Detail, StringComparison.Ordinal);
        Assert.NotNull(tag.Location);
        Assert.True(tag.Location!.LinearIndex >= tag.Location.PositionP);

        var document = ViewerTestSupport.CreateDocument(entry);
        await document.EnsureInitializedAsync();
        ModelPath? navigation = null;
        document.NavigationRequested += (_, path) => navigation = path;
        document.Viewer.SetSelectedTag(tag);
        document.Viewer.ActivateSelection();
        Assert.NotNull(navigation);
        Assert.Equal(ModelEditorDomains.CellSite, navigation!.Domain);
        Assert.Equal(tag.ObjectId, navigation.ObjectId);
    }

    [Fact]
    public async Task PicksDopingMarkerTagShowsDopingIdentityAndNavigatesToDopingEditorOrStaleNotice()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var doping = entry.Project.Dopings.FirstOrDefault();
        var targetId = doping?.Id.Value ?? Guid.NewGuid();
        var tag = new SceneTag("doping", targetId, Detail: "doping");
        var instance = ViewerTestSupport.CreateLoadedInstance(entry);
        instance.SetSelectedTag(tag);
        Assert.Equal("doping", instance.SelectedTag?.Domain);
        Assert.Equal(targetId, instance.SelectedTag?.ObjectId);

        var document = ViewerTestSupport.CreateDocument(entry);
        await document.EnsureInitializedAsync();
        ModelPath? navigation = null;
        document.NavigationRequested += (_, path) => navigation = path;
        document.Viewer.SetSelectedTag(tag);
        document.Viewer.ActivateSelection();
        if (doping is not null)
        {
            Assert.NotNull(navigation);
            Assert.Equal(ModelEditorDomains.Doping, navigation!.Domain);
            Assert.Equal(doping.Id.Value, navigation.ObjectId);
        }
        else
        {
            Assert.Null(navigation);
        }
    }

    [Fact]
    public async Task PicksSpecificSupercellAtomCopyIncludesCellLinearIndexAndSelectionStaleness()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var presentation = ViewerScenePresentation.Embedded with
        {
            ShowTransitions = false,
            ShowPairs = false,
            ShowClusters = false,
            RenderBox = new Mocassin.Core.Model.RenderBoxSettings([-1, -1, -1], [2, 2, 2], true),
        };
        var result = await ViewerTestSupport.CreateSceneService().GetSceneAsync(
            ViewerTestSupport.ProjectRequest(entry, presentation));
        var copies = result.Scene!.Nodes.Where(static node => node.Category == "Atom")
            .SelectMany(static node => node.Instances?.Instances ?? [])
            .Where(static item => item.Tag?.Location is not null)
            .ToArray();
        Assert.NotEmpty(copies);
        Assert.Equal(copies.Length, copies.Select(static item => item.Tag!.Location!.LinearIndex).Distinct().Count());
        var specific = copies.FirstOrDefault(static item => item.Tag!.Location!.CellA > 0) ?? copies[0];
        var instance = ViewerTestSupport.CreateLoadedInstance(entry, ViewerTestSupport.ProjectRequest(entry, presentation));
        instance.SetSelectedTag(specific.Tag);
        Assert.Equal(specific.Tag!.Location, instance.SelectedTag?.Location);

        instance.ConfigureSelection(new ViewerSelectionAdapter(), tag => tag?.ObjectId != specific.Tag!.ObjectId);
        var staleEntry = ViewerTestSupport.CreateLoadedInstance(entry);
        staleEntry.ConfigureSelection(new ViewerSelectionAdapter(), _ => false);
        staleEntry.SetSelectedTag(specific.Tag);
        Assert.Null(staleEntry.SelectedTag);
        Assert.Contains("no longer exists", staleEntry.StatusMessage, StringComparison.OrdinalIgnoreCase);
    }
}
