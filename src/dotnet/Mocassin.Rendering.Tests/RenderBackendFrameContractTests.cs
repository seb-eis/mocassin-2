// SPDX-License-Identifier: MIT

using System.Numerics;
using Mocassin.Rendering.Backend;
using Mocassin.Rendering.Backend.Frames;
using Mocassin.Rendering.Backend.Software;
using Mocassin.Rendering.Cameras;

namespace Mocassin.Rendering.Tests;

/// <summary>
/// Live-frame delivery, immutable image ownership, hidden/resize/dispose rules, and software contract parity.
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
        using var completionSignal = new SemaphoreSlim(0);
        backend.FrameCompleted += (_, args) =>
        {
            lock (frames)
            {
                frames.Add(args);
            }

            completionSignal.Release();
        };
        var scene = Software2DRenderBackendTests.CreateScene();
        var camera = new Camera(new Vector3(0, 0, 6), Vector3.Zero, Vector3.UnitY, ProjectionMode.Perspective);
        var first = backend.SubmitFrame(scene, camera, new RenderFrameOptions(false, true, null, 1));
        Assert.Equal(RenderFrameDisposition.Accepted, first.Disposition);
        Assert.True(await completionSignal.WaitAsync(TimeSpan.FromSeconds(5)), "First live frame completion timed out.");
        var second = backend.SubmitFrame(scene, camera, new RenderFrameOptions(false, true, null, 1));
        Assert.Equal(RenderFrameDisposition.Accepted, second.Disposition);
        Assert.True(second.Sequence > first.Sequence);
        Assert.True(await completionSignal.WaitAsync(TimeSpan.FromSeconds(5)), "Second live frame completion timed out.");
        Assert.Equal(2, frames.Count);
        Assert.All(frames, frame => Assert.Equal(RenderFrameStatus.Presented, frame.Status));
        Assert.True(frames[1].Sequence > frames[0].Sequence);
        var image = frames[0].Image!;
        var original = image.Pixels[0];
        backend.Dispose();
        Assert.Equal(original, image.Pixels[0]);
    }

    [Fact]
    public void LatestWinsBackpressureSupersedesPendingAndDropsInFlightStale()
    {
        var scene = Software2DRenderBackendTests.CreateScene();
        var camera = new Camera(new Vector3(0, 0, 6), Vector3.Zero, Vector3.UnitY, ProjectionMode.Perspective);
        var options = new RenderFrameOptions(false, true, null, 1);
        var started = new List<FrameWorkItem>();
        var completed = new List<RenderFrameCompletedEventArgs>();
        using var scheduler = new LatestWinsFrameScheduler(
            work => started.Add(work),
            args => completed.Add(args));
        scheduler.Resize(new RenderSurface(64, 48, 1, RenderSurfacePlatform.Headless, true));

        var first = scheduler.Submit(scene, camera, options);
        var second = scheduler.Submit(scene, camera, options);
        var third = scheduler.Submit(scene, camera, options);
        Assert.Equal(RenderFrameDisposition.Accepted, first.Disposition);
        Assert.Equal(RenderFrameDisposition.Accepted, second.Disposition);
        Assert.Equal(RenderFrameDisposition.Accepted, third.Disposition);
        Assert.Single(started);
        Assert.Equal(first.Sequence, started[0].Sequence);

        // Completing the stale in-flight frame supersedes it (discarding any image) and starts the latest frame;
        // the replaced pending frame also completes Superseded, in ascending sequence order.
        scheduler.CompleteRender(started[0], Frame(8, 8, 1), null);
        Assert.Equal(2, started.Count);
        Assert.Equal(third.Sequence, started[1].Sequence);
        Assert.Equal([first.Sequence, second.Sequence], completed.Take(2).Select(static item => item.Sequence).ToArray());
        Assert.Equal(RenderFrameStatus.Superseded, completed[0].Status);
        Assert.Equal(RenderFrameStatus.Superseded, completed[1].Status);
        Assert.Null(completed[0].Image);
        Assert.Null(completed[1].Image);

        var latestImage = Frame(8, 8, 2);
        scheduler.CompleteRender(started[1], latestImage, null);
        Assert.Equal(3, completed.Count);
        Assert.Equal(third.Sequence, completed[2].Sequence);
        Assert.Equal(RenderFrameStatus.Presented, completed[2].Status);
        Assert.Same(latestImage, completed[2].Image);
    }

    [Fact]
    public void LatestWinsSchedulerDropsPendingAndInFlightOnResizeAndHidden()
    {
        var scene = Software2DRenderBackendTests.CreateScene();
        var camera = new Camera(new Vector3(0, 0, 6), Vector3.Zero, Vector3.UnitY, ProjectionMode.Perspective);
        var options = new RenderFrameOptions(false, true, null, 1);
        var started = new List<FrameWorkItem>();
        var completed = new List<RenderFrameCompletedEventArgs>();
        using var scheduler = new LatestWinsFrameScheduler(work => started.Add(work), args => completed.Add(args));
        scheduler.Resize(new RenderSurface(64, 48, 1, RenderSurfacePlatform.Headless, true));
        var first = scheduler.Submit(scene, camera, options);
        var second = scheduler.Submit(scene, camera, options);
        Assert.Single(started);

        scheduler.Resize(new RenderSurface(80, 60, 1, RenderSurfacePlatform.Headless, true));
        Assert.Equal([first.Sequence, second.Sequence], completed.Select(static item => item.Sequence).ToArray());
        Assert.All(completed, static item => Assert.Equal(RenderFrameStatus.DroppedResized, item.Status));
        scheduler.CompleteRender(started[0], Frame(8, 8, 3), null);
        Assert.Equal(2, completed.Count); // the already-resolved in-flight frame must not emit twice
        Assert.All(completed, static item => Assert.Equal(RenderFrameStatus.DroppedResized, item.Status));

        scheduler.Resize(new RenderSurface(80, 60, 1, RenderSurfacePlatform.Headless, false));
        var hidden = scheduler.Submit(scene, camera, options);
        Assert.Equal(RenderFrameDisposition.DroppedHidden, hidden.Disposition);
        Assert.Equal(RenderFrameStatus.DroppedHidden, completed[^1].Status);
    }

    [Fact]
    public async Task DisposedSchedulerCancelsAcceptedPendingFrameBeforeDisposeReturns()
    {
        var scene = Software2DRenderBackendTests.CreateScene();
        var camera = new Camera(new Vector3(0, 0, 6), Vector3.Zero, Vector3.UnitY, ProjectionMode.Perspective);
        var options = new RenderFrameOptions(false, true, null, 1);
        var completed = new List<RenderFrameCompletedEventArgs>();
        var scheduler = new LatestWinsFrameScheduler(_ => { }, args => completed.Add(args));
        scheduler.Resize(new RenderSurface(64, 48, 1, RenderSurfacePlatform.Headless, true));
        var submission = scheduler.Submit(scene, camera, options);
        scheduler.Dispose();
        var completion = Assert.Single(completed);
        Assert.Equal(submission.Sequence, completion.Sequence);
        Assert.Equal(RenderFrameStatus.Cancelled, completion.Status);
        Assert.Null(completion.Image);
        await Task.CompletedTask;
    }

    [Fact]
    public void HiddenAndResizedFramesCompleteDropped()
    {
        using var backend = new Software2DRenderBackend();
        backend.Initialize(new RenderSurface(64, 48, 1, RenderSurfacePlatform.Headless, false));
        var statuses = new List<RenderFrameStatus>();
        var presented = new ManualResetEventSlim(false);
        backend.FrameCompleted += (_, args) =>
        {
            lock (statuses)
            {
                statuses.Add(args.Status);
                if (args.Status == RenderFrameStatus.Presented)
                {
                    presented.Set();
                }
            }
        };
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
        Assert.True(presented.Wait(TimeSpan.FromSeconds(5)), "Visible frame did not complete.");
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
        var completed = new ManualResetEventSlim(false);
        backend.FrameCompleted += (_, args) =>
        {
            completion = args;
            completed.Set();
        };
        var submission = backend.SubmitFrame(
            Software2DRenderBackendTests.CreateScene(),
            new Camera(new Vector3(0, 0, 6), Vector3.Zero, Vector3.UnitY, ProjectionMode.Perspective),
            new RenderFrameOptions(false, true, null, 1));
        Assert.Equal(RenderFrameDisposition.Accepted, submission.Disposition);
        Assert.True(completed.Wait(TimeSpan.FromSeconds(5)), "Software frame completion timed out.");
        Assert.NotNull(completion);
        Assert.Equal(submission.Sequence, completion!.Sequence);
        Assert.Equal(RenderFrameStatus.Presented, completion.Status);
        Assert.NotNull(completion.Image);
        Assert.Equal(48, completion.Image!.Width);
    }

    private static RenderFrameImage Frame(int width, int height, byte value)
    {
        var pixels = Enumerable.Repeat(value, width * height * 4).ToArray();
        return new RenderFrameImage(width, height, width * 4, RenderPixelFormat.Bgra8888Premultiplied, [.. pixels]);
    }
}
