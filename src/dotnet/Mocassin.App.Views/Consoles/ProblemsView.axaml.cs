// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Mocassin.App.ViewModels.Diagnostics;

namespace Mocassin.App.Views.Consoles;

/// <summary>
/// Problems channel view with filters, sorting, navigation, and help links.
/// </summary>
internal sealed partial class ProblemsView : UserControl
{
    /// <summary>
    /// Initializes the view.
    /// </summary>
    public ProblemsView()
    {
        InitializeComponent();
        // The realized row content is inset by the ListBoxItem padding on the left and the item padding plus
        // scroll gutter on the right; match those tokens on the header so header and row cells share one grid.
        var itemPadding = ResolveThickness("Mocassin.ItemPadding", new Thickness(2, 1));
        var gutter = ResolveThickness("Mocassin.ScrollGutterRight", new Thickness(0, 0, 20, 0));
        HeaderContent.Margin = new Thickness(
            itemPadding.Left,
            0,
            itemPadding.Right + gutter.Right,
            0);
        Entries.AddHandler(KeyDownEvent, OnItemsKeyDown, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    /// <summary>Gets the realized header grid, used by the headless alignment tests.</summary>
    internal Grid Header => HeaderContent;

    /// <summary>Gets the realized diagnostic row list, used by the headless alignment tests.</summary>
    internal ListBox EntriesList => Entries;

    private static Thickness ResolveThickness(string key, Thickness fallback)
    {
        if (Application.Current is { } application
            && application.Resources.TryGetResource(key, null, out var value)
            && value is Thickness thickness)
        {
            return thickness;
        }

        return fallback;
    }

    private void OnItemsDoubleTapped(object? sender, TappedEventArgs e) => NavigateSelected(sender);

    private void OnItemsKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        e.Handled = true;
        NavigateSelected(sender);
    }

    private static void NavigateSelected(object? sender)
    {
        if (sender is ListBox { SelectedItem: DiagnosticItemViewModel item })
        {
            item.NavigateCommand.Execute(null);
        }
    }
}
