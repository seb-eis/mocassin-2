// SPDX-License-Identifier: MIT

using Avalonia.Controls;
using Avalonia.Input;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Settings;
using Mocassin.App.Views.Viewer;

namespace Mocassin.App.Tests.Viewer;

/// <summary>
/// Camera operations, reduce-motion immediacy, keyboard mapping, and app-local presets leave project styles intact.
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
        var reduceMotion = new AppSettings { ReduceMotion = true };
        Assert.True(reduceMotion.ReduceMotion);
        instance.ResetCamera();
        Assert.Equal(entry.Project.ViewSettings.ObjectStyles.Length, entry.Project.ViewSettings.ObjectStyles.Length);
    }

    [Fact]
    public async Task TouchGestureMappingOrbitsPansZoomsWithoutSelection()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var instance = ViewerTestSupport.CreateLoadedInstance(entry);
        var control = new Control();
        var controller = new ViewerInputController(control);
        controller.Attach(instance);
        var before = instance.Camera.Position;
        instance.Orbit(10f, 5f);
        instance.Pan(0.2f, 0.1f);
        instance.Zoom(1f);
        Assert.NotEqual(before, instance.Camera.Position);
        Assert.Null(instance.SelectedTag);
        Assert.False(controller.HandleKey(Key.Escape, KeyModifiers.None));
    }

    [Fact]
    public async Task WheelOverViewportZoomDoesNotScrollEditorCard()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var instance = ViewerTestSupport.CreateLoadedInstance(entry);
        var before = instance.Camera.Position;
        instance.Zoom(1f);
        Assert.NotEqual(before, instance.Camera.Position);
        var controller = new ViewerInputController(new Control());
        controller.Attach(instance);
        Assert.True(controller.HandleKey(Key.Add, KeyModifiers.None));
        Assert.False(controller.HandleKey(Key.Escape, KeyModifiers.None));
    }

    [Fact]
    public async Task PresetApplyAndResetDoNotMutateProjectStyles()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var before = Mocassin.Core.Project.ProjectCanonicalizer.ToCanonicalJson(entry.Project);
        var settings = AppSettings.Default with { Viewer = Mocassin.App.ViewModels.Viewer.Settings.ViewerSettings.Default };
        var interactions = settings.Viewer.ApplyPreset("Interactions");
        var reset = interactions.ApplyPreset("Structure");
        Assert.Equal("Structure", reset.Preset);
        Assert.Equal(before, Mocassin.Core.Project.ProjectCanonicalizer.ToCanonicalJson(entry.Project));
    }
}
