// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Mocassin.App.ViewModels.Viewer;
using Mocassin.App.ViewModels.Viewer.Overlay;
using Mocassin.App.Views.Platform;
using Mocassin.Rendering.Backend;
using Mocassin.Rendering.Backend.Frames;

namespace Mocassin.App.Views.Viewer;

/// <summary>
/// Avalonia frame surface that presents backend-neutral render frames and the shared overlay layer.
/// </summary>
/// <remarks>
/// One render host owns the backend lease and writeable bitmap for its visual-tree lifetime. It acquires a lease
/// when visible and sized, releases it when hidden or detached, submits latest scene/camera updates, ignores stale
/// presentation sequences, and falls back to software once on device loss. All members must run on the Avalonia
/// UI thread except backend frame callbacks, which are marshalled before presentation.
/// </remarks>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "The visual tree owns the control lifetime; leases and bitmaps are released on detach.")]
internal sealed class AvaloniaRenderHost : Control, IDisposable
{
    private ViewerInstanceViewModel? viewModel;
    private TopLevel? topLevel;
    private WindowRenderContext? windowContext;
    private AvaloniaRenderSession? session;
    private AcquiredRenderLease? lease;
    private RenderSurface? currentSurface;
    private WriteableBitmap? bitmap;
    private long latestPresentedSequence;

    /// <summary>
    /// Initializes the render host.
    /// </summary>
    public AvaloniaRenderHost()
    {
        Focusable = false;
        ClipToBounds = true;
        DataContextChanged += (_, _) => AttachViewModel();
        AttachedToVisualTree += (_, _) => AttachVisual();
        DetachedFromVisualTree += (_, _) => DetachVisual();
        SizeChanged += (_, _) => OnViewportChanged();
    }

    /// <summary>Gets the latest presented sequence used to ignore stale frames.</summary>
    internal long LatestPresentedSequence => latestPresentedSequence;

    /// <summary>Gets the number of frames presented since the current lease was acquired.</summary>
    internal int PresentedFrameCount { get; private set; }

    /// <summary>Gets a value indicating whether a backend lease is active.</summary>
    internal bool HasActiveLease => lease is not null;

    /// <summary>Gets a value indicating whether a writeable bitmap is available.</summary>
    internal bool HasFrameBitmap => bitmap is not null;

    /// <summary>
    /// Refreshes lease state after an owning control visibility change.
    /// </summary>
    /// <param name="visible">Whether the owning viewer control is effectively visible.</param>
    internal void RefreshVisibility(bool visible)
    {
        if (!visible)
        {
            ReleaseLease();
        }
        else
        {
            EnsureLease();
        }
    }

    /// <summary>
    /// Presents one immutable frame. Callers must marshal to the UI thread.
    /// </summary>
    /// <param name="image">The validated premultiplied BGRA frame to copy into the writeable bitmap.</param>
    internal unsafe void PresentFrame(RenderFrameImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        image.Validate();
        if (image.Width <= 0 || image.Height <= 0)
        {
            return;
        }

        if (bitmap is null || bitmap.PixelSize.Width != image.Width || bitmap.PixelSize.Height != image.Height)
        {
            bitmap = new WriteableBitmap(
                new PixelSize(image.Width, image.Height),
                new Vector(96, 96),
                PixelFormat.Bgra8888,
                AlphaFormat.Premul);
        }

        using (var locked = bitmap.Lock())
        {
            var rowBytes = image.Width * 4;
            var bytes = image.Pixels.AsSpan();
            var baseAddress = (byte*)locked.Address;
            if (image.Stride == rowBytes && locked.RowBytes == rowBytes)
            {
                bytes[..(rowBytes * image.Height)].CopyTo(new Span<byte>(baseAddress, rowBytes * image.Height));
            }
            else
            {
                for (var row = 0; row < image.Height; row++)
                {
                    var destination = new Span<byte>(baseAddress + (row * locked.RowBytes), rowBytes);
                    bytes.Slice(row * image.Stride, rowBytes).CopyTo(destination);
                }
            }
        }

        PresentedFrameCount++;
        InvalidateVisual();
    }

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var bounds = new Rect(Bounds.Size);
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        context.FillRectangle(new SolidColorBrush(Color.FromRgb(24, 27, 34)), bounds);
        if (bitmap is not null)
        {
            context.DrawImage(bitmap, bounds);
        }

        if (viewModel is not null)
        {
            var overlay = ViewerOverlayBuilder.Build(
                viewModel.Scene,
                viewModel.Camera,
                Math.Max(1, (int)Math.Round(Bounds.Width)),
                Math.Max(1, (int)Math.Round(Bounds.Height)),
                viewModel.Selection,
                viewModel.Request?.Presentation,
                viewModel.Result?.Energy,
                viewModel.RendererMode,
                viewModel.Result);
            ViewerOverlayRenderer.Draw(context, overlay, Bounds.Size, Brushes.LightGray);
        }
    }

    private void AttachViewModel()
    {
        if (viewModel is not null)
        {
            viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            if (ReferenceEquals(viewModel.RenderSession, session))
            {
                viewModel.DetachRenderSession();
            }
        }

        viewModel = DataContext as ViewerInstanceViewModel;
        if (viewModel is not null)
        {
            viewModel.PropertyChanged += OnViewModelPropertyChanged;
        }

        InvalidateVisual();
        EnsureLease();
    }

    private void AttachVisual()
    {
        topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is not null)
        {
            windowContext = AvaloniaRenderWindowRegistry.GetOrCreate(topLevel);
        }

        EnsureLease();
    }

    private void DetachVisual()
    {
        ReleaseLease();
        topLevel = null;
        windowContext = null;
    }

    private void OnViewportChanged()
    {
        EnsureLease();
        if (session is null || viewModel is null)
        {
            return;
        }

        var surface = BuildSurface();
        if (surface == currentSurface)
        {
            return;
        }

        currentSurface = surface;
        session.Resize(surface);
        SubmitLatest();
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(ViewerInstanceViewModel.Scene)
            or nameof(ViewerInstanceViewModel.Result)
            or nameof(ViewerInstanceViewModel.Selection))
        {
            InvalidateVisual();
        }
    }

    private void SubmitLatest()
    {
        if (session is not null && viewModel?.Scene is { } scene)
        {
            session.Submit(scene, viewModel.Camera, viewModel.Request?.Presentation?.Background);
        }
    }

    private void EnsureLease()
    {
        if (viewModel is null || viewModel.IsDisposed || topLevel is null || windowContext is null ||
            !IsEffectivelyVisible || Bounds.Width < 1 || Bounds.Height < 1)
        {
            if (lease is not null && (!IsEffectivelyVisible || Bounds.Width < 1 || Bounds.Height < 1))
            {
                ReleaseLease();
            }

            return;
        }

        if (lease is not null)
        {
            return;
        }

        try
        {
            var isPreview = viewModel.Request?.Presentation.Mode !=
                Mocassin.App.ViewModels.Viewer.Scene.ViewerSceneMode.Full;
            var surface = BuildSurface();
            var acquired = windowContext.Scheduler.Acquire(windowContext, surface, isPreview);
            lease = acquired;
            currentSurface = surface;
            session = new AvaloniaRenderSession(acquired, paceInFlight: true);
            session.FrameCompleted += OnFrameCompleted;
            session.StatusChanged += OnStatusChanged;
            viewModel.AttachRenderSession(session);
        }
        catch (InvalidOperationException)
        {
            lease = null;
            session = null;
        }
    }

    private void ReleaseLease()
    {
        if (session is not null)
        {
            session.FrameCompleted -= OnFrameCompleted;
            session.StatusChanged -= OnStatusChanged;
            if (viewModel is not null && ReferenceEquals(viewModel.RenderSession, session))
            {
                viewModel.DetachRenderSession();
            }

            session.Dispose();
            session = null;
        }

        if (lease is not null)
        {
            windowContext?.Scheduler.Release(lease.CountsTowardGpuLimit);
            lease = null;
        }

        bitmap?.Dispose();
        bitmap = null;
        currentSurface = null;
        PresentedFrameCount = 0;
        latestPresentedSequence = 0;
        InvalidateVisual();
    }

    private RenderSurface BuildSurface()
    {
        var scale = topLevel?.RenderScaling ?? 1.0;
        var width = Math.Max(1, (int)Math.Round(Bounds.Width * scale));
        var height = Math.Max(1, (int)Math.Round(Bounds.Height * scale));
        return new RenderSurface(
            width,
            height,
            scale,
            AvaloniaRenderWindowRegistry.CurrentPlatform,
            IsEffectivelyVisible);
    }

    private void OnFrameCompleted(object? sender, RenderFrameCompletedEventArgs args) => ApplyCompletedFrame(args);

    /// <summary>
    /// Applies one completed live-frame event, ignoring stale presentation sequences.
    /// </summary>
    /// <param name="args">The frame completion payload from the active render session.</param>
    internal void ApplyCompletedFrame(RenderFrameCompletedEventArgs args)
    {
        if (args.Status != RenderFrameStatus.Presented || args.Image is null || args.Sequence < latestPresentedSequence)
        {
            return;
        }

        latestPresentedSequence = args.Sequence;
        PresentFrame(args.Image);
        if (lease is not null && viewModel is not null)
        {
            viewModel.UpdateRenderStatistics(lease.Lease.Backend.Statistics);
        }
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty || string.Equals(change.Property.Name, "IsEffectivelyVisible", StringComparison.Ordinal))
        {
            if (!IsEffectivelyVisible)
            {
                ReleaseLease();
            }
            else
            {
                EnsureLease();
            }
        }
    }

    private void OnStatusChanged(object? sender, ViewerRenderStatus status)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => OnStatusChanged(sender, status));
            return;
        }

        viewModel?.UpdateRenderStatus(status);
        if (status.Status is RenderBackendStatus.Lost or RenderBackendStatus.Failed &&
            lease is not null &&
            lease.Selection.Kind != RenderBackendKind.Software2D &&
            windowContext is not null &&
            viewModel is { IsDisposed: false } &&
            IsEffectivelyVisible)
        {
            FallbackToSoftware();
        }
    }

    private void FallbackToSoftware()
    {
        if (windowContext is null || viewModel is null)
        {
            return;
        }

        var isPreview = viewModel.Request?.Presentation.Mode !=
            Mocassin.App.ViewModels.Viewer.Scene.ViewerSceneMode.Full;
        var surface = BuildSurface();
        ReleaseLease();
        try
        {
            var acquired = windowContext.Scheduler.AcquireSoftwareFallback(windowContext, surface, isPreview);
            lease = acquired;
            currentSurface = surface;
            session = new AvaloniaRenderSession(acquired, paceInFlight: true);
            session.FrameCompleted += OnFrameCompleted;
            session.StatusChanged += OnStatusChanged;
            viewModel.AttachRenderSession(session);
            viewModel.UpdateRenderStatus(session.Status);
        }
        catch (InvalidOperationException)
        {
            lease = null;
            session = null;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        ReleaseLease();
        bitmap?.Dispose();
        bitmap = null;
    }
}
