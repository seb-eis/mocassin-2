// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Mocassin.App.ViewModels.Viewer;

namespace Mocassin.App.Views.Viewer;

/// <summary>
/// Pointer, touch, wheel, and keyboard camera/picking controller for one viewer control.
/// </summary>
/// <remarks>
/// Left drag past the four-pixel threshold orbits, click picks, middle/right drag pans, wheel zoom marks handled
/// only when the camera changed, one-finger touch orbits, two-finger pinch/pan zooms and pans, and arrows, +/-,
/// R, F, and Shift+F map to camera actions while reserved shell gestures return false. The controller attaches
/// once and must operate on the UI thread.
/// </remarks>
internal sealed class ViewerInputController
{
    private const double dragThreshold = 4.0;
    private readonly Control control;
    private ViewerInstanceViewModel? viewModel;
    private bool attached;
    private bool pressed;
    private bool dragged;
    private bool panning;
    private Point pressOrigin;
    private Point lastPoint;
    private long lastClickTimestamp;
    private Point lastClickPosition;
    private readonly Dictionary<int, Point> touchPoints = [];

    /// <summary>
    /// Initializes the controller for a control.
    /// </summary>
    public ViewerInputController(Control control)
    {
        this.control = control ?? throw new ArgumentNullException(nameof(control));
    }

    /// <summary>
    /// Attaches to a viewer view model and installs the control input handlers once.
    /// </summary>
    /// <param name="model">The viewer instance whose camera and picker receive input, or null to detach behavior.</param>
    public void Attach(ViewerInstanceViewModel? model)
    {
        viewModel = model;
        if (attached)
        {
            return;
        }

        attached = true;
        control.PointerPressed += OnPointerPressed;
        control.PointerMoved += OnPointerMoved;
        control.PointerReleased += OnPointerReleased;
        control.PointerWheelChanged += OnPointerWheel;
        control.DoubleTapped += OnDoubleTapped;
        control.KeyDown += OnKeyDown;
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs args)
    {
        if (viewModel is null)
        {
            return;
        }

        control.Focus();
        var point = args.GetCurrentPoint(control);
        if (point.Properties.IsLeftButtonPressed)
        {
            pressed = true;
            dragged = false;
            panning = false;
            pressOrigin = point.Position;
            lastPoint = point.Position;
            args.Pointer.Capture(control);
        }
        else if (point.Properties.IsMiddleButtonPressed || point.Properties.IsRightButtonPressed)
        {
            pressed = true;
            dragged = true;
            panning = true;
            pressOrigin = point.Position;
            lastPoint = point.Position;
            args.Pointer.Capture(control);
        }

        if (args.Pointer.Type == PointerType.Touch)
        {
            touchPoints[args.Pointer.Id] = point.Position;
            pressed = true;
            dragged = false;
            panning = false;
            pressOrigin = point.Position;
            lastPoint = point.Position;
        }
    }

    private void OnPointerMoved(object? sender, PointerEventArgs args)
    {
        if (viewModel is null)
        {
            return;
        }

        var point = args.GetCurrentPoint(control);
        if (args.Pointer.Type == PointerType.Touch && touchPoints.ContainsKey(args.Pointer.Id))
        {
            HandleTouchMove(args.Pointer.Id, point.Position);
            return;
        }

        if (!pressed)
        {
            return;
        }

        var dx = point.Position.X - lastPoint.X;
        var dy = point.Position.Y - lastPoint.Y;
        if (!dragged && Math.Sqrt(((point.Position.X - pressOrigin.X) * (point.Position.X - pressOrigin.X)) +
                                 ((point.Position.Y - pressOrigin.Y) * (point.Position.Y - pressOrigin.Y))) > dragThreshold)
        {
            dragged = true;
        }

        if (dragged)
        {
            if (panning)
            {
                var distance = Math.Max(0.5f, (viewModel.Camera.Target - viewModel.Camera.Position).Length());
                var scale = distance * 0.0015f;
                viewModel.Pan((float)-dx * scale, (float)dy * scale);
            }
            else
            {
                viewModel.Orbit((float)dx * 0.4f, (float)dy * 0.4f);
            }
        }

        lastPoint = point.Position;
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs args)
    {
        if (viewModel is null)
        {
            return;
        }

        if (args.Pointer.Type == PointerType.Touch)
        {
            touchPoints.Remove(args.Pointer.Id);
        }

        if (pressed && !dragged && !panning && control.Bounds.Width > 0 && control.Bounds.Height > 0)
        {
            var point = args.GetCurrentPoint(control);
            var ndcX = (float)(((point.Position.X / control.Bounds.Width) * 2.0) - 1.0);
            var ndcY = (float)(1.0 - ((point.Position.Y / control.Bounds.Height) * 2.0));
            var aspect = (float)(control.Bounds.Width / control.Bounds.Height);
            var now = Environment.TickCount64;
            var isDoubleClick = args.Pointer.Type != PointerType.Touch &&
                now - lastClickTimestamp <= 500 &&
                Distance(point.Position, lastClickPosition) <= dragThreshold;
            var hit = viewModel.Pick(ndcX, ndcY, aspect, args.KeyModifiers.HasFlag(KeyModifiers.Control));
            if (isDoubleClick)
            {
                if (hit?.Tag is not null || viewModel.SelectedTag is not null)
                {
                    viewModel.FrameSelection();
                }
                else
                {
                    viewModel.FrameAll();
                }

                lastClickTimestamp = 0;
            }
            else
            {
                lastClickTimestamp = args.Pointer.Type == PointerType.Touch ? 0 : now;
                lastClickPosition = point.Position;
            }
        }

        pressed = false;
        dragged = false;
        panning = false;
        args.Pointer.Capture(null);
    }

    private void OnPointerWheel(object? sender, PointerWheelEventArgs args)
    {
        if (viewModel is null)
        {
            return;
        }

        var before = viewModel.Camera.Position;
        viewModel.Zoom((float)args.Delta.Y);
        args.Handled = viewModel.Camera.Position != before;
    }

    private void OnDoubleTapped(object? sender, TappedEventArgs args)
    {
        if (viewModel is null || control.Bounds.Width <= 0 || control.Bounds.Height <= 0)
        {
            return;
        }

        var position = args.GetPosition(control);
        var ndcX = (float)(((position.X / control.Bounds.Width) * 2.0) - 1.0);
        var ndcY = (float)(1.0 - ((position.Y / control.Bounds.Height) * 2.0));
        var aspect = (float)(control.Bounds.Width / control.Bounds.Height);
        var hit = viewModel.Pick(ndcX, ndcY, aspect, additive: false);
        if (hit?.Tag is not null || viewModel.SelectedTag is not null)
        {
            viewModel.FrameSelection();
        }
        else
        {
            viewModel.FrameAll();
        }

        args.Handled = true;
    }

    private void OnKeyDown(object? sender, KeyEventArgs args)
    {
        if (HandleKey(args.Key, args.KeyModifiers))
        {
            args.Handled = true;
        }
    }

    /// <summary>
    /// Maps one keyboard gesture for the viewer. Modifier combinations reserved by the shell return false.
    /// </summary>
    /// <param name="key">The pressed key.</param>
    /// <param name="modifiers">The active key modifiers.</param>
    /// <returns><see langword="true"/> when the viewer handled the gesture and the event should be marked handled.</returns>
    internal bool HandleKey(Key key, KeyModifiers modifiers)
    {
        if (viewModel is null)
        {
            return false;
        }

        if (modifiers == KeyModifiers.None)
        {
            switch (key)
            {
                case Key.Left:
                    viewModel.Orbit(-8f, 0f);
                    return true;
                case Key.Right:
                    viewModel.Orbit(8f, 0f);
                    return true;
                case Key.Up:
                    viewModel.Orbit(0f, -8f);
                    return true;
                case Key.Down:
                    viewModel.Orbit(0f, 8f);
                    return true;
                case Key.Add:
                case Key.OemPlus:
                    viewModel.Zoom(1f);
                    return true;
                case Key.Subtract:
                case Key.OemMinus:
                    viewModel.Zoom(-1f);
                    return true;
                case Key.R:
                    viewModel.ResetCamera();
                    return true;
                case Key.F:
                    viewModel.FrameAll();
                    return true;
                case Key.Escape:
                    return false;
            }
        }
        else if (modifiers == KeyModifiers.Shift && key == Key.F)
        {
            viewModel.FrameAll();
            return true;
        }

        return false;
    }

    private void HandleTouchMove(int pointerId, Point position)
    {
        if (viewModel is null)
        {
            return;
        }

        if (touchPoints.Count == 1)
        {
            if (touchPoints.TryGetValue(pointerId, out var previous))
            {
                var dx = position.X - previous.X;
                var dy = position.Y - previous.Y;
                if (Math.Sqrt((dx * dx) + (dy * dy)) > dragThreshold)
                {
                    pressed = true;
                    dragged = true;
                    viewModel.Orbit((float)dx * 0.4f, (float)dy * 0.4f);
                }
            }

            touchPoints[pointerId] = position;
            return;
        }

        if (touchPoints.Count >= 2)
        {
            var ids = touchPoints.Keys.Take(2).ToArray();
            var oldA = touchPoints[ids[0]];
            var oldB = touchPoints[ids[1]];
            var previousDistance = Math.Max(1.0, Distance(oldA, oldB));
            var previousCenter = new Point((oldA.X + oldB.X) * 0.5, (oldA.Y + oldB.Y) * 0.5);
            touchPoints[pointerId] = position;
            var newA = touchPoints[ids[0]];
            var newB = touchPoints[ids[1]];
            var newDistance = Math.Max(1.0, Distance(newA, newB));
            var newCenter = new Point((newA.X + newB.X) * 0.5, (newA.Y + newB.Y) * 0.5);
            var panDx = newCenter.X - previousCenter.X;
            var panDy = newCenter.Y - previousCenter.Y;
            if (Math.Abs(panDx) > 0.5 || Math.Abs(panDy) > 0.5)
            {
                var distance = Math.Max(0.5f, (viewModel.Camera.Target - viewModel.Camera.Position).Length());
                var scale = distance * 0.0015f;
                viewModel.Pan((float)-panDx * scale, (float)panDy * scale);
            }

            var ratio = newDistance / previousDistance;
            if (Math.Abs(ratio - 1.0) > 0.01)
            {
                viewModel.Zoom((float)Math.Log(ratio, 1.1));
            }

            pressed = false;
            dragged = true;
        }
    }

    private static double Distance(Point a, Point b) =>
        Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));
}
