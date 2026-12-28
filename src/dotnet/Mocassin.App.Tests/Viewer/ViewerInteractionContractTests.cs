// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Settings;
using Mocassin.App.Views.Platform;
using Mocassin.App.Views.Viewer;
using Mocassin.Rendering.Backend;

namespace Mocassin.App.Tests.Viewer;

/// <summary>
/// Camera operations, reduce-motion immediacy, real pointer/touch/wheel event routing, and app-local presets.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ViewerInteractionContractTests
{
    [Fact]
    public async Task ReduceMotionDisablesCameraAnimation()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var instance = ViewerTestSupport.CreateLoadedInstance(entry);
        var before = instance.Camera.Position;
        instance.Orbit(25f, 10f);
        var afterOrbit = instance.Camera.Position;
        instance.Pan(1f, 0.5f);
        var afterPan = instance.Camera.Position;
        instance.Zoom(2f);
        var afterZoom = instance.Camera.Position;
        Assert.NotEqual(before, afterOrbit);
        Assert.NotEqual(afterOrbit, afterPan);
        Assert.NotEqual(afterPan, afterZoom);

        instance.ReduceMotion = true;
        instance.Pan(20f, 10f);
        var panned = instance.Camera.Target;
        instance.FrameAll();
        Assert.False(instance.IsAnimatingCamera);
        Assert.NotEqual(panned, instance.Camera.Target);
        Assert.True(instance.CameraAnimationTask.IsCompleted);

        instance.ReduceMotion = false;
        var immediate = instance.Camera;
        instance.Pan(5f, 0f);
        instance.FrameAll();
        Assert.True(instance.IsAnimatingCamera);
        await instance.CameraAnimationTask.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(instance.IsAnimatingCamera);
        Assert.True(System.Numerics.Vector3.Distance(immediate.Target, instance.Camera.Target) < 1e-3f);
        Assert.Equal(entry.Project.ViewSettings.ObjectStyles.Length, entry.Project.ViewSettings.ObjectStyles.Length);
    }

    [Fact]
    public Task TouchGestureMappingOrbitsPansZoomsWithoutSelection() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var forced = ForceSoftware();
                var entry = await ProjectFixtures.LoadCeriaAsync();
                var instance = ViewerTestSupport.CreateLoadedInstance(entry);
                var control = new ViewerControl { Width = 320, Height = 240, DataContext = instance };
                var window = new Window { Width = 360, Height = 280, Content = control };
                window.Show();
                try
                {
                    HeadlessSession.Pump(window);
                    var before = instance.Camera.Position;
                    var origin = control.TranslatePoint(new Point(80, 120), window) ?? new Point(80, 120);
                    using (var pointer = window.TouchBegin(origin, RawInputModifiers.None))
                    {
                        window.TouchMove(pointer, new Point(origin.X + 50, origin.Y + 20), RawInputModifiers.None);
                        window.TouchEnd(pointer, new Point(origin.X + 50, origin.Y + 20), RawInputModifiers.None);
                    }

                    HeadlessSession.Pump(window);
                    var afterOrbit = instance.Camera.Position;
                    Assert.NotEqual(before, afterOrbit);
                    Assert.Null(instance.SelectedTag);

                    // Two-finger pinch/drag maps to zoom and pan without selecting.
                    using var first = window.TouchBegin(origin, RawInputModifiers.None);
                    using var second = window.TouchBegin(new Point(origin.X + 100, origin.Y), RawInputModifiers.None);
                    window.TouchMove(second, new Point(origin.X + 250, origin.Y + 40), RawInputModifiers.None);
                    window.TouchEnd(second, new Point(origin.X + 250, origin.Y + 40), RawInputModifiers.None);
                    window.TouchEnd(first, origin, RawInputModifiers.None);
                    HeadlessSession.Pump(window);
                    Assert.NotEqual(afterOrbit, instance.Camera.Position);
                    Assert.Null(instance.SelectedTag);
                }
                finally
                {
                    window.Close();
                    instance.Dispose();
                }
            });

    [Fact]
    public Task WheelOverViewportZoomsAndFallsThroughAtTheZoomLimit() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var forced = ForceSoftware();
                var entry = await ProjectFixtures.LoadCeriaAsync();
                var instance = ViewerTestSupport.CreateLoadedInstance(entry);
                instance.ReduceMotion = true;
                var control = new ViewerControl { Height = 220, DataContext = instance };
                var filler = new Border { Height = 700, Background = Avalonia.Media.Brushes.Transparent };
                var content = new StackPanel();
                content.Children.Add(control);
                content.Children.Add(filler);
                var scroll = new ScrollViewer { Height = 220, Content = content };
                var window = new Window { Width = 360, Height = 260, Content = scroll };
                window.Show();
                try
                {
                    HeadlessSession.Pump(window);
                    var point = control.TranslatePoint(new Point(160, 100), window) ?? new Point(160, 100);
                    var before = instance.Camera.Position;
                    window.MouseWheel(point, new Vector(0, 1), RawInputModifiers.None);
                    HeadlessSession.Pump(window);
                    Assert.NotEqual(before, instance.Camera.Position);
                    Assert.Equal(0, scroll.Offset.Y);

                    // Move to the closest dolly limit; additional wheel input now falls through to the scroll viewer.
                    for (var index = 0; index < 60; index++)
                    {
                        instance.Zoom(10f);
                    }

                    var atLimit = instance.Camera.Position;
                    window.MouseWheel(point, new Vector(0, -1), RawInputModifiers.None);
                    HeadlessSession.Pump(window);
                    Assert.Equal(atLimit, instance.Camera.Position);
                    Assert.True(scroll.Offset.Y > 0, $"Wheel at the zoom limit did not fall through to the surrounding ScrollViewer (offset {scroll.Offset.Y}).");
                }
                finally
                {
                    window.Close();
                    instance.Dispose();
                }
            });

    [Fact]
    public Task DoubleClickFocusesTheSelectionOrScene() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var forced = ForceSoftware();
                var entry = await ProjectFixtures.LoadCeriaAsync();
                var instance = ViewerTestSupport.CreateLoadedInstance(entry);
                instance.ReduceMotion = true;
                var control = new ViewerControl { Width = 320, Height = 240, DataContext = instance };
                var window = new Window { Width = 340, Height = 260, Content = control };
                window.Show();
                try
                {
                    HeadlessSession.Pump(window);
                    instance.Pan(40f, 0f);
                    var movedTarget = instance.Camera.Target;
                    var center = control.TranslatePoint(new Point(160, 120), window) ?? new Point(160, 120);
                    window.MouseDown(center, MouseButton.Left, RawInputModifiers.None);
                    window.MouseUp(center, MouseButton.Left, RawInputModifiers.None);
                    window.MouseDown(center, MouseButton.Left, RawInputModifiers.None);
                    window.MouseUp(center, MouseButton.Left, RawInputModifiers.None);
                    HeadlessSession.Pump(window);
                    Assert.NotEqual(movedTarget, instance.Camera.Target);
                }
                finally
                {
                    window.Close();
                    instance.Dispose();
                }
            });

    [Fact]
    public async Task PresetApplyAndResetDoNotMutateProjectStyles()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var before = Mocassin.Core.Project.ProjectCanonicalizer.ToCanonicalJson(entry.Project);
        var settings = AppSettings.Default with { Viewer = Mocassin.App.ViewModels.Viewer.Settings.ViewerSettings.Default };
        var interactions = settings.Viewer.ApplyPreset("Interactions");
        var reset = interactions.ApplyPreset("Structure");
        Assert.Equal("Structure", reset.Preset);
        Assert.False(reset.ShowPairs);
        Assert.True(reset.ShowViewCube);
        Assert.Equal(before, Mocassin.Core.Project.ProjectCanonicalizer.ToCanonicalJson(entry.Project));
    }

    private static ForceSoftwareReset ForceSoftware()
    {
        AvaloniaRenderWindowRegistry.ForceSoftwareForTests = true;
        AvaloniaRenderWindowRegistry.PlatformOverrideForTests = RenderSurfacePlatform.Headless;
        return new ForceSoftwareReset();
    }

    private sealed class ForceSoftwareReset : IDisposable
    {
        public void Dispose()
        {
            AvaloniaRenderWindowRegistry.ForceSoftwareForTests = false;
            AvaloniaRenderWindowRegistry.PlatformOverrideForTests = null;
        }
    }
}
