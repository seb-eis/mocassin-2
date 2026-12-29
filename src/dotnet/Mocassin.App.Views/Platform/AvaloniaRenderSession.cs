// SPDX-License-Identifier: MIT

using Avalonia.Threading;
using Mocassin.App.ViewModels.Viewer;
using Mocassin.Rendering.Backend;
using Mocassin.Rendering.Backend.Frames;
using Mocassin.Rendering.Cameras;
using Mocassin.Rendering.Scenes;
using RenderScene = Mocassin.Rendering.Scenes.Scene;

namespace Mocassin.App.Views.Platform;

/// <summary>
/// Host-side render session over one acquired backend lease. It retains the latest submitted scene/camera so a
/// superseded, resized, or backpressured submission is coalesced and retried without leaving a stale viewport.
/// </summary>
/// <remarks>
/// Submission coalescing is guarded by an internal lock; backend events and captures are dispatched to the UI
/// thread when a dispatcher is available. Disposing detaches backend handlers and disposes the owned lease.
/// </remarks>
internal sealed class AvaloniaRenderSession : IViewerRenderSession
{
    private readonly IRenderBackendLease lease;
    private readonly IRenderBackend backend;
    private readonly bool paceInFlight;
    private readonly object sync = new();
    private RenderScene? latestScene;
    private Camera? latestCamera;
    private RenderColor? latestBackground;
    private long latestVersion;
    private long submittedVersion;
    private long submittedSequence;
    private long lastCompletedSequence;
    private bool submitPending;
    private bool awaitingCompletion;
    private bool submitting;
    private bool disposed;

    /// <summary>
    /// Initializes the session over one lease.
    /// </summary>
    /// <param name="acquired">The acquired lease and effective backend selection.</param>
    /// <param name="paceInFlight">
    /// Whether to coalesce updates while one live frame is in flight. Paced sessions submit the latest scene and
    /// camera after each completion so an in-flight frame is presented instead of superseded by input cadence.
    /// </param>
    public AvaloniaRenderSession(AcquiredRenderLease acquired, bool paceInFlight = false)
    {
        ArgumentNullException.ThrowIfNull(acquired);
        lease = acquired.Lease;
        backend = acquired.Lease.Backend;
        this.paceInFlight = paceInFlight;
        var capabilities = backend.Capabilities;
        Status = ViewerRenderStatus.FromSelection(acquired.Selection, backend.Status) with
        {
            Capabilities = capabilities,
            Message = backend.Status is RenderBackendStatus.Ready
                ? $"{capabilities.ApiName} renderer ready on {capabilities.Renderer}."
                : null,
        };
        backend.StatusChanged += OnBackendStatusChanged;
        backend.FrameCompleted += OnFrameCompleted;
    }

    /// <summary>
    /// Raised when a complete immutable frame is ready for presentation.
    /// </summary>
    public event EventHandler<RenderFrameCompletedEventArgs>? FrameCompleted;

    /// <inheritdoc />
    public ViewerRenderStatus Status { get; private set; }

    /// <inheritdoc />
    public event EventHandler<ViewerRenderStatus>? StatusChanged;

    /// <summary>Gets the latest sequence submitted to the backend, for diagnostics and tests.</summary>
    internal long LatestSubmittedSequence
    {
        get
        {
            lock (sync)
            {
                return submittedSequence;
            }
        }
    }

    /// <inheritdoc />
    public void Submit(RenderScene scene, Camera camera, RenderColor? background = null)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(camera);
        bool ready;
        lock (sync)
        {
            if (disposed)
            {
                return;
            }

            latestScene = scene;
            latestCamera = camera;
            latestBackground = background;
            latestVersion++;
            ready = backend.Status is RenderBackendStatus.Ready;
        }

        if (ready)
        {
            TrySubmitLatest();
        }
    }

    /// <summary>
    /// Resizes the active backend surface.
    /// </summary>
    /// <param name="surface">The new surface dimensions, DPI, and visibility.</param>
    public void Resize(RenderSurface surface)
    {
        ObjectDisposedException.ThrowIf(IsDisposed(), this);
        backend.Resize(surface);
    }

    /// <inheritdoc />
    public Task<RenderFrameImage> CaptureAsync(RenderCaptureRequest request, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(IsDisposed(), this);
        if (paceInFlight)
        {
            SubmitLatestForCapture();
        }

        return backend.CaptureAsync(request, cancellationToken);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (sync)
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            latestScene = null;
            latestCamera = null;
            awaitingCompletion = false;
            submitting = false;
        }

        backend.StatusChanged -= OnBackendStatusChanged;
        backend.FrameCompleted -= OnFrameCompleted;
        lease.Dispose();
    }

    private bool TrySubmitLatest()
    {
        const int maxSynchronousResubmissions = 8;
        var attempts = 0;
        while (true)
        {
            RenderScene? scene;
            Camera? camera;
            RenderColor? background;
            long version;
            lock (sync)
            {
                if (disposed || backend.Status is not RenderBackendStatus.Ready)
                {
                    return false;
                }

                scene = latestScene;
                camera = latestCamera;
                background = latestBackground;
                version = latestVersion;
                if (scene is null || camera is null)
                {
                    return false;
                }

                if (version == submittedVersion && !submitPending)
                {
                    return false;
                }

                if (paceInFlight && (awaitingCompletion || submitting))
                {
                    return false;
                }

                submitting = true;
                if (paceInFlight)
                {
                    awaitingCompletion = true;
                }
            }

            RenderFrameSubmission submission;
            try
            {
                submission = backend.SubmitFrame(
                    scene,
                    camera,
                    new RenderFrameOptions(IsInteractive: false, ClearBackground: true, Background: background, MsaaSampleCount: 1));
            }
            catch
            {
                lock (sync)
                {
                    submitting = false;
                    if (paceInFlight)
                    {
                        awaitingCompletion = false;
                    }
                }

                throw;
            }

            var accepted = false;
            var retry = false;
            lock (sync)
            {
                submitting = false;
                if (disposed)
                {
                    return false;
                }

                if (submission.Disposition == RenderFrameDisposition.Accepted)
                {
                    accepted = true;
                    submittedVersion = version;
                    submittedSequence = submission.Sequence;
                    submitPending = false;
                    if (paceInFlight)
                    {
                        awaitingCompletion = lastCompletedSequence < submission.Sequence;
                    }
                }
                else if (submission.Disposition is RenderFrameDisposition.DroppedBackpressure)
                {
                    submitPending = true;
                    if (paceInFlight)
                    {
                        awaitingCompletion = false;
                    }
                }
                else if (paceInFlight)
                {
                    // Hidden/disposed drops stay deferred until a later submission/status/resize; mark this
                    // version handled so a status or completion event cannot spin on a persistent drop.
                    awaitingCompletion = false;
                    submittedVersion = version;
                    submitPending = false;
                }

                if (paceInFlight)
                {
                    // Only synchronous accepted-frame completions can need an immediate follow-up. Backpressure and
                    // hidden/disposed drops wait for a completion, status change, or new submission.
                    retry = accepted &&
                        !awaitingCompletion &&
                        backend.Status is RenderBackendStatus.Ready &&
                        (submitPending || submittedVersion < latestVersion);
                }
            }

            if (!retry)
            {
                return accepted;
            }

            attempts++;
            if (attempts >= maxSynchronousResubmissions)
            {
                lock (sync)
                {
                    submitPending = true;
                }

                return accepted;
            }
        }
    }

    private void SubmitLatestForCapture()
    {
        RenderScene? scene;
        Camera? camera;
        RenderColor? background;
        long version;
        lock (sync)
        {
            if (disposed || backend.Status is not RenderBackendStatus.Ready || submitting)
            {
                return;
            }

            scene = latestScene;
            camera = latestCamera;
            background = latestBackground;
            version = latestVersion;
            if (scene is null || camera is null ||
                (version == submittedVersion && !submitPending))
            {
                return;
            }

            submitting = true;
        }

        RenderFrameSubmission? submission = null;
        try
        {
            submission = backend.SubmitFrame(
                scene,
                camera,
                new RenderFrameOptions(IsInteractive: false, ClearBackground: true, Background: background, MsaaSampleCount: 1));
        }
        finally
        {
            lock (sync)
            {
                submitting = false;
                if (!disposed && submission is { Disposition: RenderFrameDisposition.Accepted })
                {
                    submittedVersion = version;
                    submittedSequence = submission.Sequence;
                    submitPending = false;
                    awaitingCompletion = lastCompletedSequence < submission.Sequence;
                }
            }
        }
    }

    private bool IsDisposed()
    {
        lock (sync)
        {
            return disposed;
        }
    }

    private void OnBackendStatusChanged(object? sender, RenderBackendStatusChangedEventArgs args)
    {
        bool resubmit;
        lock (sync)
        {
            if (disposed)
            {
                return;
            }

            var current = Status;
            var isFallback = args.IsFallback || (current.Selection?.IsFallback ?? false);
            Status = current with
            {
                Status = args.Status,
                ReasonCode = args.ReasonCode,
                Message = args.Message,
                IsFallback = isFallback,
                Capabilities = backend.Capabilities,
                StatusText = args.Status is RenderBackendStatus.Failed or RenderBackendStatus.Lost
                    ? args.IsFallback ? "2D projection (software fallback)" : "Renderer unavailable"
                    : current.StatusText,
            };
            if (args.Status is not RenderBackendStatus.Ready)
            {
                submitPending = true;
                if (paceInFlight)
                {
                    awaitingCompletion = false;
                }
            }

            resubmit = args.Status is RenderBackendStatus.Ready &&
                (submitPending || submittedVersion < latestVersion);
        }

        StatusChanged?.Invoke(this, Status);
        if (resubmit)
        {
            TrySubmitLatest();
        }
    }

    private void OnFrameCompleted(object? sender, RenderFrameCompletedEventArgs args)
    {
        bool resubmit;
        lock (sync)
        {
            if (disposed)
            {
                return;
            }

            if (args.Sequence > lastCompletedSequence)
            {
                lastCompletedSequence = args.Sequence;
            }

            if (paceInFlight && awaitingCompletion && args.Sequence >= submittedSequence)
            {
                awaitingCompletion = false;
            }

            resubmit = (submitPending || submittedVersion < latestVersion) &&
                args.Status is RenderFrameStatus.Presented
                    or RenderFrameStatus.Superseded
                    or RenderFrameStatus.DroppedResized
                    or RenderFrameStatus.DroppedBackpressure
                    or RenderFrameStatus.Failed;
            if (paceInFlight && submitting)
            {
                resubmit = false;
            }
        }

        Dispatch(() =>
        {
            if (!IsDisposed())
            {
                FrameCompleted?.Invoke(this, args);
            }
        });
        if (resubmit)
        {
            TrySubmitLatest();
        }
    }

    private static void Dispatch(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            action();
        }
        else
        {
            Dispatcher.UIThread.Post(action);
        }
    }
}
