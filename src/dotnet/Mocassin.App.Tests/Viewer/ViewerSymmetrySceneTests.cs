// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors.Energy;
using Mocassin.App.ViewModels.Editors.Energy.Clusters;
using Mocassin.App.ViewModels.Editors.Transitions.Kmc;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.ViewModels.Viewer.Scene;
using Mocassin.App.Composition;
using Mocassin.Packages.Energy;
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
        Assert.Contains(clusterNodes, static node => node.Tag!.Detail == "centre");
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
        Assert.Contains(tags, static tag => tag!.Detail == "centre");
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
        var baseRequest = ViewerTestSupport.ProjectRequest(entry, ViewerScenePresentation.Embedded with
        {
            ShowTransitions = false,
            ShowPairs = true,
            ShowClusters = true,
        });
        var baseResult = await ViewerTestSupport.CreateSceneService().GetSceneAsync(baseRequest);
        var equivalentsRequest = ViewerTestSupport.ProjectRequest(entry, ViewerScenePresentation.Embedded with
        {
            ShowTransitions = false,
            ShowPairs = true,
            ShowClusters = true,
            ShowPairEquivalents = true,
            ShowClusterEquivalents = true,
        });
        var equivalents = await ViewerTestSupport.CreateSceneService().GetSceneAsync(equivalentsRequest);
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
}
