// SPDX-License-Identifier: MIT

using System.Numerics;
using Mocassin.Rendering.Backend;
using Mocassin.Rendering.Backend.Frames;
using Mocassin.Rendering.Backend.Software;
using Mocassin.Rendering.Cameras;

namespace Mocassin.Rendering.Tests;

/// <summary>
/// Live-frame delivery, immutable image ownership, hidden/disposed rules, and software contract parity.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class RenderBackendFrameContractTests
{
    [Fact]
    public async Task LiveFrameCompletionCopiesImmutableImageAndOrdersSequences()
    {
        using var backend = new Software2DRenderBackend();
        backend.Initialize(new RenderSurface(32, 24, 1, RenderSurfacePlatform.Headless, true));
        var frames = new List<RenderFrameCompletedEventArgs>();
        backend.FrameCompleted += (_, args) => frames.Add(args);
        var scene = Software2DRenderBackendTests.CreateScene();
        var camera = new Camera(new Vector3(0, 0, 6), Vector3.Zero, Vector3.UnitY, ProjectionMode.Perspective);
        var first = backend.SubmitFrame(scene, camera, new RenderFrameOptions(false, true, null, 1));
        var second = backend.SubmitFrame(scene, camera, new RenderFrameOptions(false, true, null, 1));
        Assert.Equal(RenderFrameDisposition.Accepted, first.Disposition);
        Assert.Equal(RenderFrameDisposition.Accepted, second.Disposition);
        Assert.True(second.Sequence > first.Sequence);
        Assert.Equal(2, frames.Count);
        Assert.All(frames, frame => Assert.Equal(RenderFrameStatus.Presented, frame.Status));
        Assert.True(frames[1].Sequence > frames[0].Sequence);
        var image = frames[0].Image!;
        var original = image.Pixels[0];
        backend.Dispose();
        Assert.Equal(original, image.Pixels[0]);
        await Task.CompletedTask;
    }

    [Fact]
    public void LatestWinsBackpressureSupersedesPendingAndDropsInFlightStale()
    {
        using var backend = new Software2DRenderBackend();
        backend.Initialize(new RenderSurface(64, 48, 1, RenderSurfacePlatform.Headless, true));
        var statuses = new List<RenderFrameStatus>();
        var reentered = false;
        backend.FrameCompleted += (_, args) =>
        {
            statuses.Add(args.Status);
            if (!reentered && args.Status == RenderFrameStatus.Presented)
            {
                reentered = true;
                var nested = backend.SubmitFrame(
                    Software2DRenderBackendTests.CreateScene(),
                    new Camera(new Vector3(0, 0, 6), Vector3.Zero, Vector3.UnitY, ProjectionMode.Perspective),
                    new RenderFrameOptions(false, true, null, 1));
                Assert.Equal(RenderFrameDisposition.DroppedBackpressure, nested.Disposition);
            }
        };
        var submission = backend.SubmitFrame(
            Software2DRenderBackendTests.CreateScene(),
            new Camera(new Vector3(0, 0, 6), Vector3.Zero, Vector3.UnitY, ProjectionMode.Perspective),
            new RenderFrameOptions(false, true, null, 1));
        Assert.Equal(RenderFrameDisposition.Accepted, submission.Disposition);
        Assert.Contains(RenderFrameStatus.Presented, statuses);
        Assert.Contains(RenderFrameStatus.DroppedBackpressure, statuses);
    }

    [Fact]
    public void HiddenAndResizedFramesCompleteDropped()
    {
        using var backend = new Software2DRenderBackend();
        backend.Initialize(new RenderSurface(64, 48, 1, RenderSurfacePlatform.Headless, false));
        var statuses = new List<RenderFrameStatus>();
        backend.FrameCompleted += (_, args) => statuses.Add(args.Status);
        var hidden = backend.SubmitFrame(
            Software2DRenderBackendTests.CreateScene(),
            new Camera(new Vector3(0, 0, 6), Vector3.Zero, Vector3.UnitY, ProjectionMode.Perspective),
            new RenderFrameOptions(false, true, null, 1));
        Assert.Equal(RenderFrameDisposition.DroppedHidden, hidden.Disposition);
        Assert.Equal(RenderFrameStatus.DroppedHidden, statuses[0]);
        backend.Resize(new RenderSurface(80, 60, 1.5, RenderSurfacePlatform.Headless, true));
        var visible = backend.SubmitFrame(
            Software2DRenderBackendTests.CreateScene(),
            new Camera(new Vector3(0, 0, 6), Vector3.Zero, Vector3.UnitY, ProjectionMode.Perspective),
            new RenderFrameOptions(false, true, null, 1));
        Assert.Equal(RenderFrameDisposition.Accepted, visible.Disposition);
        Assert.Equal(RenderFrameStatus.Presented, statuses[^1]);
    }

    [Fact]
    public async Task DisposedBackendReturnsDroppedDisposedStopsEventsAndCaptureThrows()
    {
        var backend = new Software2DRenderBackend();
        backend.Initialize(new RenderSurface(32, 32, 1, RenderSurfacePlatform.Headless, true));
        var completed = 0;
        backend.FrameCompleted += (_, _) => completed++;
        backend.Dispose();
        var submission = backend.SubmitFrame(
            Software2DRenderBackendTests.CreateScene(),
            new Camera(new Vector3(0, 0, 6), Vector3.Zero, Vector3.UnitY, ProjectionMode.Perspective),
            new RenderFrameOptions(false, true, null, 1));
        Assert.Equal(RenderFrameDisposition.DroppedDisposed, submission.Disposition);
        Assert.Equal(0, completed);
        await Assert.ThrowsAsync<ObjectDisposedException>(() =>
            backend.CaptureAsync(new RenderCaptureRequest(16, 16, false, null)));
    }

    [Fact]
    public void Software2DCompletesThroughSameContract()
    {
        using var backend = new Software2DRenderBackend();
        backend.Initialize(new RenderSurface(48, 48, 1, RenderSurfacePlatform.Headless, true));
        RenderFrameCompletedEventArgs? completion = null;
        backend.FrameCompleted += (_, args) => completion = args;
        var submission = backend.SubmitFrame(
            Software2DRenderBackendTests.CreateScene(),
            new Camera(new Vector3(0, 0, 6), Vector3.Zero, Vector3.UnitY, ProjectionMode.Perspective),
            new RenderFrameOptions(false, true, null, 1));
        Assert.Equal(RenderFrameDisposition.Accepted, submission.Disposition);
        Assert.NotNull(completion);
        Assert.Equal(submission.Sequence, completion!.Sequence);
        Assert.Equal(RenderFrameStatus.Presented, completion.Status);
        Assert.NotNull(completion.Image);
        Assert.Equal(48, completion.Image!.Width);
    }
}
