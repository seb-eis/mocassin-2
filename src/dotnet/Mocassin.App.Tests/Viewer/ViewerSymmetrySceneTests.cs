// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors.Energy;
using Mocassin.App.ViewModels.Editors.Energy.Clusters;
using Mocassin.App.ViewModels.Editors.Transitions.Kmc;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.ViewModels.Viewer.Scene;
using Mocassin.App.Composition;
using Mocassin.Packages.Energy;
using Mocassin.Packages.Visualization;
using Mocassin.Core.Model.Transitions;
using Mocassin.Rendering.Scenes;
using Mocassin.Symmetry.Energy;
using Mocassin.Symmetry.Structure;
using Mocassin.Symmetry.Transitions;

namespace Mocassin.App.Tests.Viewer;

/// <summary>
/// Transition, pair, and cluster scene builders use supplied previews and symmetry-equivalent geometry.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ViewerSymmetrySceneTests
{
    [Fact]
    public async Task TransitionPreviewBuildsReferenceAndLocalPathStylingWithTypedTags()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        using var editor = new KineticTransitionEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            new TransitionPreviewService(),
            new TransitionPathValidator());
        var transition = entry.Project.KineticTransitions.Single();
        Assert.True(editor.RequestSelection(transition.Id.Value));
        var detail = Assert.IsType<KineticTransitionDetailViewModel>(editor.Detail);

        Assert.NotNull(detail.EmbeddedViewer.Result?.Scene);
        var nodes = detail.EmbeddedViewer.Result!.Scene!.Nodes
            .Where(static node => node.Category == "Transition")
            .ToArray();
        Assert.NotEmpty(nodes);
        Assert.All(nodes, node =>
        {
            Assert.Equal("kineticTransition", node.Tag!.Domain);
            Assert.Equal(transition.Id.Value, node.Tag.ObjectId);
            Assert.StartsWith("path:", node.Tag.StableId, StringComparison.Ordinal);
        });
        Assert.Contains(nodes, static node => node.Kind == SceneNodeKind.Arrow);

        var newer = ViewerTestSupport.CreateSceneService();
        var request = detail.EmbeddedViewer.Request!;
        var local = await newer.GetSceneAsync(request);
        Assert.Equal(nodes.Length, local.Scene!.Nodes.Count(static node => node.Category == "Transition"));
    }

    [Fact]
    public async Task PairAndClusterNodesCarryStableIdsAndEnergyMetadata()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var request = ViewerTestSupport.ProjectRequest(
            entry,
            ViewerScenePresentation.Embedded with
            {
                ShowPairs = true,
                ShowClusters = true,
                ShowTransitions = false,
                Overlay = new ViewerEnergyOverlayOptions(true, null, null),
            });
        var result = await ViewerTestSupport.CreateSceneService().GetSceneAsync(request);

        Assert.NotNull(result.Scene);
        var pairNodes = result.Scene!.Nodes.Where(static node => node.Category == "Pair").ToArray();
        Assert.NotEmpty(pairNodes);
        Assert.All(pairNodes, node => Assert.Equal("pair", node.Tag!.Domain));
        Assert.Contains(pairNodes, static node => node.Tag!.Detail!.Contains("energy:", StringComparison.Ordinal));
        var clusterNodes = result.Scene.Nodes.Where(static node => node.Category == "Cluster").ToArray();
        Assert.NotEmpty(clusterNodes);
        Assert.All(clusterNodes, node => Assert.Equal("cluster", node.Tag!.Domain));
        Assert.Contains(clusterNodes, node =>
            node.Tag!.Detail!.StartsWith("centre;", StringComparison.Ordinal) &&
            node.Tag.Detail.Contains("energy:", StringComparison.Ordinal) &&
            node.Tag.Detail.Contains("status:resolved", StringComparison.Ordinal));
    }

    [Fact]
    public void ClusterEnergyLookupUsesGeometryCellOffsetsAndPeriodicSupercellParticles()
    {
        var clusterId = new Mocassin.Core.Ids.ClusterId(Guid.NewGuid());
        var canonicalCode = 1UL | (2UL << 6);
        var cluster = new ViewerClusterSnapshot(
            0,
            "cluster-energy",
            clusterId,
            0,
            0,
            [0, 1],
            [new Mocassin.Core.Geometry.Vector4I(0, 0, 0, 0), new Mocassin.Core.Geometry.Vector4I(-1, 0, 0, 1)])
        {
            Occupations =
            [
                new ViewerClusterOccupationSnapshot(
                    canonicalCode,
                    [1, 2],
                    [canonicalCode]),
            ],
        };
        var particles = new byte[16];
        Array.Fill(particles, (byte)4);
        particles[0] = 1;
        particles[1] = 3;
        particles[9] = 2;
        var lattice = new ViewerLatticeSnapshot(
            ViewerOccupancyKind.JobLattice,
            2,
            2,
            2,
            2,
            [.. particles],
            "job");
        var energy = new ViewerEnergySnapshot(
            Guid.NewGuid(),
            "parameters",
            "signature",
            "parameterization",
            [],
            [new ViewerClusterEnergyTable(0, "cluster-energy", clusterId, [-1.25])],
            [],
            [],
            -1.25,
            -1.25);

        Assert.Equal(-1.25, ViewerSceneBuilder.ClusterEnergyValue(cluster, lattice, energy), 6);
    }

    [Fact]
    public async Task ClusterPreviewUsesSuppliedGeometryPreviewAndSelectedOffset()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = new EnergyClustersEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            new EnergyPreviewService(),
            new EnergyGeometryPreviewService(),
            new EnergyGeometryValidator(),
            TimeProvider.System,
            new InlineUiDispatcher(),
            new EnergyCompilePreviewSource(new EnergyCompilePreviewService()),
            new EnergyPreviewController(),
            new ProjectDocumentHasher());
        var cluster = entry.Project.Model.Clusters.Single();
        Assert.True(editor.RequestSelection(cluster.Id.Value));
        var detail = Assert.IsType<ClusterDetailViewModel>(editor.Detail);
        detail.RefreshPreviewNow();
        detail.SelectedOffsetRow = detail.OffsetRows[0];
        detail.RefreshPreviewNow();

        var scene = detail.EmbeddedViewer.Result!.Scene!;
        var tags = scene.Nodes
            .Where(static node => node.Category == "Cluster")
            .Select(static node => node.Tag)
            .Where(static tag => tag is not null)
            .ToArray();
        Assert.Contains(tags, static tag => tag!.Detail!.StartsWith("centre;", StringComparison.Ordinal));
        Assert.Contains(tags, static tag => tag!.Detail != null && tag.Detail.StartsWith("offset:0", StringComparison.Ordinal));
        Assert.True(detail.PreviewSummary.HasData);
    }

    [Fact]
    public async Task FullPathsTranslatePeriodicallyAndFullWithClipClipsToRenderBox()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var transition = entry.Project.KineticTransitions.Single();
        var preview = new TransitionPreviewService().TryCreatePreview(transition, entry.Project, 1, 1, 1, out _);
        Assert.NotNull(preview);
        var structure = new StructurePreviewService().TryCreatePreview(entry.Project.Structure, 1, 1, 1, out _);
        Assert.NotNull(structure);
        var modeCounts = new Dictionary<TransitionPathMode, int>();
        foreach (var mode in new[] { TransitionPathMode.None, TransitionPathMode.Local, TransitionPathMode.Full, TransitionPathMode.FullWithClip })
        {
            var source = new TransitionSceneSource(
                entry.Project,
                structure!,
                preview!,
                TransitionRef.From(transition.Id),
                mode,
                null);
            var result = await ViewerTestSupport.CreateSceneService().GetSceneAsync(
                new ViewerSceneRequest(source, ViewerScenePresentation.Embedded with
                {
                    ShowCell = false,
                    ShowAtoms = false,
                    ShowPairs = false,
                    ShowClusters = false,
                    TransitionPathMode = mode,
                }));
            modeCounts[mode] = result.Scene!.Nodes.Count(static node => node.Category == "Transition");
        }

        Assert.True(modeCounts[TransitionPathMode.Local] >= modeCounts[TransitionPathMode.None]);
        Assert.True(modeCounts[TransitionPathMode.Full] > modeCounts[TransitionPathMode.Local]);
        Assert.True(modeCounts[TransitionPathMode.FullWithClip] > 0);
        Assert.True(modeCounts[TransitionPathMode.FullWithClip] <= modeCounts[TransitionPathMode.Full]);
    }

    [Fact]
    public async Task PairAndClusterEquivalentTogglesIncreaseGeometryAndPreserveTags()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var shared = ViewerTestSupport.CreateSceneService();
        var baseRequest = ViewerTestSupport.ProjectRequest(entry, ViewerScenePresentation.Embedded with
        {
            ShowTransitions = false,
            ShowPairs = true,
            ShowClusters = true,
        });
        var baseResult = await shared.GetSceneAsync(baseRequest);
        var equivalentsRequest = ViewerTestSupport.ProjectRequest(entry, ViewerScenePresentation.Embedded with
        {
            ShowTransitions = false,
            ShowPairs = true,
            ShowClusters = true,
            ShowPairEquivalents = true,
            ShowClusterEquivalents = true,
        });
        var equivalents = await shared.GetSceneAsync(equivalentsRequest);
        Assert.NotEqual(baseRequest.Presentation, equivalentsRequest.Presentation);
        Assert.NotSame(baseResult, equivalents);
        Assert.NotEqual(baseResult.CacheKey, equivalents.CacheKey);
        Assert.Equal(2, shared.CachedSceneCount);
        Assert.True(
            equivalents.Scene!.Nodes.Count(static node => node.Category == "Pair") >
            baseResult.Scene!.Nodes.Count(static node => node.Category == "Pair"));
        Assert.True(
            equivalents.Scene.Nodes.Count(static node => node.Category == "Cluster") >
            baseResult.Scene.Nodes.Count(static node => node.Category == "Cluster"));
        Assert.All(
            equivalents.Scene.Nodes.Where(static node => node.Category is "Pair" or "Cluster"),
            static node => Assert.NotNull(node.Tag));
    }

    [Fact]
    public async Task SharedCacheSeparatesStyleColorRenderBoxSelectedTargetAndCandidateMetadataKeys()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var shared = ViewerTestSupport.CreateSceneService();
        var site = entry.Project.Structure.Sites.First();
        var basePresentation = ViewerScenePresentation.Embedded with
        {
            ShowTransitions = false,
            ShowPairs = false,
            ShowClusters = false,
        };
        var baseRequest = ViewerTestSupport.ProjectRequest(entry, basePresentation);
        var baseResult = await shared.GetSceneAsync(baseRequest);

        var redStyle = new Mocassin.Rendering.Scenes.ViewerStyleOverrides(
            new Dictionary<string, Mocassin.Rendering.Scenes.ViewerObjectStyle>
            {
                ["Atom"] = new(Color: new Mocassin.Rendering.Scenes.RenderColor(250, 20, 20)),
            },
            new Dictionary<Guid, Mocassin.Rendering.Scenes.ViewerObjectStyle>());
        var blueStyle = redStyle with
        {
            ByCategory = new Dictionary<string, Mocassin.Rendering.Scenes.ViewerObjectStyle>
            {
                ["Atom"] = new(Color: new Mocassin.Rendering.Scenes.RenderColor(20, 20, 250)),
            },
        };
        var redResult = await shared.GetSceneAsync(ViewerTestSupport.ProjectRequest(entry, basePresentation with { StyleOverrides = redStyle }));
        var blueResult = await shared.GetSceneAsync(ViewerTestSupport.ProjectRequest(entry, basePresentation with { StyleOverrides = blueStyle }));
        Assert.NotEqual(redResult.CacheKey, blueResult.CacheKey);
        Assert.NotEqual(
            redResult.Scene!.Nodes.First(static node => node.Category == "Atom").Material.Color,
            blueResult.Scene!.Nodes.First(static node => node.Category == "Atom").Material.Color);

        var boxed = await shared.GetSceneAsync(ViewerTestSupport.ProjectRequest(entry, basePresentation with
        {
            RenderBox = new Mocassin.Core.Model.RenderBoxSettings([0, 0, 0], [0.6, 0.6, 0.6], true),
        }));
        Assert.NotEqual(baseResult.CacheKey, boxed.CacheKey);

        var targetRequest = baseRequest with { SelectedTag = new SceneTag("cellSite", site.Id.Value) };
        var targeted = await shared.GetSceneAsync(targetRequest);
        Assert.NotEqual(baseResult.CacheKey, targeted.CacheKey);

        var candidateProject = entry.Project;
        var preview = new StructurePreviewService().TryCreatePreview(candidateProject.Structure, 1, 1, 1, out _)!;
        var sites = new[]
        {
            new StructureSceneSite(
                new Mocassin.Core.Ids.CellSiteId(site.Id.Value),
                "Original",
                0,
                site.Fractional,
                site.Stability,
                site.ParticleSetId,
                [0]),
        };
        var firstStructure = new ViewerSceneRequest(
            new StructureSceneSource(candidateProject, candidateProject.Structure, preview, [.. sites], null, new HashSet<int>()),
            basePresentation with { ShowAtoms = true });
        var secondStructure = new ViewerSceneRequest(
            new StructureSceneSource(candidateProject, candidateProject.Structure, preview, [.. sites.Select(static item => item with { Name = "Renamed" })], null, new HashSet<int>()),
            basePresentation with { ShowAtoms = true });
        var firstCandidate = await shared.GetSceneAsync(firstStructure);
        var secondCandidate = await shared.GetSceneAsync(secondStructure);
        Assert.NotEqual(firstCandidate.CacheKey, secondCandidate.CacheKey);
        Assert.NotSame(firstCandidate, secondCandidate);
    }

    [Fact]
    public async Task ClusterGeometryEncodingsOffsetSurroundingPositionsAndEnergyMetadata()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "step-11-cluster-expansion", "step-11-cluster-expansion.mocprj");
        var template = entry.Project.Parameterizations.FirstOrDefault();
        var model = new Mocassin.Packages.Visualization.ViewerModelService().Create(
            new Mocassin.Packages.Visualization.ViewerModelRequest(
                entry.Project,
                template?.Id.Value,
                new Mocassin.Packages.Visualization.ViewerOccupancyRequest.Default()));
        var cluster = model.Snapshot!.Clusters.Single();
        Assert.Contains(cluster.GeometryEncodings, static encoding => encoding.A != 0 || encoding.B != 0 || encoding.C != 0);
        var request = ViewerTestSupport.ProjectRequest(
            entry,
            new Mocassin.App.ViewModels.Viewer.Scene.ViewerScenePresentation(
                Mode: Mocassin.App.ViewModels.Viewer.Scene.ViewerSceneMode.EmbeddedPreview,
                ShowCell: false,
                ShowAtoms: false,
                ShowTransitions: false,
                ShowPairs: false,
                ShowClusters: true,
                Quality: 0));
        var result = await ViewerTestSupport.CreateSceneService().GetSceneAsync(request);
        var marker = result.Scene!.Nodes.First(node => node.NodeId.Contains($":0:marker", StringComparison.Ordinal));
        var expected = new System.Numerics.Vector3(
            (float)model.Snapshot.Positions.First(position => position.P == cluster.SitePIndices[1]).Cartesian.X,
            (float)model.Snapshot.Positions.First(position => position.P == cluster.SitePIndices[1]).Cartesian.Y,
            (float)model.Snapshot.Positions.First(position => position.P == cluster.SitePIndices[1]).Cartesian.Z);
        var encoding = cluster.GeometryEncodings[1];
        expected += System.Numerics.Vector3.Transform(
            new System.Numerics.Vector3(encoding.A, encoding.B, encoding.C),
            result.Scene.Box.CellBasis);
        var actual = System.Numerics.Vector3.Transform(System.Numerics.Vector3.Zero, marker.Transform.Matrix);
        Assert.True(System.Numerics.Vector3.Distance(expected, actual) < 1e-3f);
        Assert.Contains("encoding:", marker.Tag!.Detail, StringComparison.Ordinal);
        Assert.Contains("energy:", marker.Tag.Detail, StringComparison.Ordinal);
        Assert.Contains("status:resolved", marker.Tag.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ClusterPreviewPreservesUnresolvedAndFilteredStatusInTagsAndWarnings()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var structurePreview = new StructurePreviewService().TryCreatePreview(entry.Project.Structure, 1, 1, 1, out _)!;
        var centerSite = entry.Project.Structure.Sites.First();
        var preview = new ClusterGeometryPreview(
            centerSite.Id,
            0,
            centerSite.Fractional,
            new Mocassin.Core.Geometry.Cartesian3(0, 0, 0),
            [
                new ClusterGeometryPoint(
                    0,
                    new Mocassin.Core.Geometry.Fractional3(0.25, 0, 0),
                    ClusterGeometryPointStatus.Unresolved,
                    0,
                    null,
                    null,
                    null,
                    false,
                    false,
                    false),
                new ClusterGeometryPoint(
                    1,
                    new Mocassin.Core.Geometry.Fractional3(0, 0.25, 0),
                    ClusterGeometryPointStatus.Filtered,
                    0,
                    centerSite.Id,
                    new Mocassin.Core.Geometry.Cartesian3(0, 1, 0),
                    1,
                    true,
                    false,
                    false),
            ]);
        var source = new Mocassin.App.ViewModels.Viewer.Scene.ClusterSceneSource(
            entry.Project,
            structurePreview,
            preview,
            entry.Project.Model.Clusters.First().Id.Value,
            SelectedOffsetIndex: 1);
        var request = new Mocassin.App.ViewModels.Viewer.Scene.ViewerSceneRequest(
            source,
            Mocassin.App.ViewModels.Viewer.Scene.ViewerScenePresentation.Embedded with
            {
                ShowCell = false,
                ShowAtoms = false,
                ShowTransitions = false,
                ShowPairs = false,
                ShowClusters = true,
            });
        var result = await ViewerTestSupport.CreateSceneService().GetSceneAsync(request);
        var tags = result.Scene!.Nodes
            .Where(static node => node.Category == "Cluster")
            .Select(static node => node.Tag!)
            .ToArray();
        Assert.Contains(tags, static tag => tag.Detail!.Contains("status:Unresolved", StringComparison.Ordinal));
        Assert.Contains(tags, static tag => tag.Detail!.Contains("status:Filtered", StringComparison.Ordinal) && tag.Detail.Contains("filtered:True", StringComparison.Ordinal));
        Assert.Contains(result.Warnings, warning => warning.Contains("Unresolved", StringComparison.Ordinal) && warning.Contains("Filtered", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FullTransitionPlacementCapEmitsVisibleWarning()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var transition = entry.Project.KineticTransitions.Single();
        var preview = new TransitionPreviewService().TryCreatePreview(transition, entry.Project, 1, 1, 1, out _)!;
        var structure = new StructurePreviewService().TryCreatePreview(entry.Project.Structure, 1, 1, 1, out _)!;
        var source = new Mocassin.App.ViewModels.Viewer.Scene.TransitionSceneSource(
            entry.Project,
            structure,
            preview,
            Mocassin.Core.Model.Transitions.TransitionRef.From(transition.Id),
            Mocassin.App.ViewModels.Viewer.Scene.TransitionPathMode.Full,
            null);
        var result = await ViewerTestSupport.CreateSceneService().GetSceneAsync(
            new Mocassin.App.ViewModels.Viewer.Scene.ViewerSceneRequest(
                source,
                Mocassin.App.ViewModels.Viewer.Scene.ViewerScenePresentation.Embedded with
                {
                    ShowCell = false,
                    ShowAtoms = false,
                    ShowPairs = false,
                    ShowClusters = false,
                    TransitionPathMode = Mocassin.App.ViewModels.Viewer.Scene.TransitionPathMode.Full,
                    RenderBox = new Mocassin.Core.Model.RenderBoxSettings([-4, -4, -4], [4, 4, 4], true),
                }));
        Assert.Contains(result.Warnings, warning =>
            warning.Contains("capped", StringComparison.OrdinalIgnoreCase) &&
            warning.Contains("[-2,2]", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RadialShellUsesEffectiveFiltersAndDrawsThreeDimensionalCutoffShell()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var site = entry.Project.Structure.Sites.First();
        var baseShell = new EnergyGeometryPreviewService().TryCreateShell(entry.Project.Model, site.Id, out _)!;
        var point = baseShell.Points.First(candidate => candidate.SiteId != site.Id);
        var structure = new StructurePreviewService().TryCreatePreview(entry.Project.Structure, 1, 1, 1, out _)!;
        var filter = new Mocassin.Core.Model.Energy.InteractionFilter(
            new Mocassin.Core.Units.LengthAngstrom(Math.Max(0, point.DistanceAngstrom - 0.01)),
            new Mocassin.Core.Units.LengthAngstrom(point.DistanceAngstrom + 0.01),
            site.Id,
            point.SiteId);
        var environment = entry.Project.Model.StableEnvironment ?? Mocassin.Core.Model.Energy.StableEnvironment.Default;
        var filteredModel = entry.Project.Model with
        {
            StableEnvironment = environment with { Filters = [filter] },
        };
        var shell = new EnergyGeometryPreviewService().TryCreateShell(filteredModel, site.Id, out _)!;
        Assert.Contains(shell.Points, static candidate => candidate.FilterIndices.Contains(0));
        var filteredProject = entry.Project with { Model = filteredModel };
        var source = new Mocassin.App.ViewModels.Viewer.Scene.EnergyShellSceneSource(
            filteredProject,
            structure,
            shell,
            environment.Cutoff.Value,
            [filter],
            [0],
            0);
        var result = await ViewerTestSupport.CreateSceneService().GetSceneAsync(
            new Mocassin.App.ViewModels.Viewer.Scene.ViewerSceneRequest(
                source,
                Mocassin.App.ViewModels.Viewer.Scene.ViewerScenePresentation.Embedded with
                {
                    ShowCell = false,
                    ShowAtoms = false,
                    ShowTransitions = false,
                    ShowPairs = false,
                    ShowClusters = false,
                }));
        Assert.NotNull(result.Scene);
        Assert.Contains(result.Scene!.Nodes, static node => node.NodeId.StartsWith("shell:cutoff:xy:", StringComparison.Ordinal));
        Assert.Contains(result.Scene.Nodes, static node => node.NodeId.StartsWith("shell:cutoff:xz:", StringComparison.Ordinal));
        Assert.Contains(result.Scene.Nodes, static node => node.NodeId.StartsWith("shell:cutoff:yz:", StringComparison.Ordinal));
        Assert.Contains(result.Scene.Nodes, static node => node.NodeId.StartsWith("shell:cutoff:box:", StringComparison.Ordinal));
        Assert.Contains(result.Scene.Nodes, static node =>
            node.Tag?.Detail?.Contains("filtered:True", StringComparison.Ordinal) == true &&
            node.Tag.Detail.Contains("selectedFilter:True", StringComparison.Ordinal));
        Assert.Contains(result.Scene.Nodes, static node =>
            node.Tag?.Detail?.Contains("effectiveFilters:1", StringComparison.Ordinal) == true);
        Assert.Contains(result.Warnings, warning => warning.Contains("removed by 1 effective filter", StringComparison.OrdinalIgnoreCase));
    }
}
