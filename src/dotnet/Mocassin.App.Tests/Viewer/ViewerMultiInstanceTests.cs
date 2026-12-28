// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Viewer;
using Mocassin.Rendering.Scenes;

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
}
