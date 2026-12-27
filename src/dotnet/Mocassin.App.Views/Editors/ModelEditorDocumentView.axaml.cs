// SPDX-License-Identifier: MIT

using System.ComponentModel;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Mocassin.App.ViewModels.Editors;

namespace Mocassin.App.Views.Editors;

/// <summary>
/// The master-detail model-editor document view: the table selects, the splitter resizes, and the detail pane
/// edits. <c>Enter</c> applies the focused field/form, <c>Escape</c> reverts it, <c>Ctrl+N</c> adds a new object,
/// <c>Delete</c> asks for confirmation before removing, and <c>Ctrl+D</c> duplicates.
/// </summary>
internal sealed partial class ModelEditorDocumentView : UserControl
{
    private const double masterMinimumHeight = 180d;
    private const double auxiliaryMinimumHeight = 140d;

    private ModelEditorDocumentViewModel? viewModel;
    private ScrollViewer? auxiliaryScrollViewer;
    private readonly List<Button> actionButtons = [];
    private Button? addButton;

    /// <summary>
    /// Initializes the document view.
    /// </summary>
    public ModelEditorDocumentView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => AttachModel();
        TableSurface.DetailPane = DetailHost;
        TableSurface.TabToDetailRequested += (_, _) =>
        {
            var pending = viewModel?.Editor.ConsumePendingFocus();
            if (pending is not null)
            {
                TableSurface.FocusDetailField(pending);
            }
            else
            {
                TableSurface.FocusDetailFirstField();
            }
        };
        EditorSplitter.AddHandler(PointerReleasedEvent, OnSplitterReleased, RoutingStrategies.Bubble);
        AddHandler(KeyDownEvent, OnEditorKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
        EditorKeyGestures.ApplyOnEnter(DetailHost, () => viewModel?.Editor.Detail?.ApplyCommand);
        TableCardBorder.SizeChanged += (_, _) => UpdateListHeight();
        TableActionRow.SizeChanged += (_, _) => UpdateListHeight();
        TableSurface.SizeChanged += (_, _) => UpdateListHeight();
        TableActionRow.AddHandler(KeyDownEvent, OnActionRowKeyDown, RoutingStrategies.Bubble, handledEventsToo: true);
        AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            UpdateListHeight();
            FocusInitial();
        });
    }

    /// <summary>
    /// Gets the table surface, used by the headless tests.
    /// </summary>
    internal ModelTableSurface Table => TableSurface;

    /// <summary>
    /// Gets the detail host, used by the headless tests.
    /// </summary>
    internal ContentControl Detail => DetailHost;

    /// <summary>
    /// Gets the vertical stack of top content cards, used by the headless card tests.
    /// </summary>
    internal StackPanel TopCards => TopCardStack;

    /// <summary>
    /// Gets the toolbar card, used by the headless card tests.
    /// </summary>
    internal Border ToolbarCard => EditorToolbarCard;

    /// <summary>
    /// Gets the selection card, used by the headless card tests.
    /// </summary>
    internal Border TableCard => TableCardBorder;

    /// <summary>
    /// Gets the detail card, used by the headless card tests.
    /// </summary>
    internal Border DetailCard => DetailCardBorder;

    /// <summary>
    /// Gets the shared action row inside the selection card, used by the headless tests.
    /// </summary>
    internal StackPanel ActionRow => TableActionRow;

    /// <summary>
    /// Gets the realized visible action buttons in order, used by the headless tests.
    /// </summary>
    internal IReadOnlyList<Button> ActionButtons => actionButtons;

    /// <summary>
    /// Gets the Add action button, used by the headless tests.
    /// </summary>
    internal Button Add => addButton
        ?? throw new InvalidOperationException("The editor action row has not been built.");

    /// <summary>
    /// Gets the resizable master-detail grid, used by the headless splitter test.
    /// </summary>
    internal Grid MasterDetail => MasterDetailGrid;

    /// <summary>
    /// Gets the editor splitter, used by the headless accessibility test.
    /// </summary>
    internal GridSplitter Splitter => EditorSplitter;

    /// <summary>
    /// Gets the editor root grid, used by the headless doping-layout test.
    /// </summary>
    internal Grid EditorRootGrid => EditorRoot;

    /// <summary>
    /// Gets the horizontal splitter between the master-detail surface and a bottom auxiliary panel, used by the
    /// headless doping-layout test.
    /// </summary>
    internal GridSplitter AuxiliarySplitterControl => AuxiliarySplitter;

    /// <summary>
    /// Gets the host of a bottom auxiliary panel, used by the headless doping-layout test.
    /// </summary>
    internal Grid AuxiliaryHost => AuxiliaryBottomHost;

    /// <summary>
    /// Gets the auxiliary card, used by the headless doping-layout test.
    /// </summary>
    internal Border AuxiliaryCardBorder => AuxiliaryCard;

    /// <summary>
    /// Commits the current splitter ratio to the shell-owned layout state. The pointer-release handler calls it; the
    /// headless test calls it after realizing a layout so the drag commit path is exercised without a real pointer.
    /// </summary>
    internal void CommitSplitterFraction()
    {
        if (viewModel is null)
        {
            return;
        }

        var tableWidth = MasterDetailGrid.ColumnDefinitions[0].ActualWidth;
        var detailWidth = MasterDetailGrid.ColumnDefinitions[2].ActualWidth;
        var total = tableWidth + detailWidth;
        if (total > 0d && double.IsFinite(total))
        {
            viewModel.Editor.PaneLayout.EditorFraction = tableWidth / total;
        }
    }

    private void AttachModel()
    {
        if (viewModel is not null)
        {
            viewModel.Editor.PropertyChanged -= OnEditorPropertyChanged;
        }

        viewModel = DataContext as ModelEditorDocumentViewModel;
        if (viewModel is not null)
        {
            viewModel.Editor.PropertyChanged += OnEditorPropertyChanged;
        }

        TableSurface.DetailPane = DetailHost;
        RebuildActionRow();
        ApplyAuxiliaryPlacement();
        ApplyEditorFraction();
        ApplyPendingFocus();
    }

    private void RebuildActionRow()
    {
        TableActionRow.Children.Clear();
        actionButtons.Clear();
        addButton = null;
        if (viewModel is not null)
        {
            foreach (var action in viewModel.Editor.ListActions)
            {
                var button = ListActionRow.CreateButton(action);
                actionButtons.Add(button);
                TableActionRow.Children.Add(button);
                if (action.Id == "add")
                {
                    addButton = button;
                }
            }
        }

        TableSurface.NextTabTargets = actionButtons;
        UpdateListHeight();
    }

    private void UpdateListHeight()
    {
        if (viewModel is null)
        {
            return;
        }

        var innerHeight = TableCardBorder.Bounds.Height
            - TableCardBorder.BorderThickness.Top
            - TableCardBorder.BorderThickness.Bottom
            - TableCardBorder.Padding.Top
            - TableCardBorder.Padding.Bottom;
        var actionSpacing = TableCardBorder.Child is Grid grid ? grid.RowSpacing : 0d;
        var chrome = TableSurface.Header.Bounds.Height
            + TableSurface.Search.Bounds.Height
            + (TableSurface.RowSpacing * 2d)
            + TableActionRow.Bounds.Height
            + actionSpacing;
        var available = innerHeight - chrome;
        TableSurface.SetMaximumListHeight(available > 0d ? available : 0d);
    }

    private void OnEditorPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        switch (args.PropertyName)
        {
            case nameof(ModelEditorViewModel.EditorFraction):
                ApplyEditorFraction();
                break;
            case nameof(ModelEditorViewModel.IsReadOnly):
                ApplyEditorFraction();
                break;
            case nameof(ModelEditorViewModel.Detail):
                ApplyPendingFocus();
                break;
            case nameof(ModelEditorViewModel.AuxiliaryPanel):
                ApplyAuxiliaryVisibility();
                break;
        }
    }

    private void OnEditorKeyDown(object? sender, KeyEventArgs args)
    {
        if (viewModel is null || args.Handled)
        {
            return;
        }

        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control;
        var source = args.Source as Control ?? focused;
        if (NestedEditorScope.IsWithin(source) || NestedEditorScope.IsWithin(focused))
        {
            return;
        }

        if (args.Key == Key.Escape && viewModel.Editor.Detail is not null)
        {
            args.Handled = true;
            viewModel.Editor.Detail.RevertCommand.Execute(null);
            return;
        }

        if (focused is TextBox)
        {
            return;
        }

        if (args.Key == Key.Delete && viewModel.Editor.RemoveCommand.CanExecute(null))
        {
            args.Handled = true;
            viewModel.Editor.RequestRemove();
            return;
        }

        if (args.Key == Key.N
            && args.KeyModifiers == KeyModifiers.Control
            && focused is not ComboBox { IsDropDownOpen: true }
            && viewModel.Editor.AddCommand.CanExecute(null))
        {
            args.Handled = true;
            viewModel.Editor.AddCommand.Execute(null);
            return;
        }

        if (args.Key == Key.D
            && (args.KeyModifiers & KeyModifiers.Control) != 0
            && viewModel.Editor.DuplicateCommand.CanExecute(null))
        {
            args.Handled = true;
            viewModel.Editor.DuplicateCommand.Execute(null);
        }
    }

    private void OnActionRowKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key != Key.Tab
            || (args.KeyModifiers & (KeyModifiers.Shift | KeyModifiers.Control)) != 0)
        {
            return;
        }

        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control;
        var index = focused is Button button ? actionButtons.IndexOf(button) : -1;
        if (index < 0)
        {
            return;
        }

        for (var next = index + 1; next < actionButtons.Count; next++)
        {
            var candidate = actionButtons[next];
            if (candidate.Focusable && candidate.IsEffectivelyEnabled && candidate.IsEffectivelyVisible)
            {
                candidate.Focus();
                args.Handled = true;
                return;
            }
        }

        if (TableSurface.FocusDetailFirstField())
        {
            args.Handled = true;
        }
    }

    private void OnSplitterReleased(object? sender, PointerReleasedEventArgs args) => CommitSplitterFraction();

    /// <summary>
    /// Applies the editor's auxiliary placement. The default keeps the auxiliary card in the top auto-sized stack;
    /// the bottom placement moves it into a star-sized region below the master-detail surface and shows the
    /// horizontal splitter. Reparenting the same card preserves its bindings and view state. The bottom placement
    /// owns the scroll wrapper and the row minima, so top-placement editors keep their previous surface unchanged.
    /// </summary>
    private void ApplyAuxiliaryPlacement()
    {
        var bottom = viewModel?.Editor.AuxiliaryPlacement == ModelEditorAuxiliaryPlacement.Bottom;
        if (AuxiliaryCard.Parent is Panel parent)
        {
            parent.Children.Remove(AuxiliaryCard);
        }

        if (bottom)
        {
            AuxiliaryBottomHost.Children.Add(AuxiliaryCard);
            var rows = new RowDefinitions("Auto,*,Auto,*");
            rows[1].MinHeight = masterMinimumHeight;
            rows[3].MinHeight = auxiliaryMinimumHeight;
            EditorRoot.RowDefinitions = rows;
        }
        else
        {
            TopCardStack.Children.Add(AuxiliaryCard);
            EditorRoot.RowDefinitions = new RowDefinitions("Auto,*");
        }

        ApplyAuxiliaryScroll(bottom);
        ApplyAuxiliaryVisibility();
    }

    /// <summary>
    /// Wraps the auxiliary content in the gutter-bearing ScrollViewer for the bottom placement only. The default
    /// top placement keeps the original direct content host, so no other editor gains a scroll surface.
    /// </summary>
    /// <param name="bottom">Whether the editor uses the bottom auxiliary region.</param>
    private void ApplyAuxiliaryScroll(bool bottom)
    {
        if (bottom)
        {
            if (auxiliaryScrollViewer is null)
            {
                auxiliaryScrollViewer = new ScrollViewer
                {
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                };
                auxiliaryScrollViewer.Classes.Add("scroll-gutter-right");
                AutomationProperties.SetName(auxiliaryScrollViewer, "Editor auxiliary panel");
            }

            if (!ReferenceEquals(AuxiliaryCard.Child, auxiliaryScrollViewer))
            {
                AuxiliaryCard.Child = null;
                auxiliaryScrollViewer.Content = AuxiliaryContent;
                AuxiliaryCard.Child = auxiliaryScrollViewer;
            }
        }
        else if (auxiliaryScrollViewer is { } scroll
            && ReferenceEquals(AuxiliaryCard.Child, scroll))
        {
            scroll.Content = null;
            AuxiliaryCard.Child = AuxiliaryContent;
        }
    }

    /// <summary>
    /// Shows the horizontal splitter and the bottom auxiliary row only when the bottom placement has an auxiliary
    /// panel. A hidden auxiliary panel collapses both rows so the master-detail surface keeps the full height.
    /// </summary>
    private void ApplyAuxiliaryVisibility()
    {
        var bottom = viewModel?.Editor.AuxiliaryPlacement == ModelEditorAuxiliaryPlacement.Bottom;
        var visible = bottom && viewModel?.Editor.AuxiliaryPanel is not null;
        AuxiliarySplitter.IsVisible = visible;
        AuxiliaryBottomHost.IsVisible = visible;
        if (bottom && EditorRoot.RowDefinitions.Count >= 4)
        {
            EditorRoot.RowDefinitions[2].Height = visible ? GridLength.Auto : new GridLength(0d);
            EditorRoot.RowDefinitions[3].Height = visible
                ? new GridLength(1d, GridUnitType.Star)
                : new GridLength(0d);
            EditorRoot.RowDefinitions[3].MinHeight = visible ? auxiliaryMinimumHeight : 0d;
        }
    }

    private void ApplyEditorFraction()
    {
        var fraction = viewModel?.Editor.EditorFraction ?? 0.42d;
        MasterDetailGrid.ColumnDefinitions[0].Width = new GridLength(fraction, GridUnitType.Star);
        MasterDetailGrid.ColumnDefinitions[2].Width = new GridLength(1d - fraction, GridUnitType.Star);
    }

    private void ApplyPendingFocus()
    {
        if (viewModel is null)
        {
            return;
        }

        var pending = viewModel.Editor.PendingFocus;
        Dispatcher.UIThread.Post(
            () =>
            {
                if (!string.IsNullOrWhiteSpace(pending) && TableSurface.FocusDetailField(pending))
                {
                    viewModel.Editor.ConsumePendingFocus();
                }
            });
    }

    private void FocusInitial()
    {
        if (viewModel?.Editor.PendingFocus is { Length: > 0 } pending
            && TableSurface.FocusDetailField(pending))
        {
            viewModel.Editor.ConsumePendingFocus();
            return;
        }

        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control;
        if (focused is not null && focused.GetVisualAncestors().Contains(DetailHost))
        {
            return;
        }

        TableSurface.Rows.Focus();
    }
}
