// SPDX-License-Identifier: MIT

using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.Packages.Energy;
using Mocassin.Packages.Jobs;
using Mocassin.Packages.Jobs.Preview;
using Mocassin.App.ViewModels.Editors.Energy;
using Mocassin.App.ViewModels.Editors.Energy.Clusters;
using Mocassin.App.ViewModels.Editors.Lattice;
using Mocassin.App.ViewModels.Editors.Lattice.Preview;
using Mocassin.App.ViewModels.Editors.Sites;
using Mocassin.App.ViewModels.Editors.Transitions.Kmc;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views;
using Mocassin.Symmetry.Energy;
using Mocassin.Symmetry.Structure;
using Mocassin.Symmetry.Transitions;
using Mocassin.Core.Diagnostics;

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
}
