// SPDX-License-Identifier: MIT

using Avalonia.Controls;
using Avalonia.VisualTree;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.Packages.Energy;
using Mocassin.Packages.Jobs;
using Mocassin.Packages.Jobs.Preview;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Energy;
using Mocassin.App.ViewModels.Viewer.Settings;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Editors.Navigation;
using Mocassin.App.ViewModels.Editors.Energy.Clusters;
using Mocassin.App.ViewModels.Editors.Lattice;
using Mocassin.App.ViewModels.Editors.Lattice.Preview;
using Mocassin.App.ViewModels.Editors.Sites;
using Mocassin.App.ViewModels.Editors.Transitions.Kmc;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.ViewModels.Settings;
using Mocassin.App.Views;
using Mocassin.Symmetry.Energy;
using Mocassin.Symmetry.Structure;
using Mocassin.Symmetry.Transitions;
using Mocassin.Core.Diagnostics;
using Mocassin.Rendering.Scenes;
using Mocassin.Core.Model.Jobs;

namespace Mocassin.App.Tests.Viewer;

/// <summary>
/// Old 2D controls/types are gone and Sites, KMC, cluster, stable/unstable, and doping previews embed ViewerControl.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class EmbeddedPreviewReplacementTests
{
    private static readonly string[] removedTypes =
    [
        "CellSiteProjectionControl",
        "KineticPathProjectionControl",
        "ClusterMiniPreviewControl",
        "EnergyRingDiagramControl",
        "SiteProjection",
        "SiteProjectionPointViewModel",
        "KineticPathProjectionBuilder",
        "KineticPathProjectionPointViewModel",
        "EnergyRingDiagramViewModel",
        "EnergyRingPointViewModel",
        "EnergyRingDistanceViewModel",
        "ClusterMiniPreviewViewModel",
        "ClusterMiniPreviewPointViewModel",
    ];

    [Fact]
    public void NoOldProjectionControlsOrViewModelTypesRemain()
    {
        var viewTypes = typeof(AppViewsModule).Assembly.GetTypes().Select(static type => type.Name).ToArray();
        var viewModelTypes = typeof(ViewerTestSupport).Assembly.GetTypes().Select(static type => type.Name).ToArray();
        var all = viewTypes.Concat(viewModelTypes).ToArray();
        foreach (var removed in removedTypes)
        {
            Assert.DoesNotContain(removed, all);
        }

        var viewRoot = RepositoryPaths.Combine("src", "dotnet", "Mocassin.App.Views", "Editors");
        var files = Directory.EnumerateFiles(viewRoot, "*.axaml", SearchOption.AllDirectories).ToArray();
        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("CellSiteProjectionControl", text, StringComparison.Ordinal);
            Assert.DoesNotContain("KineticPathProjectionControl", text, StringComparison.Ordinal);
            Assert.DoesNotContain("ClusterMiniPreviewControl", text, StringComparison.Ordinal);
            Assert.DoesNotContain("EnergyRingDiagramControl", text, StringComparison.Ordinal);
        }

        foreach (var expected in new[]
                 {
                     "Editors/Sites/CellSiteDetailView.axaml",
                     "Editors/Transitions/Kmc/KineticTransitionDetailView.axaml",
                     "Editors/Energy/Clusters/ClusterDetailView.axaml",
                     "Editors/Energy/StableEnvironmentFormView.axaml",
                     "Editors/Energy/UnstableEnvironmentDetailView.axaml",
                     "Editors/Lattice/DopingEditorAuxiliaryView.axaml",
                 })
        {
            var text = File.ReadAllText(RepositoryPaths.Combine("src", "dotnet", "Mocassin.App.Views", expected));
            Assert.Contains("viewer:ViewerControl", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task SitesKmcClusterStableUnstableAndDopingExposeTypedEmbeddedViewers()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var site = entry.Project.Structure.Sites.First();
        var sitesDetail = new CellSiteDetailViewModel(
            site,
            isNew: false,
            entry.Project,
            new StructurePreviewService(),
            new StructureValidator());
        Assert.True(sitesDetail.EmbeddedViewer.HasScene);
        Assert.DoesNotContain(
            typeof(CellSiteDetailViewModel).GetProperties(),
            property => property.Name == "ProjectionPoints");

        using var kmcEditor = new KineticTransitionEditorViewModel(
            (await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj")).Session,
            new ShellRegionsViewModel(),
            new TransitionPreviewService(),
            new TransitionPathValidator());
        var transition = kmcEditor.Session.Project.KineticTransitions.Single();
        Assert.True(kmcEditor.RequestSelection(transition.Id.Value));
        var kmcDetail = Assert.IsType<KineticTransitionDetailViewModel>(kmcEditor.Detail);
        Assert.True(kmcDetail.EmbeddedViewer.HasScene);

        using var clusterEditor = new EnergyClustersEditorViewModel(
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
        Assert.True(clusterEditor.RequestSelection(cluster.Id.Value));
        var clusterDetail = Assert.IsType<ClusterDetailViewModel>(clusterEditor.Detail);
        Assert.True(clusterDetail.EmbeddedViewer.HasScene);

        using var stable = new EnergyStableEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            new EnergyPreviewService(),
            new EnergyGeometryPreviewService(),
            new EnergyGeometryValidator());
        stable.Stable.SelectedDiagramSite = stable.Stable.DiagramSites.First();
        stable.Stable.RefreshPreviewNow();
        Assert.True(stable.Stable.EmbeddedViewer.HasScene);
        Assert.True(stable.Stable.ShellSummary.HasData);

        using var unstableEditor = new EnergyUnstableEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            new EnergyPreviewService(),
            new EnergyGeometryPreviewService(),
            new EnergyGeometryValidator());
        var unstableSite = entry.Project.Structure.Sites.Single(candidate => candidate.Stability == Mocassin.Core.Model.Structure.SiteStability.Unstable);
        Assert.True(unstableEditor.RequestSelection(unstableSite.Id.Value));
        var unstable = Assert.IsType<UnstableEnvironmentDetailViewModel>(unstableEditor.Detail);
        unstable.RefreshPreviewNow();
        Assert.True(unstable.EmbeddedViewer.HasScene);
        Assert.True(unstable.ShellSummary.HasData);

        var auxiliary = new DopingEditorAuxiliaryViewModel(
            entry.Project,
            new LatticePreviewSource(new LatticePreviewHost(new LatticePreviewService())),
            new ProjectModelHasher(),
            TimeProvider.System,
            new InlineUiDispatcher());
        Assert.NotNull(auxiliary.EmbeddedViewer);
        Assert.NotNull(auxiliary.Preview);
        auxiliary.Dispose();
    }

    [Fact]
    public async Task EveryEmbeddedPreviewCardOffersShowIn3DForItsOwnObject()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var site = entry.Project.Structure.Sites.First();
        var sitesDetail = new CellSiteDetailViewModel(
            site,
            isNew: false,
            entry.Project,
            new StructurePreviewService(),
            new StructureValidator());
        ModelPath? sitesPath = null;
        sitesDetail.NavigationRequested += (_, path) => sitesPath = path;
        sitesDetail.OpenIn3DViewerCommand.Execute(null);
        Assert.Equal("viewer", sitesPath?.Domain);
        Assert.Equal(site.Id.Value, sitesPath?.ObjectId);
        Assert.Equal(Mocassin.App.ViewModels.Editors.ModelEditorDomains.CellSite, sitesPath?.Property);

        using var kmcEditor = new KineticTransitionEditorViewModel(
            (await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj")).Session,
            new ShellRegionsViewModel(),
            new TransitionPreviewService(),
            new TransitionPathValidator());
        var transition = kmcEditor.Session.Project.KineticTransitions.Single();
        Assert.True(kmcEditor.RequestSelection(transition.Id.Value));
        var kmcDetail = Assert.IsType<KineticTransitionDetailViewModel>(kmcEditor.Detail);
        ModelPath? transitionPath = null;
        kmcDetail.NavigationRequested += (_, path) => transitionPath = path;
        kmcDetail.OpenIn3DViewerCommand.Execute(null);
        Assert.Equal(transition.Id.Value, transitionPath?.ObjectId);

        using var clusterEditor = new EnergyClustersEditorViewModel(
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
        Assert.True(clusterEditor.RequestSelection(cluster.Id.Value));
        var clusterDetail = Assert.IsType<ClusterDetailViewModel>(clusterEditor.Detail);
        ModelPath? clusterPath = null;
        clusterDetail.NavigationRequested += (_, path) => clusterPath = path;
        clusterDetail.OpenIn3DViewerCommand.Execute(null);
        Assert.Equal(cluster.Id.Value, clusterPath?.ObjectId);

        using var stable = new EnergyStableEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            new EnergyPreviewService(),
            new EnergyGeometryPreviewService(),
            new EnergyGeometryValidator());
        stable.Stable.SelectedDiagramSite = stable.Stable.DiagramSites.First();
        ModelPath? stablePath = null;
        stable.Stable.NavigationRequested += (_, path) => stablePath = path;
        stable.Stable.OpenIn3DViewerCommand.Execute(null);
        Assert.Equal("viewer", stablePath?.Domain);
        Assert.Equal(Mocassin.App.ViewModels.Editors.ModelEditorDomains.CellSite, stablePath?.Property);

        using var unstableEditor = new EnergyUnstableEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            new EnergyPreviewService(),
            new EnergyGeometryPreviewService(),
            new EnergyGeometryValidator());
        var unstableSite = entry.Project.Structure.Sites.Single(candidate => candidate.Stability == Mocassin.Core.Model.Structure.SiteStability.Unstable);
        Assert.True(unstableEditor.RequestSelection(unstableSite.Id.Value));
        var unstable = Assert.IsType<UnstableEnvironmentDetailViewModel>(unstableEditor.Detail);
        ModelPath? unstablePath = null;
        unstable.NavigationRequested += (_, path) => unstablePath = path;
        unstable.OpenIn3DViewerCommand.Execute(null);
        Assert.Equal(unstableSite.Id.Value, unstablePath?.ObjectId);
        Assert.Equal(Mocassin.App.ViewModels.Editors.ModelEditorDomains.CellSite, unstablePath?.Property);

        var auxiliary = new DopingEditorAuxiliaryViewModel(
            entry.Project,
            new LatticePreviewSource(new LatticePreviewHost(new LatticePreviewService())),
            new ProjectModelHasher(),
            TimeProvider.System,
            new InlineUiDispatcher());
        ModelPath? dopingPath = null;
        auxiliary.NavigationRequested += (_, path) => dopingPath = path;
        auxiliary.OpenIn3DViewerCommand.Execute(null);
        Assert.NotNull(dopingPath);
        Assert.Equal("viewer", dopingPath!.Domain);
        auxiliary.Dispose();
    }

    [Fact]
    public async Task CandidateSitePreviewAppliesProjectStyleAndWiresLocalSelection()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var site = entry.Project.Structure.Sites.First();
        var style = new Mocassin.Core.Model.ObjectStyle(
            site.Id.Value,
            true,
            "#112233",
            "matte",
            "high",
            1.0,
            false,
            []);
        var styledProject = entry.Project with
        {
            ViewSettings = new Mocassin.Core.Model.ViewSettings(
                entry.Project.ViewSettings.Camera,
                entry.Project.ViewSettings.RenderBox,
                null,
                [style]),
        };
        var detail = new CellSiteDetailViewModel(
            site,
            isNew: false,
            styledProject,
            new StructurePreviewService(),
            new StructureValidator());
        var atomNode = detail.EmbeddedViewer.Result!.Scene!.Nodes
            .First(static node => node.Category == "Atom");
        var candidateInstances = atomNode.Instances!.Instances
            .Where(instance => instance.Tag?.ObjectId == site.Id.Value)
            .ToArray();
        Assert.NotEmpty(candidateInstances);
        var styledNodes = detail.EmbeddedViewer.Result.Scene.Nodes
            .Where(node => node.Category == "Atom" && node.Tag?.ObjectId == site.Id.Value)
            .ToArray();
        Assert.NotEmpty(styledNodes);
        Assert.All(styledNodes, node => Assert.Equal(new RenderColor(0x11, 0x22, 0x33), node.Material.Color));
        Assert.All(styledNodes, node => Assert.All(node.Instances!.Instances, instance => Assert.Equal(new RenderColor(0x11, 0x22, 0x33), instance.Color)));

        var row = detail.OrbitRows[Math.Min(1, detail.OrbitRows.Count - 1)];
        var tag = new SceneTag(
            "cellSite",
            site.Id.Value,
            detail.ObjectId.ToString("D"),
            "candidate",
            new SceneLocation(0, 0, 0, row.P, row.P, 0));
        detail.EmbeddedViewer.SetSelectedTag(tag);
        Assert.NotNull(detail.SelectedOrbitRow);
        Assert.Equal(row.P, detail.SelectedOrbitRow!.P);
        Assert.NotNull(detail.SelectedWholeStructureRow);
        Assert.Equal(row.P, detail.SelectedWholeStructureRow!.P);
        Assert.Equal("cellSite", detail.EmbeddedViewer.SelectedTag?.Domain);
    }

    [Fact]
    public Task StableAndUnstableEmbeddedViewersHaveNonZeroMeasuredHeight() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ProjectFixtures.LoadCeriaAsync();
                using var stable = new EnergyStableEditorViewModel(
                    entry.Session,
                    new ShellRegionsViewModel(),
                    new EnergyPreviewService(),
                    new EnergyGeometryPreviewService(),
                    new EnergyGeometryValidator());
                stable.Stable.SelectedDiagramSite = stable.Stable.DiagramSites.First();
                stable.Stable.RefreshPreviewNow();
                var stableView = new Mocassin.App.Views.Editors.Energy.StableEnvironmentFormView { DataContext = stable.Stable };
                var stableWindow = new Window { Width = 1000, Height = 700, Content = stableView };
                stableWindow.Show();
                try
                {
                    HeadlessSession.Pump(stableWindow);
                    var stableViewer = stableView.GetVisualDescendants().OfType<Mocassin.App.Views.Viewer.ViewerControl>().First();
                    Assert.True(stableViewer.RenderHost.Bounds.Height > 80, $"Stable viewer height was {stableViewer.RenderHost.Bounds.Height}.");
                }
                finally
                {
                    stableWindow.Close();
                }

                using var unstableEditor = new EnergyUnstableEditorViewModel(
                    entry.Session,
                    new ShellRegionsViewModel(),
                    new EnergyPreviewService(),
                    new EnergyGeometryPreviewService(),
                    new EnergyGeometryValidator());
                var unstableSite = entry.Project.Structure.Sites.Single(candidate => candidate.Stability == Mocassin.Core.Model.Structure.SiteStability.Unstable);
                Assert.True(unstableEditor.RequestSelection(unstableSite.Id.Value));
                var unstable = Assert.IsType<UnstableEnvironmentDetailViewModel>(unstableEditor.Detail);
                unstable.RefreshPreviewNow();
                var unstableView = new Mocassin.App.Views.Editors.Energy.UnstableEnvironmentDetailView { DataContext = unstable };
                var unstableWindow = new Window { Width = 1000, Height = 700, Content = unstableView };
                unstableWindow.Show();
                try
                {
                    HeadlessSession.Pump(unstableWindow);
                    var unstableViewer = unstableView.GetVisualDescendants().OfType<Mocassin.App.Views.Viewer.ViewerControl>().First();
                    Assert.True(unstableViewer.RenderHost.Bounds.Height > 80, $"Unstable viewer height was {unstableViewer.RenderHost.Bounds.Height}.");
                }
                finally
                {
                    unstableWindow.Close();
                }
            });

    [Fact]
    public async Task DopingPreviewFailurePreservesDefaultOccupancyWarningInEmbeddedStatus()
    {
        var entry = await Mocassin.App.Tests.Editors.Lattice.LatticeTestSupport.LoadCeriaReductionAsync();
        var real = new Mocassin.App.Tests.Editors.Lattice.Dopings.FakeLatticePreviewSource(
            Mocassin.App.Tests.Editors.Lattice.Dopings.DopingTestSupport.RealSource());
        var realInner = Mocassin.App.Tests.Editors.Lattice.Dopings.DopingTestSupport.RealSource();
        real.PreviewFactory = (project, compilation, request, dopings) =>
        {
            var actual = realInner.TryCreatePreview(project, compilation, request, dopings, out var diagnostics);
            return actual is null
                ? (null, diagnostics)
                : (actual with { Request = new LatticeRequest(0, 0, 0) }, diagnostics);
        };
        using var auxiliary = new DopingEditorAuxiliaryViewModel(
            entry.Project,
            real,
            new ProjectModelHasher(),
            TimeProvider.System,
            new InlineUiDispatcher());
        auxiliary.Preview.SupercellA = "10";
        auxiliary.Preview.SupercellB = "10";
        auxiliary.Preview.SupercellC = "10";
        Assert.Single(auxiliary.Preview.Fractions).FractionText = "0.01";
        await auxiliary.Preview.CompileCommand.ExecuteAsync(null);
        Assert.True(auxiliary.Preview.HasPreview, auxiliary.Preview.StatusText);
        Assert.True(auxiliary.HasPreviewWarning);
        Assert.Contains("default", auxiliary.PreviewWarningText, StringComparison.OrdinalIgnoreCase);
        Assert.True(auxiliary.EmbeddedViewer.Result!.UsesDefaultOccupancy);
        Assert.NotEmpty(auxiliary.EmbeddedViewer.Result.Warnings);
    }

    [Fact]
    public async Task ProductionEmbeddedEditorsReceiveAppLocalEmbeddedPreviewQuality()
    {
        var settings = new AppSettings
        {
            Viewer = ViewerSettings.Default with { EmbeddedPreviewQuality = ViewerQualityPreset.High },
        };
        using var host = new ShellTestHost(initialSettings: settings);
        var layout = host.Get<IEditorPaneLayout>();
        var factories = host.Get<IEnumerable<IModelEditorFactory>>().ToArray();
        var ceria = await ProjectFixtures.LoadCeriaAsync();
        var site = ceria.Project.Structure.Sites.First();
        var unstableSite = ceria.Project.Structure.Sites.Single(
            candidate => candidate.Stability == Mocassin.Core.Model.Structure.SiteStability.Unstable);

        T CreateEditor<T>(ModelEditorDescriptor descriptor, ProjectSession session) where T : ModelEditorViewModel =>
            Assert.IsType<T>(factories.Single(factory => factory.Descriptor == descriptor).Create(session, layout));

        using (var editor = CreateEditor<SitesEditorViewModel>(ModelEditorDomains.Sites, ceria.Session))
        {
            Assert.True(editor.RequestSelection(site.Id.Value));
            var detail = Assert.IsType<CellSiteDetailViewModel>(editor.Detail);
            detail.RefreshPreviewNow();
            AssertHighEmbeddedQuality(detail.EmbeddedViewer.Result?.Scene, "Sites");
            await host.Settings.MutateAsync(current => current with
            {
                Viewer = current.Viewer with { EmbeddedPreviewQuality = ViewerQualityPreset.Low },
            });
            Assert.DoesNotContain(
                detail.EmbeddedViewer.Result!.Scene!.Nodes,
                static node => node.Mesh.SubdivisionLevel == 2);
            await host.Settings.MutateAsync(current => current with
            {
                Viewer = current.Viewer with { EmbeddedPreviewQuality = ViewerQualityPreset.High },
            });
            AssertHighEmbeddedQuality(detail.EmbeddedViewer.Result?.Scene, "Sites after settings refresh");
        }

        using (var editor = CreateEditor<EnergyClustersEditorViewModel>(ModelEditorDomains.ClustersEditor, ceria.Session))
        {
            var cluster = ceria.Project.Model.Clusters.Single();
            Assert.True(editor.RequestSelection(cluster.Id.Value));
            var detail = Assert.IsType<ClusterDetailViewModel>(editor.Detail);
            detail.RefreshPreviewNow();
            AssertHighEmbeddedQuality(detail.EmbeddedViewer.Result?.Scene, "cluster");
        }

        using (var editor = CreateEditor<EnergyStableEditorViewModel>(ModelEditorDomains.StableEnvironmentEditor, ceria.Session))
        {
            editor.Stable.SelectedDiagramSite = editor.Stable.DiagramSites.First();
            editor.Stable.RefreshPreviewNow();
            AssertHighEmbeddedQuality(editor.Stable.EmbeddedViewer.Result?.Scene, "stable environment");
        }

        using (var editor = CreateEditor<EnergyUnstableEditorViewModel>(ModelEditorDomains.UnstableEnvironmentsEditor, ceria.Session))
        {
            Assert.True(editor.RequestSelection(unstableSite.Id.Value));
            var detail = Assert.IsType<UnstableEnvironmentDetailViewModel>(editor.Detail);
            detail.RefreshPreviewNow();
            AssertHighEmbeddedQuality(detail.EmbeddedViewer.Result?.Scene, "unstable environment");
        }

        var transitionEntry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        using (var editor = CreateEditor<KineticTransitionEditorViewModel>(
                   ModelEditorDomains.KineticTransitions,
                   transitionEntry.Session))
        {
            var transition = transitionEntry.Project.KineticTransitions.Single();
            Assert.True(editor.RequestSelection(transition.Id.Value));
            var detail = Assert.IsType<KineticTransitionDetailViewModel>(editor.Detail);
            detail.RefreshPreviewNow();
            AssertHighEmbeddedQuality(detail.EmbeddedViewer.Result?.Scene, "KMC transition");
        }

        var dopingEntry = await ProjectFixtures.LoadAsync("samples", "lattice", "ceria-reduction.mocprj");
        using (var editor = CreateEditor<DopingEditorViewModel>(ModelEditorDomains.DopingsEditor, dopingEntry.Session))
        {
            var auxiliary = Assert.IsType<DopingEditorAuxiliaryViewModel>(editor.Auxiliary);
            auxiliary.Preview.SupercellA = "10";
            auxiliary.Preview.SupercellB = "10";
            auxiliary.Preview.SupercellC = "10";
            Assert.Single(auxiliary.Preview.Fractions).FractionText = "0.01";
            await auxiliary.Preview.CompileCommand.ExecuteAsync(null);
            AssertHighEmbeddedQuality(auxiliary.EmbeddedViewer.Result?.Scene, "Doping");
        }
    }

    private static void AssertHighEmbeddedQuality(
        Mocassin.Rendering.Scenes.Scene? scene,
        string surface)
    {
        Assert.NotNull(scene);
        Assert.True(
            scene!.Nodes.Any(static node => node.Mesh.SubdivisionLevel == 2),
            $"The {surface} embedded preview did not receive the High embedded quality.");
    }
}
