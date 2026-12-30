// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Viewer;
using Mocassin.Rendering.Scenes;
using Avalonia.Controls;
using Mocassin.App.Views.Platform;
using Mocassin.App.Views.Viewer;
using Mocassin.Rendering.Backend;
using Mocassin.Rendering.Backend.Frames;
using Mocassin.Rendering.Backend.Sessions;
using Mocassin.Rendering.Backend.Software;
using Mocassin.Rendering.Cameras;

namespace Mocassin.App.Tests.Viewer;

/// <summary>
/// Independent viewer instances, shared immutable scene service, and disposal isolation.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ViewerMultiInstanceTests
{
    [Fact]
    public async Task IndependentInstancesKeepCameraSelectionStyleAndDisposalIsolated()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var sharedService = ViewerTestSupport.CreateSceneService();
        var first = new ViewerInstanceViewModel(sharedService, new SoftwareViewerRenderSession(), new ProjectObjectSelection());
        var second = new ViewerInstanceViewModel(sharedService, new SoftwareViewerRenderSession(), new ProjectObjectSelection());
        first.LoadNow(ViewerTestSupport.ProjectRequest(entry));
        second.LoadNow(ViewerTestSupport.ProjectRequest(entry));
        Assert.Same(first.Result, second.Result);

        var originalSecondCamera = second.Camera;
        first.Orbit(30f, 15f);
        first.SetSelectedTag(new SceneTag("cellSite", entry.Project.Structure.Sites[0].Id.Value));
        Assert.NotEqual(first.Camera.Position, second.Camera.Position);
        Assert.Null(second.SelectedTag);
        Assert.Equal(originalSecondCamera.Position, second.Camera.Position);

        first.Dispose();
        second.Orbit(10f, 0f);
        Assert.True(second.HasScene);
        Assert.NotEqual(originalSecondCamera.Position, second.Camera.Position);
    }

    [Fact]
    public async Task HiddenOrDetachedInstancesNeedNoRenderSurfaceUntilShown()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var request = ViewerTestSupport.ProjectRequest(entry);
        var service = ViewerTestSupport.CreateSceneService();
        var instance = new ViewerInstanceViewModel(service);
        Assert.False(instance.HasScene);
        instance.LoadNow(request);
        Assert.True(instance.HasScene);
        Assert.False(instance.IsLoading);
        await Task.CompletedTask;
    }

    [Fact]
    public Task HiddenOrDetachedHostsNeedNoRenderSurfaceUntilShown() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var previous = AvaloniaRenderWindowRegistry.FactoriesOverrideForTests;
                var previousPlatform = AvaloniaRenderWindowRegistry.PlatformOverrideForTests;
                AvaloniaRenderWindowRegistry.FactoriesOverrideForTests = [new Mocassin.Rendering.Backend.Software.Software2DRenderBackendFactory()];
                AvaloniaRenderWindowRegistry.PlatformOverrideForTests = RenderSurfacePlatform.Headless;
                try
                {
                    var entry = await ProjectFixtures.LoadCeriaAsync();
                    var firstInstance = ViewerTestSupport.CreateLoadedInstance(entry);
                    var secondInstance = ViewerTestSupport.CreateLoadedInstance(entry);
                    var firstControl = new ViewerControl { Width = 220, Height = 180, DataContext = firstInstance };
                    var secondControl = new ViewerControl { Width = 220, Height = 180, DataContext = secondInstance };
                    var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
                    grid.Children.Add(firstControl);
                    Grid.SetColumn(secondControl, 1);
                    grid.Children.Add(secondControl);
                    var window = new Window { Width = 520, Height = 240, Content = grid };
                    window.Show();
                    try
                    {
                        HeadlessSession.Pump(window);
                        Assert.True(firstControl.RenderHost.HasActiveLease);
                        Assert.True(secondControl.RenderHost.HasActiveLease);
                        firstControl.IsVisible = false;
                        HeadlessSession.Pump(window);
                        Assert.False(firstControl.RenderHost.HasActiveLease);
                        Assert.True(secondControl.RenderHost.HasActiveLease);
                        firstControl.IsVisible = true;
                        HeadlessSession.Pump(window);
                        Assert.True(firstControl.RenderHost.HasActiveLease);

                        window.Content = null;
                        HeadlessSession.Pump(window);
                        Assert.False(firstControl.RenderHost.HasActiveLease);
                        Assert.False(secondControl.RenderHost.HasActiveLease);
                    }
                    finally
                    {
                        window.Close();
                        firstInstance.Dispose();
                        secondInstance.Dispose();
                    }
                }
                finally
                {
                    AvaloniaRenderWindowRegistry.FactoriesOverrideForTests = previous;
                    AvaloniaRenderWindowRegistry.PlatformOverrideForTests = previousPlatform;
                }
            });

    [Fact]
    public void FourGpuHostsAllowFifthSoftwareFallbackAndReleaseRestoresGpuSlot()
    {
        var context = CreateAdmissionContext(
            RenderSurfacePlatform.Windows,
            new FakeGpuFactory(),
            new Software2DRenderBackendFactory());
        var surface = new RenderSurface(64, 48, 1, RenderSurfacePlatform.Windows, true);
        var session = context.SessionService.GetOrCreate(
            new RenderWindowDescriptor(context.WindowId, context.Platform));
        var gpuLeases = new List<AcquiredRenderLease>();
        try
        {
            for (var index = 0; index < ViewerWindowScheduler.MaximumVisibleHosts; index++)
            {
                var acquired = context.Scheduler.Acquire(context, surface, isPreview: true);
                gpuLeases.Add(acquired);
                Assert.Equal(RenderBackendKind.Vulkan, acquired.Selection.Kind);
                Assert.True(acquired.CountsTowardGpuLimit);
                Assert.Equal(index + 1, context.Scheduler.VisibleGpuHostCount);
                Assert.Equal(index + 1, context.Scheduler.VisibleHostCount);
            }

            Assert.Equal(4, session.ActiveLeaseCount);
            Assert.Equal(4L * ViewerWindowScheduler.PreviewBudgetBytes, session.EstimatedGpuBytes);

            var fallback = context.Scheduler.Acquire(context, surface, isPreview: true);
            Assert.Equal(RenderBackendKind.Software2D, fallback.Selection.Kind);
            Assert.False(fallback.CountsTowardGpuLimit);
            Assert.Equal("VisibleGpuHostCapReached", fallback.Selection.ReasonCode);
            Assert.True(fallback.Selection.IsFallback);
            Assert.Equal(4, context.Scheduler.VisibleGpuHostCount);
            Assert.Equal(5, context.Scheduler.VisibleHostCount);
            Assert.Equal(5, session.ActiveLeaseCount);
            Assert.Equal(4L * ViewerWindowScheduler.PreviewBudgetBytes, session.EstimatedGpuBytes);

            ReleaseAdmission(context, fallback);
            Assert.Equal(4, context.Scheduler.VisibleGpuHostCount);
            Assert.Equal(4, context.Scheduler.VisibleHostCount);
            Assert.Equal(4, session.ActiveLeaseCount);

            ReleaseAdmission(context, gpuLeases[0]);
            Assert.Equal(3, context.Scheduler.VisibleGpuHostCount);
            Assert.Equal(3, context.Scheduler.VisibleHostCount);
            Assert.Equal(3, session.ActiveLeaseCount);
            Assert.Equal(3L * ViewerWindowScheduler.PreviewBudgetBytes, session.EstimatedGpuBytes);

            var replacement = context.Scheduler.Acquire(context, surface, isPreview: true);
            Assert.Equal(RenderBackendKind.Vulkan, replacement.Selection.Kind);
            Assert.True(replacement.CountsTowardGpuLimit);
            Assert.Equal(4, context.Scheduler.VisibleGpuHostCount);
            Assert.Equal(4, context.Scheduler.VisibleHostCount);
            Assert.Equal(4, session.ActiveLeaseCount);

            foreach (var lease in gpuLeases.Skip(1))
            {
                ReleaseAdmission(context, lease);
            }

            ReleaseAdmission(context, replacement);
            Assert.Equal(0, context.Scheduler.VisibleHostCount);
            Assert.Equal(0, context.Scheduler.VisibleGpuHostCount);
            Assert.Equal(0, session.ActiveLeaseCount);
            Assert.Equal(0, session.EstimatedGpuBytes);
        }
        finally
        {
            context.SessionService.Dispose();
        }
    }

    [Fact]
    public void FiveOrMoreSoftwareOnlyHostsAreAdmittedAndReleasedIndependently()
    {
        var context = CreateAdmissionContext(RenderSurfacePlatform.Headless, new Software2DRenderBackendFactory());
        var surface = new RenderSurface(64, 48, 1, RenderSurfacePlatform.Headless, true);
        var session = context.SessionService.GetOrCreate(
            new RenderWindowDescriptor(context.WindowId, context.Platform));
        var leases = new List<AcquiredRenderLease>();
        try
        {
            for (var index = 0; index < 6; index++)
            {
                var acquired = context.Scheduler.Acquire(context, surface, isPreview: true);
                leases.Add(acquired);
                Assert.Equal(RenderBackendKind.Software2D, acquired.Selection.Kind);
                Assert.False(acquired.CountsTowardGpuLimit);
                Assert.Equal(0, context.Scheduler.VisibleGpuHostCount);
                Assert.Equal(index + 1, context.Scheduler.VisibleHostCount);
                Assert.Equal(index + 1, session.ActiveLeaseCount);
                Assert.Equal(0, session.EstimatedGpuBytes);
            }

            ReleaseAdmission(context, leases[0]);
            Assert.Equal(0, context.Scheduler.VisibleGpuHostCount);
            Assert.Equal(5, context.Scheduler.VisibleHostCount);
            Assert.Equal(5, session.ActiveLeaseCount);

            var replacement = context.Scheduler.Acquire(context, surface, isPreview: true);
            Assert.Equal(RenderBackendKind.Software2D, replacement.Selection.Kind);
            Assert.False(replacement.CountsTowardGpuLimit);
            Assert.Equal(6, context.Scheduler.VisibleHostCount);
            Assert.Equal(6, session.ActiveLeaseCount);

            foreach (var lease in leases.Skip(1))
            {
                ReleaseAdmission(context, lease);
            }

            ReleaseAdmission(context, replacement);
            Assert.Equal(0, context.Scheduler.VisibleHostCount);
            Assert.Equal(0, context.Scheduler.VisibleGpuHostCount);
            Assert.Equal(0, session.ActiveLeaseCount);
            Assert.Equal(0, session.EstimatedGpuBytes);
        }
        finally
        {
            context.SessionService.Dispose();
        }
    }

    [Fact]
    public void SoftwareRecoveryFallbackIsAdmittedWithFourGpuHostsAndReleasesSoftwareSlot()
    {
        var context = CreateAdmissionContext(
            RenderSurfacePlatform.Windows,
            new FakeGpuFactory(),
            new Software2DRenderBackendFactory());
        var surface = new RenderSurface(64, 48, 1, RenderSurfacePlatform.Windows, true);
        var session = context.SessionService.GetOrCreate(
            new RenderWindowDescriptor(context.WindowId, context.Platform));
        var gpuLeases = new List<AcquiredRenderLease>();
        try
        {
            for (var index = 0; index < ViewerWindowScheduler.MaximumVisibleHosts; index++)
            {
                gpuLeases.Add(context.Scheduler.Acquire(context, surface, isPreview: true));
            }

            var fallback = context.Scheduler.AcquireSoftwareFallback(context, surface, isPreview: true);
            Assert.Equal(RenderBackendKind.Software2D, fallback.Selection.Kind);
            Assert.False(fallback.CountsTowardGpuLimit);
            Assert.Equal("BackendRecoveredToSoftwareFallback", fallback.Selection.ReasonCode);
            Assert.Equal(4, context.Scheduler.VisibleGpuHostCount);
            Assert.Equal(5, context.Scheduler.VisibleHostCount);
            Assert.Equal(5, session.ActiveLeaseCount);
            Assert.Equal(4L * ViewerWindowScheduler.PreviewBudgetBytes, session.EstimatedGpuBytes);

            ReleaseAdmission(context, fallback);
            Assert.Equal(4, context.Scheduler.VisibleGpuHostCount);
            Assert.Equal(4, context.Scheduler.VisibleHostCount);
            Assert.Equal(4, session.ActiveLeaseCount);
            Assert.Equal(4L * ViewerWindowScheduler.PreviewBudgetBytes, session.EstimatedGpuBytes);

            ReleaseAdmission(context, gpuLeases[0]);
            Assert.Equal(3, context.Scheduler.VisibleGpuHostCount);
            Assert.Equal(3, context.Scheduler.VisibleHostCount);
            Assert.Equal(3, session.ActiveLeaseCount);
            Assert.Equal(3L * ViewerWindowScheduler.PreviewBudgetBytes, session.EstimatedGpuBytes);
            foreach (var lease in gpuLeases.Skip(1))
            {
                ReleaseAdmission(context, lease);
            }

            Assert.Equal(0, context.Scheduler.VisibleHostCount);
            Assert.Equal(0, session.ActiveLeaseCount);
        }
        finally
        {
            context.SessionService.Dispose();
        }
    }

    private static WindowRenderContext CreateAdmissionContext(
        RenderSurfacePlatform platform,
        params IRenderBackendFactory[] factories)
    {
        var environment = new RenderEnvironment(platform);
        var selection = RenderBackendPolicy.Select(
            new RenderBackendSelectionRequest(platform, factories, environment));
        var sessionService = new RenderWindowSessionService();
        var windowId = new RenderWindowId(Guid.NewGuid());
        return new WindowRenderContext(
            windowId,
            platform,
            factories,
            selection,
            sessionService,
            new ViewerWindowScheduler(factories, platform, environment));
    }

    private static void ReleaseAdmission(WindowRenderContext context, AcquiredRenderLease acquired)
    {
        acquired.Lease.Dispose();
        context.Scheduler.Release(acquired.CountsTowardGpuLimit);
    }

    private sealed class FakeGpuFactory : IRenderBackendFactory
    {
        public string BackendId => "fake-gpu";
        public RenderBackendKind Kind => RenderBackendKind.Vulkan;
        public int Priority => 100;
        public RenderBackendProbe Probe(RenderEnvironment environment) => new(true, "FakeAvailable", "fake");
        public IRenderBackend Create(IRenderBackendCreateContext context) => new FakeGpuBackend();
    }

    private sealed class FakeGpuBackend : IRenderBackend
    {
        public RenderBackendCapabilities Capabilities { get; } =
            new("Vulkan", "Fake", "Fake", "1", 4096, 1000, true, true);
        public RenderBackendStatus Status { get; private set; } = RenderBackendStatus.Uninitialized;
        public RenderStatistics Statistics { get; } = new(0, 0, 0, 0, 0);
        public event EventHandler<RenderFrameCompletedEventArgs>? FrameCompleted { add { } remove { } }
        public event EventHandler<RenderBackendStatusChangedEventArgs>? StatusChanged { add { } remove { } }
        public event EventHandler<RenderBackendLostEventArgs>? ContextLost { add { } remove { } }
        public void Initialize(RenderSurface surface) => Status = RenderBackendStatus.Ready;
        public void Resize(RenderSurface surface) { }
        public RenderFrameSubmission SubmitFrame(Scene scene, Camera camera, RenderFrameOptions options) =>
            new(1, RenderFrameDisposition.Accepted);
        public Task<RenderFrameImage> CaptureAsync(RenderCaptureRequest request, CancellationToken cancellationToken = default) =>
            Task.FromException<RenderFrameImage>(new NotSupportedException());
        public void Dispose() { }
    }
}
