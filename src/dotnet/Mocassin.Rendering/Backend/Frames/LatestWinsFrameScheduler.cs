// SPDX-License-Identifier: MIT

using Mocassin.Rendering.Cameras;
using Mocassin.Rendering.Scenes;

namespace Mocassin.Rendering.Backend.Frames;

/// <summary>
/// One immutable live-frame request captured at submission time together with the surface generation it targets.
/// </summary>
/// <param name="Sequence">The monotonically increasing submission sequence.</param>
/// <param name="Scene">The immutable scene submitted for the frame.</param>
/// <param name="Camera">The camera active at submission time.</param>
/// <param name="Options">The frame options to apply.</param>
/// <param name="Surface">The surface snapshot captured with the submission.</param>
/// <param name="SurfaceGeneration">The scheduler surface generation that invalidates the frame on resize or hide.</param>
internal sealed record FrameWorkItem(
    long Sequence,
    Scene Scene,
    Camera Camera,
    RenderFrameOptions Options,
    RenderSurface Surface,
    long SurfaceGeneration);

/// <summary>
/// Latest-wins live-frame scheduler with one pending slot and at most one in-flight item.
/// Completions are emitted in ascending sequence order, and a newer accepted submission supersedes an older
/// in-flight or pending frame.
/// </summary>
internal sealed class LatestWinsFrameScheduler : IDisposable
{
    private readonly object sync = new();
    private readonly Action<FrameWorkItem> startRender;
    private readonly Action<RenderFrameCompletedEventArgs> emitCompletion;
    private readonly Dictionary<long, RenderFrameCompletedEventArgs> ready = [];
    private RenderSurface surface = new(1, 1, 1.0, RenderSurfacePlatform.Headless, false);
    private long surfaceGeneration;
    private long sequence;
    private long nextEmitSequence = 1;
    private FrameWorkItem? inFlight;
    private FrameWorkItem? pending;
    private bool inFlightResolved;
    private bool pumping;
    private bool disposed;

    /// <summary>
    /// Initializes a scheduler.
    /// </summary>
    public LatestWinsFrameScheduler(Action<FrameWorkItem> startRender, Action<RenderFrameCompletedEventArgs> emitCompletion)
    {
        this.startRender = startRender ?? throw new ArgumentNullException(nameof(startRender));
        this.emitCompletion = emitCompletion ?? throw new ArgumentNullException(nameof(emitCompletion));
    }

    /// <summary>Gets a value indicating whether the scheduler is disposed.</summary>
    public bool IsDisposed
    {
        get
        {
            lock (sync)
            {
                return disposed;
            }
        }
    }

    /// <summary>Gets the current output surface.</summary>
    public RenderSurface Surface
    {
        get
        {
            lock (sync)
            {
                return surface;
            }
        }
    }

    /// <summary>Gets the current surface generation.</summary>
    public long SurfaceGeneration
    {
        get
        {
            lock (sync)
            {
                return surfaceGeneration;
            }
        }
    }

    /// <summary>Updates the current surface and drops pending/in-flight frames for old geometry.</summary>
    public void Resize(RenderSurface nextSurface)
    {
        ArgumentNullException.ThrowIfNull(nextSurface);
        if (nextSurface.PixelWidth <= 0 || nextSurface.PixelHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(nextSurface), "Render surface dimensions must be positive.");
        }

        lock (sync)
        {
            if (disposed)
            {
                return;
            }

            var geometryChanged = surface.PixelWidth != nextSurface.PixelWidth ||
                surface.PixelHeight != nextSurface.PixelHeight ||
                Math.Abs(surface.DpiScale - nextSurface.DpiScale) > 1e-9 ||
                surface.Platform != nextSurface.Platform;
            var visibilityChanged = surface.IsVisible != nextSurface.IsVisible;
            if (!geometryChanged && !visibilityChanged)
            {
                return;
            }

            surface = nextSurface;
            surfaceGeneration++;
            if (pending is not null)
            {
                ResolveLocked(
                    pending.Sequence,
                    pending.Surface,
                    nextSurface.IsVisible ? RenderFrameStatus.DroppedResized : RenderFrameStatus.DroppedHidden,
                    null,
                    nextSurface.IsVisible ? "The render surface was resized." : "The render surface is hidden.");
                pending = null;
            }

            if (inFlight is not null && !inFlightResolved)
            {
                ResolveLocked(
                    inFlight.Sequence,
                    inFlight.Surface,
                    nextSurface.IsVisible ? RenderFrameStatus.DroppedResized : RenderFrameStatus.DroppedHidden,
                    null,
                    nextSurface.IsVisible ? "The render surface was resized." : "The render surface is hidden.");
                inFlightResolved = true;
            }
        }

        PumpCompletions();
    }

    /// <summary>Submits the latest scene/camera for live presentation.</summary>
    public RenderFrameSubmission Submit(Scene scene, Camera camera, RenderFrameOptions options)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(camera);
        ArgumentNullException.ThrowIfNull(options);

        FrameWorkItem? start = null;
        RenderFrameSubmission submission;
        lock (sync)
        {
            if (disposed)
            {
                return new RenderFrameSubmission(++sequence, RenderFrameDisposition.DroppedDisposed, "The renderer is disposed.");
            }

            var currentSurface = surface;
            var currentGeneration = surfaceGeneration;
            var frameSequence = ++sequence;
            if (!currentSurface.IsVisible)
            {
                ResolveLocked(frameSequence, currentSurface, RenderFrameStatus.DroppedHidden, null, "The render surface is hidden.");
                submission = new RenderFrameSubmission(frameSequence, RenderFrameDisposition.DroppedHidden, "The render surface is hidden.");
            }
            else
            {
                var work = new FrameWorkItem(frameSequence, scene, camera, options, currentSurface, currentGeneration);
                if (pending is not null)
                {
                    ResolveLocked(
                        pending.Sequence,
                        pending.Surface,
                        RenderFrameStatus.Superseded,
                        null,
                        "A newer frame replaced the pending frame.");
                }

                pending = work;
                if (inFlight is null)
                {
                    inFlight = pending;
                    pending = null;
                    inFlightResolved = false;
                    start = inFlight;
                }

                submission = new RenderFrameSubmission(frameSequence, RenderFrameDisposition.Accepted);
            }
        }

        if (start is not null)
        {
            startRender(start);
        }

        PumpCompletions();
        return submission;
    }

    /// <summary>Completes one render callback and starts any pending latest frame.</summary>
    public void CompleteRender(FrameWorkItem work, RenderFrameImage? image, string? failureMessage, bool cancelled = false)
    {
        ArgumentNullException.ThrowIfNull(work);
        FrameWorkItem? start = null;
        lock (sync)
        {
            if (!ReferenceEquals(inFlight, work))
            {
                return;
            }

            var wasResolved = inFlightResolved;
            inFlight = null;
            inFlightResolved = false;
            if (disposed)
            {
                if (!wasResolved)
                {
                    ResolveLocked(work.Sequence, work.Surface, RenderFrameStatus.Cancelled, null, "The renderer was disposed.");
                }
            }
            else if (!wasResolved)
            {
                if (cancelled)
                {
                    ResolveLocked(work.Sequence, work.Surface, RenderFrameStatus.Cancelled, null, "The frame was cancelled.");
                }
                else if (!string.IsNullOrWhiteSpace(failureMessage))
                {
                    ResolveLocked(work.Sequence, work.Surface, RenderFrameStatus.Failed, null, failureMessage);
                }
                else if (work.SurfaceGeneration != surfaceGeneration)
                {
                    ResolveLocked(
                        work.Sequence,
                        work.Surface,
                        surface.IsVisible ? RenderFrameStatus.DroppedResized : RenderFrameStatus.DroppedHidden,
                        null,
                        surface.IsVisible ? "The render surface was resized." : "The render surface is hidden.");
                }
                else if (work.Sequence != sequence)
                {
                    ResolveLocked(
                        work.Sequence,
                        work.Surface,
                        RenderFrameStatus.Superseded,
                        null,
                        "A newer frame superseded this in-flight frame.");
                }
                else
                {
                    ResolveLocked(work.Sequence, work.Surface, RenderFrameStatus.Presented, image, null);
                }
            }

            if (!disposed && pending is not null)
            {
                inFlight = pending;
                pending = null;
                inFlightResolved = false;
                start = inFlight;
            }
        }

        if (start is not null)
        {
            startRender(start);
        }

        PumpCompletions();
    }

    /// <summary>Disposes the scheduler, completing pending work as Cancelled before returning.</summary>
    public void Dispose()
    {
        lock (sync)
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            if (pending is not null)
            {
                ResolveLocked(pending.Sequence, pending.Surface, RenderFrameStatus.Cancelled, null, "The renderer was disposed.");
                pending = null;
            }

            if (inFlight is not null && !inFlightResolved)
            {
                ResolveLocked(inFlight.Sequence, inFlight.Surface, RenderFrameStatus.Cancelled, null, "The renderer was disposed.");
                inFlightResolved = true;
            }

            inFlight = null;
            foreach (var item in ready.Values.Where(static item => item.Status != RenderFrameStatus.Cancelled).ToArray())
            {
                ready[item.Sequence] = item with { Status = RenderFrameStatus.Cancelled, Image = null, Message = "The renderer was disposed." };
            }
        }

        PumpCompletions();
    }

    private void ResolveLocked(
        long frameSequence,
        RenderSurface frameSurface,
        RenderFrameStatus frameStatus,
        RenderFrameImage? image,
        string? message)
    {
        if (frameSequence < nextEmitSequence || ready.ContainsKey(frameSequence))
        {
            return;
        }

        ready[frameSequence] = new RenderFrameCompletedEventArgs(
            frameSequence,
            frameSurface,
            frameStatus,
            image,
            message);
    }

    private void PumpCompletions()
    {
        lock (sync)
        {
            if (pumping)
            {
                return;
            }

            pumping = true;
        }

        try
        {
            while (true)
            {
                RenderFrameCompletedEventArgs? args;
                lock (sync)
                {
                    if (!ready.Remove(nextEmitSequence, out args))
                    {
                        pumping = false;
                        return;
                    }

                    nextEmitSequence++;
                }

                emitCompletion(args);
            }
        }
        catch
        {
            lock (sync)
            {
                pumping = false;
            }

            throw;
        }
    }
}
