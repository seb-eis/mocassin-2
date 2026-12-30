// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors.Sites;
using Mocassin.App.ViewModels.Viewer.Scene;
using Mocassin.Core.Geometry;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Structure;
using Mocassin.Packages.Visualization;
using Mocassin.Rendering.Scenes;
using Mocassin.Symmetry.Structure;

namespace Mocassin.App.Tests.Viewer;

/// <summary>
/// Deterministic scene builders for ceria atoms/cell, render-box clipping, candidate site metadata, and tags.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ViewerSceneBuilderTests
{
    [Fact]
    public async Task CeriaSceneHasInstancedAtomsCellFrameAndTypedLocations()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var result = new ViewerSceneBuilder(new ViewerModelService()).Build(ViewerTestSupport.ProjectRequest(entry));

        Assert.NotNull(result.Scene);
        Assert.Equal(36, result.Statistics.Atoms);
        Assert.Equal(3, result.Statistics.Sites);
        var atomNodes = result.Scene!.Nodes.Where(static node => node.Category == "Atom").ToArray();
        Assert.NotEmpty(atomNodes);
        Assert.All(atomNodes, node => Assert.NotNull(node.Instances));
        var instances = atomNodes.SelectMany(static node => node.Instances!.Instances).ToArray();
        Assert.Equal(36, instances.Length);
        Assert.Contains(instances, instance => instance.Tag is { Domain: "cellSite", Location: { } location } && location.LinearIndex >= 0);
        Assert.Contains(result.Scene.Nodes, static node => node.Category == "Cell");
        Assert.All(result.Scene.Nodes.Where(static node => node.Category == "Atom"), node =>
        {
            Assert.NotNull(node.Tag);
            Assert.Equal("cellSite", node.Tag!.Domain);
        });
        Assert.Contains(instances, instance => instance.Scale.X > 0.2f);
        Assert.Contains(instances, instance => instance.Tag!.Detail!.StartsWith("occupancy:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RenderBoxClippingOmitsAtomsOutsideFractionalBounds()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var clipped = ViewerTestSupport.ProjectRequest(
            entry,
            ViewerScenePresentation.Embedded with
            {
                RenderBox = new Mocassin.Core.Model.RenderBoxSettings(
                    ImmutableArray.Create(0.2, 0.2, 0.2),
                    ImmutableArray.Create(0.55, 0.55, 0.55),
                    true),
            });
        var result = new ViewerSceneBuilder(new ViewerModelService()).Build(clipped);

        Assert.NotNull(result.Scene);
        Assert.True(result.Statistics.Atoms < 36);
        Assert.True(result.Statistics.Atoms > 0);
    }

    [Fact]
    public async Task NewlyAddedCandidateSiteAndStabilityEditUseCandidateSiteMetadata()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var site = entry.Project.Structure.Sites.First(candidate => candidate.Name == "O");
        var detail = new CellSiteDetailViewModel(
            site,
            isNew: false,
            entry.Project,
            new StructurePreviewService(),
            new StructureValidator());
        Assert.NotNull(detail.EmbeddedViewer.Result);

        detail.Stability = SiteStability.Unstable;
        detail.RefreshPreviewNow();

        Assert.NotNull(detail.EmbeddedViewer.Result);
        var scene = detail.EmbeddedViewer.Result!.Scene!;
        var atomNodes = scene.Nodes.Where(static node => node.Category == "Atom").ToArray();
        var candidateInstances = atomNodes
            .SelectMany(static node => node.Instances?.Instances ?? [])
            .Where(instance => instance.Tag?.ObjectId == site.Id.Value)
            .ToArray();
        Assert.NotEmpty(candidateInstances);
        Assert.All(candidateInstances, instance => Assert.Equal("candidate", instance.Tag!.Detail));
        Assert.Contains(atomNodes, static node => node.Material.Opacity < 1f && node.Material.Preset == MaterialPreset.Unstable);

        var newId = Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5e99");
        var newSite = new CellSite(
            CellSiteId.Create(newId),
            "New candidate",
            new Fractional3(0.5, 0.5, 0.5),
            site.ParticleSetId,
            SiteStability.Stable);
        var added = new CellSiteDetailViewModel(
            newSite,
            isNew: true,
            entry.Project,
            new StructurePreviewService(),
            new StructureValidator());
        added.FieldA = "0.5";
        added.FieldB = "0.5";
        added.FieldC = "0.5";
        added.RefreshPreviewNow();

        var addedInstances = added.EmbeddedViewer.Result!.Scene!.Nodes
            .Where(static node => node.Category == "Atom")
            .SelectMany(static node => node.Instances?.Instances ?? [])
            .ToArray();
        Assert.Contains(addedInstances, instance => instance.Tag?.ObjectId == newId && instance.Tag!.Detail == "candidate");
        added.EmbeddedViewer.SetSelectedTag(new SceneTag("cellSite", newId, Detail: "candidate"));
        Assert.Equal(newId, added.EmbeddedViewer.SelectedTag?.ObjectId);
    }

    [Fact]
    public async Task ProjectSceneBuilderSetsGuidesLabelsAndSummaryText()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var presentation = ViewerScenePresentation.Embedded with
        {
            ShowCell = true,
            ShowAtoms = true,
            ShowLabels = true,
            ShowIndices = true,
            ShowAxes = true,
            ShowScaleBar = true,
        };
        var result = new ViewerSceneBuilder(new ViewerModelService()).Build(ViewerTestSupport.ProjectRequest(entry, presentation));

        Assert.NotNull(result.Scene);
        Assert.True(result.Scene!.Guides.SiteLabels);
        Assert.True(result.Scene.Guides.Indices);
        Assert.True(result.Scene.Guides.Axes);
        Assert.True(result.Scene.Guides.ScaleBar);
        Assert.True(result.Scene.Labels.Length >= 3);
        Assert.Contains(result.Scene.Nodes, static node => node.Kind == SceneNodeKind.Label && !node.IsVisible);
        Assert.Contains("atom(s)", result.SummaryText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FailedJobLatticeFallbackRendersDefaultOccupancyParticleTagsColorsAndEnergyIndices()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var template = entry.Project.Parameterizations.Single();
        var presentation = ViewerScenePresentation.Embedded with
        {
            ShowTransitions = false,
            ShowPairs = false,
            ShowClusters = false,
            Overlay = new ViewerEnergyOverlayOptions(true, template.Id.Value, template.Name),
        };
        var service = ViewerTestSupport.CreateSceneService();
        var baseline = await service.GetSceneAsync(ViewerTestSupport.ProjectRequest(entry, presentation));
        var fallback = await service.GetSceneAsync(ViewerTestSupport.ProjectRequest(
            entry,
            presentation,
            occupancy: new ViewerOccupancyRequest.JobLattice(JobTemplateId.New(), 0, 0, 0)));

        Assert.True(fallback.UsesDefaultOccupancy);
        Assert.NotNull(fallback.Lattice);
        Assert.Equal(ViewerOccupancyKind.Default, fallback.Lattice!.Kind);
        var snapshot = new ViewerModelService().Create(new ViewerModelRequest(
            entry.Project,
            template.Id.Value,
            new ViewerOccupancyRequest.JobLattice(JobTemplateId.New(), 0, 0, 0))).Snapshot;
        Assert.NotNull(snapshot);

        var baselineAtoms = AtomInstances(baseline.Scene!);
        var fallbackAtoms = AtomInstances(fallback.Scene!);
        Assert.Equal(36, baselineAtoms.Length);
        Assert.Equal(baselineAtoms, fallbackAtoms);

        var compiledParticleKeys = snapshot!.Particles
            .Select(static particle => particle.Id.Value.ToString("D"))
            .ToHashSet(StringComparer.Ordinal);
        var siteKeys = snapshot.Sites
            .Select(static site => site.Id.Value.ToString("D"))
            .ToHashSet(StringComparer.Ordinal);
        var stablePs = snapshot.Positions
            .Where(static position => position.Stability == SiteStability.Stable)
            .Select(static position => position.P)
            .ToHashSet();
        var stableFallback = fallbackAtoms
            .Where(instance => instance.Tag.Location is { } location && stablePs.Contains(location.PositionP))
            .ToArray();
        Assert.NotEmpty(stableFallback);
        Assert.All(stableFallback, instance =>
        {
            Assert.Contains(instance.Tag.StableId!, compiledParticleKeys);
            Assert.DoesNotContain(instance.Tag.StableId!, siteKeys);
        });
        Assert.Contains("occupancy:Default", fallbackAtoms[0].Tag.Detail, StringComparison.Ordinal);
    }

    private static (SceneTag Tag, RenderColor Color)[] AtomInstances(Scene scene) =>
        scene.Nodes.Where(static node => node.Category == "Atom")
            .SelectMany(static node => node.Instances!.Instances)
            .Select(static instance => (
                instance.Tag!,
                Color: instance.Color ?? new RenderColor(0, 0, 0)))
            .OrderBy(static item => item.Item1.Location?.LinearIndex ?? -1)
            .ToArray();

    [Fact]
    public async Task SiteEnergyOverlayChangesAtomColorsUsingCompiledParticleValues()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var template = entry.Project.Parameterizations.Single();
        var plain = await ViewerTestSupport.CreateSceneService().GetSceneAsync(
            ViewerTestSupport.ProjectRequest(entry, ViewerScenePresentation.Embedded with
            {
                ShowTransitions = false,
                ShowPairs = false,
                ShowClusters = false,
                Overlay = new ViewerEnergyOverlayOptions(false, template.Id.Value, template.Name),
            }));
        var overlay = await ViewerTestSupport.CreateSceneService().GetSceneAsync(
            ViewerTestSupport.ProjectRequest(entry, ViewerScenePresentation.Embedded with
            {
                ShowTransitions = false,
                ShowPairs = false,
                ShowClusters = false,
                Overlay = new ViewerEnergyOverlayOptions(true, template.Id.Value, template.Name),
            }));
        var plainColors = plain.Scene!.Nodes.Where(static node => node.Category == "Atom")
            .Select(static node => node.Material.Color).ToArray();
        var overlayColors = overlay.Scene!.Nodes.Where(static node => node.Category == "Atom")
            .Select(static node => node.Material.Color).ToArray();
        Assert.NotEmpty(plainColors);
        Assert.NotEmpty(overlayColors);
        Assert.NotEqual(plainColors, overlayColors);
    }

    [Fact]
    public async Task PresentationSettingsScaleAtomsBondsArrowsViewCubeAndPalette()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var baseline = ViewerTestSupport.ProjectRequest(entry, ViewerScenePresentation.Embedded with
        {
            ShowCell = false,
            ShowAtoms = true,
            ShowTransitions = true,
            ShowPairs = true,
            ShowClusters = false,
            AtomScale = 1.0,
            BondRadius = 1.0,
            ArrowThickness = 1.0,
            ShowViewCube = true,
            ColorBlindSafePalette = false,
        });
        var scaled = ViewerTestSupport.ProjectRequest(entry, ViewerScenePresentation.Embedded with
        {
            ShowCell = false,
            ShowAtoms = true,
            ShowTransitions = true,
            ShowPairs = true,
            ShowClusters = false,
            AtomScale = 2.0,
            BondRadius = 2.0,
            ArrowThickness = 2.0,
            ShowViewCube = false,
            ColorBlindSafePalette = true,
        });
        var service = ViewerTestSupport.CreateSceneService();
        var first = await service.GetSceneAsync(baseline);
        var second = await service.GetSceneAsync(scaled);
        var firstAtom = first.Scene!.Nodes.First(static node => node.Category == "Atom").Instances!.Instances[0];
        var secondAtom = second.Scene!.Nodes.First(static node => node.Category == "Atom").Instances!.Instances[0];
        Assert.Equal(firstAtom.Scale.X * 2f, secondAtom.Scale.X, 4);
        var firstPair = first.Scene.Nodes.First(static node => node.Category == "Pair");
        var secondPair = second.Scene.Nodes.First(static node => node.Category == "Pair");
        Assert.True(
            System.Numerics.Vector3.TransformNormal(System.Numerics.Vector3.UnitY, secondPair.Transform.Matrix).Length() >
            System.Numerics.Vector3.TransformNormal(System.Numerics.Vector3.UnitY, firstPair.Transform.Matrix).Length());
        var firstArrow = first.Scene.Nodes.FirstOrDefault(static node => node.Kind == SceneNodeKind.Arrow);
        var secondArrow = second.Scene.Nodes.FirstOrDefault(static node => node.Kind == SceneNodeKind.Arrow);
        if (firstArrow is not null && secondArrow is not null)
        {
            Assert.True(
                System.Numerics.Vector3.TransformNormal(System.Numerics.Vector3.UnitY, secondArrow.Transform.Matrix).Length() >
                System.Numerics.Vector3.TransformNormal(System.Numerics.Vector3.UnitY, firstArrow.Transform.Matrix).Length());
        }

        Assert.False(second.Scene.Guides.ViewCube);
        Assert.NotEqual(
            first.Scene.Nodes.First(static node => node.Category == "Atom").Material.Color,
            second.Scene.Nodes.First(static node => node.Category == "Atom").Material.Color);
    }
}
