// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Mocassin.App.ViewModels.Documents;
using Mocassin.App.ViewModels.Shell;

namespace Mocassin.App.Views.Shell;

/// <summary>
/// Document tab region with middle-click close and pointer-driven internal tab reordering.
/// </summary>
internal sealed partial class DocumentsRegionView : UserControl
{
    private const double dragThreshold = 4d;

    private DocumentViewModel? dragDocument;
    private int dragSourceIndex = -1;
    private Point dragOrigin;
    private bool dragging;
    private int dropInsertionIndex;
    private TopLevel? attachedTopLevel;

    /// <summary>Initializes the view.</summary>
    public DocumentsRegionView()
    {
        InitializeComponent();
        AddHandler(PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, OnPointerMoved, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, OnPointerReleased, RoutingStrategies.Tunnel);
        AddHandler(PointerCaptureLostEvent, OnPointerCaptureLost, RoutingStrategies.Direct);
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
        AttachedToVisualTree += OnAttachedToVisualTree;
        DetachedFromVisualTree += OnDetachedFromVisualTree;
    }

    /// <summary>Gets a value indicating whether a tab drag is active.</summary>
    internal bool IsDragging => dragging;

    /// <summary>Gets the current insertion slot.</summary>
    internal int DropInsertionIndex => dropInsertionIndex;

    private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        attachedTopLevel = TopLevel.GetTopLevel(this);
        attachedTopLevel?.AddHandler(KeyDownEvent, OnTopLevelKeyDown, RoutingStrategies.Tunnel);
    }

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        attachedTopLevel?.RemoveHandler(KeyDownEvent, OnTopLevelKeyDown);
        attachedTopLevel = null;
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsMiddleButtonPressed)
        {
            var middleTab = (e.Source as Visual)?.FindAncestorOfType<TabItem>();
            if (middleTab?.DataContext is DocumentViewModel document && document.CloseCommand?.CanExecute(null) == true)
            {
                e.Handled = true;
                document.CloseCommand.Execute(null);
            }

            return;
        }

        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed
            || DataContext is not ShellViewModel shell
            || e.Source is not Visual source
            || source.FindAncestorOfType<Button>() is not null)
        {
            return;
        }

        var tab = source as TabItem ?? source.FindAncestorOfType<TabItem>();
        if (tab?.DataContext is not DocumentViewModel target)
        {
            return;
        }

        var index = shell.Documents.Documents.IndexOf(target);
        if (index < 0)
        {
            return;
        }

        dragDocument = target;
        dragSourceIndex = index;
        dragOrigin = e.GetPosition(this);
        dragging = false;
        dropInsertionIndex = index;
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (dragDocument is null || DataContext is not ShellViewModel shell)
        {
            return;
        }

        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            CancelDrag(e.Pointer);
            return;
        }

        var position = e.GetPosition(this);
        if (!dragging)
        {
            var delta = position - dragOrigin;
            if (Math.Abs(delta.X) < dragThreshold && Math.Abs(delta.Y) < dragThreshold)
            {
                return;
            }

            dragging = true;
            e.Pointer.Capture(this);
        }

        dropInsertionIndex = ComputeInsertionIndex(position.X);
        ShowIndicator(shell, position.X);
        e.Handled = true;
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (dragDocument is null)
        {
            return;
        }

        if (dragging && DataContext is ShellViewModel shell)
        {
            var position = e.GetPosition(this);
            if (IsInsideTabStrip(position))
            {
                shell.Documents.MoveToInsertion(dragSourceIndex, dropInsertionIndex);
                if (dragDocument is not null)
                {
                    shell.Documents.ActiveDocument = dragDocument;
                }
            }

            e.Handled = true;
        }

        FinishDrag(e.Pointer);
    }

    private void OnPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e) => FinishDrag(e.Pointer);

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (dragging && e.Key == Key.Escape)
        {
            e.Handled = true;
            CancelDrag(null);
        }
    }

    private void OnTopLevelKeyDown(object? sender, KeyEventArgs e)
    {
        if (dragging && e.Key == Key.Escape)
        {
            e.Handled = true;
            CancelDrag(null);
        }
    }

    private void CancelDrag(IPointer? pointer)
    {
        if (dragging)
        {
            dropInsertionIndex = dragSourceIndex;
        }

        FinishDrag(pointer);
    }

    private void FinishDrag(IPointer? pointer)
    {
        var wasDragging = dragging;
        dragging = false;
        dragDocument = null;
        dragSourceIndex = -1;
        dropInsertionIndex = 0;
        TabDropIndicator.IsVisible = false;
        if (wasDragging)
        {
            pointer?.Capture(null);
        }
    }

    private bool IsInsideTabStrip(Point position)
    {
        var tabControl = this.GetVisualDescendants().OfType<TabControl>().FirstOrDefault();
        var presenter = tabControl?.GetVisualDescendants().OfType<ItemsPresenter>()
            .FirstOrDefault(candidate => candidate.Name == "PART_ItemsPresenter");
        if (presenter is null)
        {
            return false;
        }

        var origin = presenter.TranslatePoint(new Point(0, 0), this);
        return origin is not null
            && new Rect(origin.Value, presenter.Bounds.Size).Contains(position);
    }

    private int ComputeInsertionIndex(double pointerX)
    {
        var tabs = RealizedTabs();
        for (var index = 0; index < tabs.Count; index++)
        {
            var tab = tabs[index];
            var center = TranslateX(tab) + (tab.Bounds.Width / 2d);
            if (pointerX < center)
            {
                return index;
            }
        }

        return tabs.Count;
    }

    private void ShowIndicator(ShellViewModel shell, double pointerX)
    {
        var tabs = RealizedTabs();
        if (tabs.Count == 0 || shell.Documents.Documents.Count == 0)
        {
            TabDropIndicator.IsVisible = false;
            return;
        }

        var insertion = Math.Clamp(ComputeInsertionIndex(pointerX), 0, tabs.Count);
        var x = insertion <= 0
            ? TranslateX(tabs[0])
            : insertion >= tabs.Count
                ? TranslateX(tabs[^1]) + tabs[^1].Bounds.Width
                : TranslateX(tabs[insertion]);
        Canvas.SetLeft(TabDropIndicator, Math.Max(0d, x - 1d));
        Canvas.SetTop(TabDropIndicator, TranslateY(tabs[0]));
        TabDropIndicator.Height = tabs[0].Bounds.Height;
        TabDropIndicator.IsVisible = true;
    }

    private List<TabItem> RealizedTabs()
    {
        var tabControl = this.GetVisualDescendants().OfType<TabControl>().FirstOrDefault();
        return tabControl is null
            ? []
            : tabControl.GetVisualDescendants().OfType<TabItem>().OrderBy(TranslateX).ToList();
    }

    private double TranslateX(TabItem tab) => tab.TranslatePoint(new Point(0, 0), this)?.X ?? 0d;

    private double TranslateY(TabItem tab) => tab.TranslatePoint(new Point(0, 0), this)?.Y ?? 0d;
}
