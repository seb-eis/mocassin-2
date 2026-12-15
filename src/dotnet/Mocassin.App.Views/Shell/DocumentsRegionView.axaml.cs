// SPDX-License-Identifier: MIT

using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Mocassin.App.ViewModels.Documents;
using Mocassin.App.ViewModels.Shell;

namespace Mocassin.App.Views.Shell;

/// <summary>
/// Document tab region with middle-click close, pointer-driven internal tab reordering, and horizontal tab
/// strip overflow controls.
/// </summary>
internal sealed partial class DocumentsRegionView : UserControl
{
    private const double dragThreshold = 4d;
    private const double scrollEdge = 24d;
    private const double dragAutoScrollStep = 24d;
    private const double scrollEpsilon = 0.5d;

    private DocumentViewModel? dragDocument;
    private int dragSourceIndex = -1;
    private Point dragOrigin;
    private bool dragging;
    private int dropInsertionIndex;
    private TopLevel? attachedTopLevel;
    private TabControl? documentTabs;
    private ScrollViewer? tabStripScrollViewer;
    private StackPanel? tabScrollButtons;
    private Button? tabScrollLeftButton;
    private Button? tabScrollRightButton;
    private DocumentCollectionViewModel? subscribedDocuments;
    private bool pendingEnsureSelectedVisible;

    /// <summary>Initializes the view.</summary>
    public DocumentsRegionView()
    {
        InitializeComponent();
        documentTabs = this.FindControl<TabControl>("DocumentTabs");
        if (documentTabs is not null)
        {
            documentTabs.TemplateApplied += OnTabTemplateApplied;
            documentTabs.SelectionChanged += OnTabSelectionChanged;
            documentTabs.LayoutUpdated += OnTabLayoutUpdated;
        }

        DataContextChanged += OnDataContextChanged;
        AddHandler(PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, OnPointerMoved, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, OnPointerReleased, RoutingStrategies.Tunnel);
        AddHandler(PointerCaptureLostEvent, OnPointerCaptureLost, RoutingStrategies.Direct);
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
        AttachedToVisualTree += OnAttachedToVisualTree;
        DetachedFromVisualTree += OnDetachedFromVisualTree;
        SubscribeDocuments();
    }

    /// <summary>Gets a value indicating whether a tab drag is active.</summary>
    internal bool IsDragging => dragging;

    /// <summary>Gets the current insertion slot.</summary>
    internal int DropInsertionIndex => dropInsertionIndex;

    private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        attachedTopLevel = TopLevel.GetTopLevel(this);
        attachedTopLevel?.AddHandler(KeyDownEvent, OnTopLevelKeyDown, RoutingStrategies.Tunnel);
        if (documentTabs is not null && tabStripScrollViewer is null)
        {
            documentTabs.ApplyTemplate();
            if (tabStripScrollViewer is null)
            {
                FindTabStripParts();
            }
        }

        SubscribeDocuments();
        pendingEnsureSelectedVisible = true;
        UpdateScrollControls();
    }

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        attachedTopLevel?.RemoveHandler(KeyDownEvent, OnTopLevelKeyDown);
        attachedTopLevel = null;
        UnwireTabStripParts();
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        SubscribeDocuments();
        pendingEnsureSelectedVisible = true;
    }

    private void SubscribeDocuments()
    {
        var documents = (DataContext as ShellViewModel)?.Documents;
        if (ReferenceEquals(documents, subscribedDocuments))
        {
            return;
        }

        if (subscribedDocuments is not null)
        {
            subscribedDocuments.ActiveDocumentChanged -= OnActiveDocumentChanged;
            subscribedDocuments.Documents.CollectionChanged -= OnDocumentsCollectionChanged;
        }

        subscribedDocuments = documents;
        if (documents is not null)
        {
            documents.ActiveDocumentChanged += OnActiveDocumentChanged;
            documents.Documents.CollectionChanged += OnDocumentsCollectionChanged;
        }
    }

    private void OnTabTemplateApplied(object? sender, TemplateAppliedEventArgs e)
    {
        UnwireTabStripParts();
        tabStripScrollViewer = e.NameScope.Find<ScrollViewer>("TabStripScrollViewer");
        tabScrollButtons = e.NameScope.Find<StackPanel>("TabScrollButtons");
        tabScrollLeftButton = e.NameScope.Find<Button>("TabScrollLeftButton");
        tabScrollRightButton = e.NameScope.Find<Button>("TabScrollRightButton");
        WireTabStripParts();
        pendingEnsureSelectedVisible = true;
        UpdateScrollControls();
    }

    private void FindTabStripParts()
    {
        if (documentTabs is null)
        {
            return;
        }

        tabStripScrollViewer ??= documentTabs.GetVisualDescendants()
            .OfType<ScrollViewer>()
            .FirstOrDefault(scroll => scroll.Name == "TabStripScrollViewer");
        tabScrollButtons ??= documentTabs.GetVisualDescendants()
            .OfType<StackPanel>()
            .FirstOrDefault(panel => panel.Name == "TabScrollButtons");
        tabScrollLeftButton ??= documentTabs.GetVisualDescendants()
            .OfType<Button>()
            .FirstOrDefault(button => button.Name == "TabScrollLeftButton");
        tabScrollRightButton ??= documentTabs.GetVisualDescendants()
            .OfType<Button>()
            .FirstOrDefault(button => button.Name == "TabScrollRightButton");
        WireTabStripParts();
    }

    private void WireTabStripParts()
    {
        if (tabStripScrollViewer is not null)
        {
            tabStripScrollViewer.ScrollChanged += OnTabStripScrollChanged;
            tabStripScrollViewer.SizeChanged += OnTabStripSizeChanged;
        }

        if (tabScrollLeftButton is not null)
        {
            tabScrollLeftButton.Click += OnScrollLeftClick;
        }

        if (tabScrollRightButton is not null)
        {
            tabScrollRightButton.Click += OnScrollRightClick;
        }
    }

    private void UnwireTabStripParts()
    {
        if (tabStripScrollViewer is not null)
        {
            tabStripScrollViewer.ScrollChanged -= OnTabStripScrollChanged;
            tabStripScrollViewer.SizeChanged -= OnTabStripSizeChanged;
        }

        if (tabScrollLeftButton is not null)
        {
            tabScrollLeftButton.Click -= OnScrollLeftClick;
        }

        if (tabScrollRightButton is not null)
        {
            tabScrollRightButton.Click -= OnScrollRightClick;
        }

        tabStripScrollViewer = null;
        tabScrollButtons = null;
        tabScrollLeftButton = null;
        tabScrollRightButton = null;
    }

    private void OnActiveDocumentChanged(object? sender, DocumentViewModel? document)
    {
        pendingEnsureSelectedVisible = true;
        if (EnsureSelectedTabVisible())
        {
            pendingEnsureSelectedVisible = false;
        }

        UpdateScrollControls();
    }

    private void OnDocumentsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        pendingEnsureSelectedVisible = true;
        UpdateScrollControls();
    }

    private void OnTabSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        pendingEnsureSelectedVisible = true;
        var selectedTab = documentTabs is { SelectedIndex: >= 0 } tabs
            ? tabs.ContainerFromIndex(tabs.SelectedIndex) as TabItem
            : null;
        if (EnsureSelectedTabVisible(selectedTab))
        {
            pendingEnsureSelectedVisible = false;
        }

        UpdateScrollControls();
    }

    private void OnTabLayoutUpdated(object? sender, EventArgs e)
    {
        if (pendingEnsureSelectedVisible && EnsureSelectedTabVisible())
        {
            pendingEnsureSelectedVisible = false;
        }

        UpdateScrollControls();
    }

    private void OnTabStripScrollChanged(object? sender, ScrollChangedEventArgs e) => UpdateScrollControls();

    private void OnTabStripSizeChanged(object? sender, SizeChangedEventArgs e) => UpdateScrollControls();

    private void OnScrollLeftClick(object? sender, RoutedEventArgs e) => ScrollTabs(-1d);

    private void OnScrollRightClick(object? sender, RoutedEventArgs e) => ScrollTabs(1d);

    private void ScrollTabs(double direction)
    {
        if (tabStripScrollViewer is null)
        {
            return;
        }

        var viewportWidth = GetViewportWidth();
        var maxOffset = Math.Max(0d, tabStripScrollViewer.Extent.Width - viewportWidth);
        var step = ScrollStep(viewportWidth);
        var current = tabStripScrollViewer.Offset.X;
        var target = direction < 0d
            ? Math.Max(0d, current - step)
            : Math.Min(maxOffset, current + step);
        if (Math.Abs(target - current) <= 0.01d)
        {
            return;
        }

        tabStripScrollViewer.Offset = new Vector(target, 0d);
        UpdateScrollControls();
    }

    private double ScrollStep(double viewportWidth)
    {
        var tabs = RealizedTabs();
        var width = tabs.Count > 0 ? tabs[0].Bounds.Width : 120d;
        if (width <= 0d)
        {
            width = 120d;
        }

        return Math.Clamp(width, 64d, Math.Max(64d, viewportWidth));
    }

    private void UpdateScrollControls()
    {
        if (tabStripScrollViewer is null)
        {
            return;
        }

        var viewportWidth = GetViewportWidth();
        var maxOffset = Math.Max(0d, tabStripScrollViewer.Extent.Width - viewportWidth);
        var hasOverflow = maxOffset > scrollEpsilon;
        if (tabScrollButtons is not null)
        {
            tabScrollButtons.IsVisible = hasOverflow;
        }

        if (tabScrollLeftButton is not null)
        {
            tabScrollLeftButton.IsEnabled = hasOverflow && tabStripScrollViewer.Offset.X > scrollEpsilon;
        }

        if (tabScrollRightButton is not null)
        {
            tabScrollRightButton.IsEnabled =
                hasOverflow && tabStripScrollViewer.Offset.X < maxOffset - scrollEpsilon;
        }
    }

    private double GetViewportWidth()
    {
        if (tabStripScrollViewer is null)
        {
            return 0d;
        }

        var width = tabStripScrollViewer.Viewport.Width;
        return width > 0d ? width : tabStripScrollViewer.Bounds.Width;
    }

    private bool EnsureSelectedTabVisible(TabItem? preferred = null)
    {
        if (documentTabs is null || tabStripScrollViewer is null)
        {
            return false;
        }

        if (documentTabs.ItemCount == 0)
        {
            return true;
        }

        var tab = preferred is { Bounds.Width: > 0d } ? preferred : SelectedTab();
        if (tab is null || tab.Bounds.Width <= 0d)
        {
            return false;
        }

        var viewportWidth = GetViewportWidth();
        var viewportOrigin = tabStripScrollViewer.TranslatePoint(new Point(0d, 0d), this)?.X;
        if (viewportWidth <= 0d || viewportOrigin is null)
        {
            return false;
        }

        var offset = tabStripScrollViewer.Offset.X;
        var left = ContentX(tab, viewportOrigin.Value, offset);
        var right = left + tab.Bounds.Width;
        var maxOffset = Math.Max(0d, tabStripScrollViewer.Extent.Width - viewportWidth);
        var target = offset;
        if (left < offset - scrollEpsilon)
        {
            target = left;
        }
        else if (right > offset + viewportWidth + scrollEpsilon)
        {
            target = right - viewportWidth;
        }

        target = Math.Clamp(target, 0d, maxOffset);
        if (Math.Abs(target - offset) > 0.01d)
        {
            tabStripScrollViewer.Offset = new Vector(target, 0d);
            UpdateScrollControls();
        }

        return true;
    }

    private TabItem? SelectedTab()
    {
        if (documentTabs is null)
        {
            return null;
        }

        if (subscribedDocuments?.ActiveDocument is { } active)
        {
            var index = subscribedDocuments.Documents.IndexOf(active);
            if (index >= 0)
            {
                return documentTabs.ContainerFromIndex(index) as TabItem;
            }
        }

        return documentTabs.SelectedIndex >= 0
            ? documentTabs.ContainerFromIndex(documentTabs.SelectedIndex) as TabItem
            : null;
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

        AutoScrollDuringDrag(position);
        if (IsInsideTabStrip(position))
        {
            dropInsertionIndex = ComputeInsertionIndex(position.X);
            ShowIndicator(shell, dropInsertionIndex);
        }
        else
        {
            TabDropIndicator.IsVisible = false;
        }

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
                dropInsertionIndex = ComputeInsertionIndex(position.X);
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
        if (tabStripScrollViewer is null)
        {
            return false;
        }

        var origin = tabStripScrollViewer.TranslatePoint(new Point(0d, 0d), this);
        return origin is not null
            && new Rect(origin.Value, tabStripScrollViewer.Bounds.Size).Contains(position);
    }

    private int ComputeInsertionIndex(double pointerX)
    {
        var tabs = RealizedTabs();
        if (tabs.Count == 0 || tabStripScrollViewer is null)
        {
            return 0;
        }

        var viewportOrigin = tabStripScrollViewer.TranslatePoint(new Point(0d, 0d), this)?.X ?? 0d;
        var offset = tabStripScrollViewer.Offset.X;
        var pointerContentX = pointerX - viewportOrigin + offset;
        for (var index = 0; index < tabs.Count; index++)
        {
            var tab = tabs[index];
            var left = ContentX(tab, viewportOrigin, offset);
            var center = left + (tab.Bounds.Width / 2d);
            if (pointerContentX < center)
            {
                return index;
            }
        }

        return tabs.Count;
    }

    private void ShowIndicator(ShellViewModel shell, int insertion)
    {
        var tabs = RealizedTabs();
        if (tabs.Count == 0 || shell.Documents.Documents.Count == 0 || tabStripScrollViewer is null)
        {
            TabDropIndicator.IsVisible = false;
            return;
        }

        var slot = Math.Clamp(insertion, 0, tabs.Count);
        var viewportOrigin = tabStripScrollViewer.TranslatePoint(new Point(0d, 0d), this);
        if (viewportOrigin is null)
        {
            TabDropIndicator.IsVisible = false;
            return;
        }

        var offset = tabStripScrollViewer.Offset.X;
        var contentX = slot <= 0
            ? ContentX(tabs[0], viewportOrigin.Value.X, offset)
            : slot >= tabs.Count
                ? ContentX(tabs[^1], viewportOrigin.Value.X, offset) + tabs[^1].Bounds.Width
                : ContentX(tabs[slot], viewportOrigin.Value.X, offset);
        var viewportRight = viewportOrigin.Value.X + tabStripScrollViewer.Bounds.Width;
        var x = viewportOrigin.Value.X + contentX - offset;
        Canvas.SetLeft(
            TabDropIndicator,
            Math.Clamp(
                x - 1d,
                viewportOrigin.Value.X,
                Math.Max(viewportOrigin.Value.X, viewportRight - TabDropIndicator.Width)));
        Canvas.SetTop(TabDropIndicator, TranslateY(tabs[0]));
        TabDropIndicator.Height = tabs[0].Bounds.Height;
        TabDropIndicator.IsVisible = true;
    }

    private void AutoScrollDuringDrag(Point position)
    {
        if (tabStripScrollViewer is null)
        {
            return;
        }

        var origin = tabStripScrollViewer.TranslatePoint(new Point(0d, 0d), this);
        if (origin is null)
        {
            return;
        }

        var viewport = new Rect(origin.Value, tabStripScrollViewer.Bounds.Size);
        if (position.Y < viewport.Y - scrollEpsilon || position.Y > viewport.Bottom + scrollEpsilon)
        {
            return;
        }

        var delta = position.X < viewport.X + scrollEdge
            ? -dragAutoScrollStep
            : position.X > viewport.Right - scrollEdge
                ? dragAutoScrollStep
                : 0d;
        if (delta == 0d)
        {
            return;
        }

        var viewportWidth = GetViewportWidth();
        var maxOffset = Math.Max(0d, tabStripScrollViewer.Extent.Width - viewportWidth);
        var current = tabStripScrollViewer.Offset.X;
        var target = Math.Clamp(current + delta, 0d, maxOffset);
        if (Math.Abs(target - current) > 0.01d)
        {
            tabStripScrollViewer.Offset = new Vector(target, 0d);
            UpdateScrollControls();
        }
    }

    private double ContentX(TabItem tab, double viewportOrigin, double offset) =>
        TranslateX(tab) - viewportOrigin + offset;

    private List<TabItem> RealizedTabs()
    {
        var tabControl = documentTabs ?? this.GetVisualDescendants().OfType<TabControl>().FirstOrDefault();
        return tabControl is null
            ? []
            : tabControl.GetVisualDescendants().OfType<TabItem>().OrderBy(TranslateX).ToList();
    }

    private double TranslateX(TabItem tab) => tab.TranslatePoint(new Point(0d, 0d), this)?.X ?? 0d;

    private double TranslateY(TabItem tab) => tab.TranslatePoint(new Point(0d, 0d), this)?.Y ?? 0d;
}
