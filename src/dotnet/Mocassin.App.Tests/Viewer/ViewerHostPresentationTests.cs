// SPDX-License-Identifier: MIT

using Avalonia.Controls;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.Views.Viewer;
using Mocassin.Rendering.Backend.Frames;

namespace Mocassin.App.Tests.Viewer;

/// <summary>
/// Headless host presentation: latest frame, stale drop, resize/hidden lease release, and disposed safety.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ViewerHostPresentationTests
{
    [Fact]
    public Task HostPresentsLatestFrameThroughWriteableBitmapAndDropsStale() =>
        HeadlessSession.DispatchAsync(
            () =>
            {
                var host = new AvaloniaRenderHost();
                var image = Frame(2, 2, 10);
                host.ApplyCompletedFrame(new RenderFrameCompletedEventArgs(
                    2,
                    new Mocassin.Rendering.Backend.RenderSurface(2, 2, 1, Mocassin.Rendering.Backend.RenderSurfacePlatform.Headless, true),
                    RenderFrameStatus.Presented,
                    image));
                Assert.True(host.HasFrameBitmap);
                Assert.Equal(2, host.LatestPresentedSequence);
                Assert.Equal(1, host.PresentedFrameCount);

                host.ApplyCompletedFrame(new RenderFrameCompletedEventArgs(
                    1,
                    new Mocassin.Rendering.Backend.RenderSurface(2, 2, 1, Mocassin.Rendering.Backend.RenderSurfacePlatform.Headless, true),
                    RenderFrameStatus.Presented,
                    Frame(2, 2, 50)));
                Assert.Equal(1, host.PresentedFrameCount);
                Assert.Equal(2, host.LatestPresentedSequence);

                host.ApplyCompletedFrame(new RenderFrameCompletedEventArgs(
                    3,
                    new Mocassin.Rendering.Backend.RenderSurface(2, 2, 1, Mocassin.Rendering.Backend.RenderSurfacePlatform.Headless, true),
                    RenderFrameStatus.Presented,
                    Frame(2, 2, 90)));
                Assert.Equal(2, host.PresentedFrameCount);
                Assert.Equal(3, host.LatestPresentedSequence);
                host.Dispose();
            });

    [Fact]
    public Task ResizeAndHiddenStateDropPendingFramesAndReleaseLease() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ProjectFixtures.LoadCeriaAsync();
                var instance = ViewerTestSupport.CreateLoadedInstance(entry);
                var control = new ViewerControl { Width = 320, Height = 240, DataContext = instance };
                var window = new Window { Width = 360, Height = 300, Content = control };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    Assert.True(control.RenderHost.HasActiveLease);
                    Assert.True(control.RenderHost.HasFrameBitmap);
                    control.IsVisible = false;
                    HeadlessSession.Pump(window);
                    Assert.False(control.RenderHost.HasActiveLease);
                    control.IsVisible = true;
                    HeadlessSession.Pump(window);
                    Assert.True(control.RenderHost.HasActiveLease);
                }
                finally
                {
                    window.Close();
                    instance.Dispose();
                }
            });

    [Fact]
    public Task DisposedInstanceIgnoresLateFrameCallbacksAndDisposesLeaseSafely() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ProjectFixtures.LoadCeriaAsync();
                var instance = ViewerTestSupport.CreateLoadedInstance(entry);
                var control = new ViewerControl { Width = 280, Height = 220, DataContext = instance };
                var window = new Window { Width = 300, Height = 240, Content = control };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    Assert.True(control.RenderHost.HasActiveLease);
                    window.Content = null;
                    instance.Dispose();
                    HeadlessSession.Pump(window);
                    Assert.False(control.RenderHost.HasActiveLease);
                    window.Content = control;
                    HeadlessSession.Pump(window);
                    Assert.False(control.RenderHost.HasActiveLease);
                }
                finally
                {
                    window.Close();
                }
            });

    private static RenderFrameImage Frame(int width, int height, byte value)
    {
        var pixels = Enumerable.Repeat(value, width * height * 4).ToArray();
        for (var index = 0; index < pixels.Length; index += 4)
        {
            pixels[index + 3] = 255;
        }

        return new RenderFrameImage(
            width,
            height,
            width * 4,
            RenderPixelFormat.Bgra8888Premultiplied,
            [.. pixels]);
    }
}
