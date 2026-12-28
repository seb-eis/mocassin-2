// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Energy;
using Mocassin.App.ViewModels.Editors.Energy.Clusters;
using Mocassin.App.ViewModels.Editors.Lattice;
using Mocassin.App.ViewModels.Editors.Navigation;
using Mocassin.App.ViewModels.Editors.Sites;
using Mocassin.App.ViewModels.Editors.Transitions.Kmc;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Settings;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.ViewModels.Viewer;
using Mocassin.App.ViewModels.Viewer.Scene;
using Mocassin.App.ViewModels.Viewer.Settings;
using Mocassin.Core.Model.Structure;

namespace Mocassin.App.Tests.Viewer;

/// <summary>
/// Production-path lifecycle tests for embedded viewer disposal and settings-event unsubscription.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class EmbeddedViewerLifecycleTests
{
    [Fact]
    public async Task RowSwitchesDisposeReplacedEmbeddedViewersAndUnsubscribeQualityEvents()
    {
        using var host = new ShellTestHost(initialSettings: Settings());
        var sceneService = host.Get<ViewerSceneService>();
        var layout = host.Get<IEditorPaneLayout>();
        var factories = host.Get<IEnumerable<IModelEditorFactory>>().ToArray();
        var baseline = sceneService.EmbeddedQualitySubscriberCount;
        var released = new List<ViewerInstanceViewModel>();

        var ceria = await ProjectFixtures.LoadCeriaAsync();
        var sites = ceria.Project.Structure.Sites.Take(3).ToArray();
        var sitesEditor = Create<SitesEditorViewModel>(factories, layout, ModelEditorDomains.Sites, ceria.Session);
        try
        {
            Assert.True(sitesEditor.RequestSelection(sites[0].Id.Value));
            var firstDetail = Assert.IsType<CellSiteDetailViewModel>(sitesEditor.Detail);
            var firstViewer = firstDetail.EmbeddedViewer;
            Assert.Equal(baseline + 1, sceneService.EmbeddedQualitySubscriberCount);

            Assert.True(sitesEditor.RequestSelection(sites[1].Id.Value));
            var secondDetail = Assert.IsType<CellSiteDetailViewModel>(sitesEditor.Detail);
            var secondViewer = secondDetail.EmbeddedViewer;
            AssertReleased(firstViewer, released);
            Assert.Equal(baseline + 1, sceneService.EmbeddedQualitySubscriberCount);
            firstDetail.Dispose();
            Assert.Equal(1, firstViewer.DisposeAttempts);

            Assert.True(sitesEditor.RequestSelection(sites[2].Id.Value));
            var thirdDetail = Assert.IsType<CellSiteDetailViewModel>(sitesEditor.Detail);
            var thirdViewer = thirdDetail.EmbeddedViewer;
            AssertReleased(secondViewer, released);
            Assert.Equal(baseline + 1, sceneService.EmbeddedQualitySubscriberCount);

            // The released viewers do not reload or reacquire state when the app-local quality changes.
            await host.Settings.MutateAsync(current => current with
            {
                Viewer = current.Viewer with { EmbeddedPreviewQuality = ViewerQualityPreset.Low },
            });
            AssertReleased(firstViewer, released, add: false);
            AssertReleased(secondViewer, released, add: false);
            Assert.False(thirdViewer.IsDisposed);
            Assert.Equal(baseline + 1, sceneService.EmbeddedQualitySubscriberCount);
            await host.Settings.MutateAsync(current => current with
            {
                Viewer = current.Viewer with { EmbeddedPreviewQuality = ViewerQualityPreset.High },
            });
        }
        finally
        {
            var currentViewer = Assert.IsType<CellSiteDetailViewModel>(sitesEditor.Detail).EmbeddedViewer;
            sitesEditor.Dispose();
            AssertReleased(currentViewer, released);
            sitesEditor.Dispose();
            Assert.Equal(1, currentViewer.DisposeAttempts);
            Assert.Equal(baseline, sceneService.EmbeddedQualitySubscriberCount);
        }

        var transitionEntry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var originalTransition = transitionEntry.Project.KineticTransitions.Single();
        var kmcEditor = Create<KineticTransitionEditorViewModel>(
            factories,
            layout,
            ModelEditorDomains.KineticTransitions,
            transitionEntry.Session);
        try
        {
            Assert.True(kmcEditor.RequestSelection(originalTransition.Id.Value));
            var originalDetail = Assert.IsType<KineticTransitionDetailViewModel>(kmcEditor.Detail);
            var originalViewer = originalDetail.EmbeddedViewer;
            kmcEditor.DuplicateCommand.Execute(null);
            var copy = transitionEntry.Project.KineticTransitions.Single(transition => transition.Id != originalTransition.Id);
            Assert.True(kmcEditor.RequestSelection(copy.Id.Value));
            var copyDetail = Assert.IsType<KineticTransitionDetailViewModel>(kmcEditor.Detail);
            var copyViewer = copyDetail.EmbeddedViewer;
            AssertReleased(originalViewer, released);
            Assert.Equal(baseline + 1, sceneService.EmbeddedQualitySubscriberCount);
            Assert.True(kmcEditor.RequestSelection(originalTransition.Id.Value));
            AssertReleased(copyViewer, released);
            Assert.Equal(baseline + 1, sceneService.EmbeddedQualitySubscriberCount);
            originalDetail.Dispose();
            copyDetail.Dispose();
            Assert.Equal(1, originalViewer.DisposeAttempts);
            Assert.Equal(1, copyViewer.DisposeAttempts);
        }
        finally
        {
            var currentViewer = Assert.IsType<KineticTransitionDetailViewModel>(kmcEditor.Detail).EmbeddedViewer;
            kmcEditor.Dispose();
            AssertReleased(currentViewer, released);
            Assert.Equal(baseline, sceneService.EmbeddedQualitySubscriberCount);
        }

        var cluster = ceria.Project.Model.Clusters.Single();
        var clusterEditor = Create<EnergyClustersEditorViewModel>(
            factories,
            layout,
            ModelEditorDomains.ClustersEditor,
            ceria.Session);
        try
        {
            Assert.True(clusterEditor.RequestSelection(cluster.Id.Value));
            var originalDetail = Assert.IsType<ClusterDetailViewModel>(clusterEditor.Detail);
            var originalViewer = originalDetail.EmbeddedViewer;
            clusterEditor.DuplicateCommand.Execute(null);
            var copy = ceria.Project.Model.Clusters.Single(candidate => candidate.Id != cluster.Id);
            Assert.True(clusterEditor.RequestSelection(copy.Id.Value));
            var copyDetail = Assert.IsType<ClusterDetailViewModel>(clusterEditor.Detail);
            var copyViewer = copyDetail.EmbeddedViewer;
            AssertReleased(originalViewer, released);
            Assert.Equal(baseline + 1, sceneService.EmbeddedQualitySubscriberCount);
            Assert.True(clusterEditor.RequestSelection(cluster.Id.Value));
            AssertReleased(copyViewer, released);
            Assert.Equal(baseline + 1, sceneService.EmbeddedQualitySubscriberCount);
            originalDetail.Dispose();
            copyDetail.Dispose();
            Assert.Equal(1, originalViewer.DisposeAttempts);
            Assert.Equal(1, copyViewer.DisposeAttempts);
        }
        finally
        {
            var currentViewer = Assert.IsType<ClusterDetailViewModel>(clusterEditor.Detail).EmbeddedViewer;
            clusterEditor.Dispose();
            AssertReleased(currentViewer, released);
            Assert.Equal(baseline, sceneService.EmbeddedQualitySubscriberCount);
        }

        var unstableEntry = await ProjectFixtures.LoadAsync("samples", "transitions", "interstitialcy5.mocprj");
        var unstableSites = unstableEntry.Project.Structure.Sites
            .Where(static site => site.Stability == SiteStability.Unstable)
            .Take(2)
            .ToArray();
        Assert.Equal(2, unstableSites.Length);
        var unstableEditor = Create<EnergyUnstableEditorViewModel>(
            factories,
            layout,
            ModelEditorDomains.UnstableEnvironmentsEditor,
            unstableEntry.Session);
        try
        {
            Assert.True(unstableEditor.RequestSelection(unstableSites[0].Id.Value));
            var firstDetail = Assert.IsType<UnstableEnvironmentDetailViewModel>(unstableEditor.Detail);
            var firstViewer = firstDetail.EmbeddedViewer;
            Assert.True(unstableEditor.RequestSelection(unstableSites[1].Id.Value));
            var secondDetail = Assert.IsType<UnstableEnvironmentDetailViewModel>(unstableEditor.Detail);
            var secondViewer = secondDetail.EmbeddedViewer;
            AssertReleased(firstViewer, released);
            Assert.Equal(baseline + 1, sceneService.EmbeddedQualitySubscriberCount);
            Assert.True(unstableEditor.RequestSelection(unstableSites[0].Id.Value));
            AssertReleased(secondViewer, released);
            Assert.Equal(baseline + 1, sceneService.EmbeddedQualitySubscriberCount);
            firstDetail.Dispose();
            secondDetail.Dispose();
            Assert.Equal(1, firstViewer.DisposeAttempts);
            Assert.Equal(1, secondViewer.DisposeAttempts);
        }
        finally
        {
            var currentViewer = Assert.IsType<UnstableEnvironmentDetailViewModel>(unstableEditor.Detail).EmbeddedViewer;
            unstableEditor.Dispose();
            AssertReleased(currentViewer, released);
            unstableEditor.Dispose();
            Assert.Equal(1, currentViewer.DisposeAttempts);
            Assert.Equal(baseline, sceneService.EmbeddedQualitySubscriberCount);
        }

        await host.Settings.MutateAsync(current => current with
        {
            Viewer = current.Viewer with { EmbeddedPreviewQuality = ViewerQualityPreset.Low },
        });
        Assert.All(released, viewer => AssertReleased(viewer, released, add: false));
        Assert.Equal(baseline, sceneService.EmbeddedQualitySubscriberCount);
    }

    [Fact]
    public async Task EditorCloseDisposesEveryEmbeddedViewerOnceAndUnsubscribes()
    {
        using var host = new ShellTestHost(initialSettings: Settings());
        var sceneService = host.Get<ViewerSceneService>();
        var layout = host.Get<IEditorPaneLayout>();
        var factories = host.Get<IEnumerable<IModelEditorFactory>>().ToArray();
        var baseline = sceneService.EmbeddedQualitySubscriberCount;
        var released = new List<ViewerInstanceViewModel>();

        var ceria = await ProjectFixtures.LoadCeriaAsync();
        var site = ceria.Project.Structure.Sites.First();
        var sitesEditor = Create<SitesEditorViewModel>(factories, layout, ModelEditorDomains.Sites, ceria.Session);
        Assert.True(sitesEditor.RequestSelection(site.Id.Value));
        var sitesViewer = Assert.IsType<CellSiteDetailViewModel>(sitesEditor.Detail).EmbeddedViewer;
        sitesEditor.Dispose();
        sitesEditor.Dispose();
        AssertReleased(sitesViewer, released);
        Assert.Equal(baseline, sceneService.EmbeddedQualitySubscriberCount);

        var transitionEntry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var transition = transitionEntry.Project.KineticTransitions.Single();
        var kmcEditor = Create<KineticTransitionEditorViewModel>(
            factories,
            layout,
            ModelEditorDomains.KineticTransitions,
            transitionEntry.Session);
        Assert.True(kmcEditor.RequestSelection(transition.Id.Value));
        var kmcViewer = Assert.IsType<KineticTransitionDetailViewModel>(kmcEditor.Detail).EmbeddedViewer;
        kmcEditor.Dispose();
        kmcEditor.Dispose();
        AssertReleased(kmcViewer, released);
        Assert.Equal(baseline, sceneService.EmbeddedQualitySubscriberCount);

        var cluster = ceria.Project.Model.Clusters.Single();
        var clusterEditor = Create<EnergyClustersEditorViewModel>(
            factories,
            layout,
            ModelEditorDomains.ClustersEditor,
            ceria.Session);
        Assert.True(clusterEditor.RequestSelection(cluster.Id.Value));
        var clusterViewer = Assert.IsType<ClusterDetailViewModel>(clusterEditor.Detail).EmbeddedViewer;
        clusterEditor.Dispose();
        clusterEditor.Dispose();
        AssertReleased(clusterViewer, released);
        Assert.Equal(baseline, sceneService.EmbeddedQualitySubscriberCount);

        var stableEditor = Create<EnergyStableEditorViewModel>(
            factories,
            layout,
            ModelEditorDomains.StableEnvironmentEditor,
            ceria.Session);
        stableEditor.Stable.SelectedDiagramSite = stableEditor.Stable.DiagramSites.First();
        stableEditor.Stable.RefreshPreviewNow();
        var stableViewer = stableEditor.Stable.EmbeddedViewer;
        stableEditor.Dispose();
        stableEditor.Dispose();
        AssertReleased(stableViewer, released);
        Assert.Equal(baseline, sceneService.EmbeddedQualitySubscriberCount);

        var unstableEntry = await ProjectFixtures.LoadAsync("samples", "transitions", "interstitialcy5.mocprj");
        var unstableSite = unstableEntry.Project.Structure.Sites.First(
            static site => site.Stability == SiteStability.Unstable);
        var unstableEditor = Create<EnergyUnstableEditorViewModel>(
            factories,
            layout,
            ModelEditorDomains.UnstableEnvironmentsEditor,
            unstableEntry.Session);
        Assert.True(unstableEditor.RequestSelection(unstableSite.Id.Value));
        var unstableViewer = Assert.IsType<UnstableEnvironmentDetailViewModel>(unstableEditor.Detail).EmbeddedViewer;
        unstableEditor.Dispose();
        unstableEditor.Dispose();
        AssertReleased(unstableViewer, released);
        Assert.Equal(baseline, sceneService.EmbeddedQualitySubscriberCount);

        var dopingEntry = await ProjectFixtures.LoadAsync("samples", "lattice", "ceria-reduction.mocprj");
        var dopingEditor = Create<DopingEditorViewModel>(
            factories,
            layout,
            ModelEditorDomains.DopingsEditor,
            dopingEntry.Session);
        var auxiliary = Assert.IsType<DopingEditorAuxiliaryViewModel>(dopingEditor.Auxiliary);
        var dopingViewer = auxiliary.EmbeddedViewer;
        dopingEditor.Dispose();
        dopingEditor.Dispose();
        AssertReleased(dopingViewer, released);
        Assert.Equal(baseline, sceneService.EmbeddedQualitySubscriberCount);

        await host.Settings.MutateAsync(current => current with
        {
            Viewer = current.Viewer with { EmbeddedPreviewQuality = ViewerQualityPreset.Low },
        });
        Assert.All(released, viewer => AssertReleased(viewer, released, add: false));
        Assert.Equal(baseline, sceneService.EmbeddedQualitySubscriberCount);
    }

    private static AppSettings Settings() => new()
    {
        Viewer = ViewerSettings.Default with { EmbeddedPreviewQuality = ViewerQualityPreset.High },
    };

    private static T Create<T>(
        IReadOnlyList<IModelEditorFactory> factories,
        IEditorPaneLayout layout,
        ModelEditorDescriptor descriptor,
        ProjectSession session)
        where T : ModelEditorViewModel =>
        Assert.IsType<T>(factories.Single(factory => factory.Descriptor == descriptor).Create(session, layout));

    private static void AssertReleased(
        ViewerInstanceViewModel viewer,
        List<ViewerInstanceViewModel> released,
        bool add = true)
    {
        Assert.True(viewer.IsDisposed);
        Assert.Equal(1, viewer.DisposeAttempts);
        Assert.False(viewer.HasScene);
        Assert.Null(viewer.Request);
        Assert.Null(viewer.Result);
        Assert.Null(viewer.SelectedTag);
        Assert.False(viewer.HasSelection);
        Assert.Null(viewer.RenderSession);
        if (add && !released.Contains(viewer))
        {
            released.Add(viewer);
        }
    }
}
