// SPDX-License-Identifier: MIT

using System.Runtime.CompilerServices;
using System.Windows.Input;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Mocassin.App.ViewModels.Editors;

namespace Mocassin.App.Views.Editors;

/// <summary>
/// Attached behavior that renders the shared list-action set as a right-click context menu for an editable ListBox.
/// </summary>
internal static class EditableListContextMenu
{
    private static readonly ConditionalWeakTable<ListBox, PointerState> pointerStates = [];

    public static readonly AttachedProperty<IReadOnlyList<EditableListAction>?> ActionsProperty =
        AvaloniaProperty.RegisterAttached<ListBox, IReadOnlyList<EditableListAction>?>(
            "Actions",
            typeof(EditableListContextMenu));

    /// <summary>Sets the ordered action list for a list.</summary>
    public static void SetActions(ListBox list, IReadOnlyList<EditableListAction>? value)
    {
        ArgumentNullException.ThrowIfNull(list);
        list.SetValue(ActionsProperty, value);
    }

    /// <summary>Gets the ordered action list for a list.</summary>
    public static IReadOnlyList<EditableListAction>? GetActions(ListBox list)
    {
        ArgumentNullException.ThrowIfNull(list);
        return list.GetValue(ActionsProperty);
    }

    static EditableListContextMenu()
    {
        ActionsProperty.Changed.AddClassHandler<ListBox>(OnActionsChanged);
    }

    private static void OnActionsChanged(ListBox list, AvaloniaPropertyChangedEventArgs args)
    {
        list.RemoveHandler(InputElement.ContextRequestedEvent, OnContextRequested);
        list.AddHandler(InputElement.ContextRequestedEvent, OnContextRequested);
        list.RemoveHandler(InputElement.PointerPressedEvent, OnPointerPressed);
        list.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private static void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not ListBox list || !e.GetCurrentPoint(list).Properties.IsRightButtonPressed)
        {
            return;
        }

        var item = FindContainer(e.Source as Visual) ?? FindContainerAtPoint(list, e.GetPosition(list));
        var state = pointerStates.GetOrCreateValue(list);
        state.Item = item;
        state.HasRowTarget = item?.DataContext is not null;
        if (item?.DataContext is not null)
        {
            SelectTargetRow(list, item);
        }
    }

    private static void OnContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not ListBox list || GetActions(list) is not { Count: > 0 } actions)
        {
            return;
        }

        var state = pointerStates.GetOrCreateValue(list);
        var item = state.HasRowTarget is not null
            ? state.Item
            : FindContainer(e.Source as Visual) ?? FindContainerAt(list, e);
        var hasRowTarget = state.HasRowTarget ?? (item?.DataContext is not null || list.SelectedItem is not null);
        if (state.HasRowTarget is not null && item?.DataContext is not null)
        {
            SelectTargetRow(list, item);
        }
        if (item?.DataContext is not null && state.HasRowTarget is null)
        {
            SelectTargetRow(list, item);
        }
        state.Item = null;
        state.HasRowTarget = null;

        var menu = new ContextMenu { Placement = PlacementMode.Pointer };
        foreach (var action in actions)
        {
            var itemMenu = new MenuItem
            {
                Header = action.Label,
                Command = new ListActionCommand(action.Command, hasRowTarget || !action.RequiresSelection),
            };
            if (!string.IsNullOrWhiteSpace(action.HelpText))
            {
                AutomationProperties.SetHelpText(itemMenu, action.HelpText);
            }

            menu.Items.Add(itemMenu);
        }

        AutomationProperties.SetName(menu, "Editable list actions");
        list.ContextMenu = menu;
        menu.Open(list);
        e.Handled = true;
    }

    private static ListBoxItem? FindContainerAt(ListBox list, ContextRequestedEventArgs e) =>
        e.TryGetPosition(list, out var point) ? FindContainerAtPoint(list, point) : null;

    private static ListBoxItem? FindContainerAtPoint(ListBox list, Point point)
    {
        foreach (var candidate in list.GetVisualDescendants().OfType<ListBoxItem>())
        {
            var origin = candidate.TranslatePoint(new Point(0, 0), list);
            if (origin is { } top && new Rect(top, candidate.Bounds.Size).Contains(point))
            {
                return candidate;
            }
        }

        return null;
    }

    private static ListBoxItem? FindContainer(Visual? source)
    {
        if (source is null)
        {
            return null;
        }

        return source as ListBoxItem ?? source.FindAncestorOfType<ListBoxItem>();
    }

    private static void SelectTargetRow(ListBox list, ListBoxItem item)
    {
        if (item.DataContext is null)
        {
            return;
        }

        if (list.SelectionMode == SelectionMode.Multiple)
        {
            var selected = list.SelectedItems;
            if (selected is not null && selected.Contains(item.DataContext))
            {
                return;
            }

            selected?.Clear();
            selected?.Add(item.DataContext);
            if (list.SelectedItem is null)
            {
                list.SelectedItem = item.DataContext;
            }

            return;
        }

        list.SelectedItem = item.DataContext;
    }

    private sealed class PointerState
    {
        public ListBoxItem? Item { get; set; }

        public bool? HasRowTarget { get; set; }
    }

    private sealed class ListActionCommand : ICommand
    {
        private readonly ICommand inner;
        private readonly bool allowed;

        public ListActionCommand(ICommand inner, bool allowed)
        {
            this.inner = inner;
            this.allowed = allowed;
        }

        public event EventHandler? CanExecuteChanged
        {
            add => inner.CanExecuteChanged += value;
            remove => inner.CanExecuteChanged -= value;
        }

        public bool CanExecute(object? parameter) => allowed && inner.CanExecute(parameter);

        public void Execute(object? parameter)
        {
            if (allowed && inner.CanExecute(parameter))
            {
                inner.Execute(parameter);
            }
        }
    }
}
