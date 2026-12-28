// SPDX-License-Identifier: MIT

using System.ComponentModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Mocassin.App.ViewModels.Viewer;
using Mocassin.App.Views.Theming;

namespace Mocassin.App.Views.Viewer;

/// <summary>
/// Reusable viewer surface for full-document and compact embedded modes.
/// </summary>
/// <remarks>
/// The control owns a render host, a status footer, and one input controller bound to the current
/// <see cref="ViewerInstanceViewModel"/> data context. It must be used on the Avalonia UI thread. Backend leases,
/// bitmaps, and input subscriptions are released when the control is detached from the visual tree.
/// </remarks>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "The visual tree owns the control lifetime; leases and bitmaps are released on detach.")]
internal sealed class ViewerControl : UserControl
{
    private readonly AvaloniaRenderHost host = new();
    private readonly TextBlock statusText = new();
    private readonly Border statusHost = new();
    private readonly ViewerInputController input;
    private ViewerInstanceViewModel? viewModel;

    /// <summary>
    /// Initializes the viewer control, its render host, status footer, automation metadata, and input controller.
    /// </summary>
    public ViewerControl()
    {
        Focusable = true;
        ClipToBounds = true;
        input = new ViewerInputController(this);
        statusText.TextWrapping = TextWrapping.Wrap;
        statusText.FontSize = 11;
        statusText.Margin = new Thickness(6, 3);
        statusHost.Child = statusText;
        statusHost.Background = ThemeResource.Brush(this, "Mocassin.CardBackground", Brushes.Transparent);
        statusHost.BorderBrush = ThemeResource.Brush(this, "Mocassin.BorderBrush", Brushes.Gray);
        statusHost.BorderThickness = new Thickness(0, 1, 0, 0);
        var grid = new Grid
        {
            RowDefinitions = new RowDefinitions("*,Auto"),
        };
        grid.Children.Add(host);
        Grid.SetRow(statusHost, 1);
        grid.Children.Add(statusHost);
        Content = grid;
        DataContextChanged += (_, _) => AttachModel();
        AutomationProperties.SetName(this, "3D viewer");
        AutomationProperties.SetHelpText(
            this,
            "Drag to orbit, right-drag to pan, wheel to zoom; arrows orbit, +/- zoom, R resets, F frames.");
        AttachedToVisualTree += (_, _) =>
        {
            AutomationProperties.SetName(this, AccessibleName());
            AutomationProperties.SetHelpText(this, viewModel?.AccessibleDescription ?? "3D viewer.");
        };
    }

    /// <summary>Gets the child render host for tests.</summary>
    internal AvaloniaRenderHost RenderHost => host;

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty)
        {
            host.RefreshVisibility(IsEffectivelyVisible);
        }
    }

    /// <summary>Gets the input controller.</summary>
    internal ViewerInputController InputController => input;

    private void AttachModel()
    {
        if (viewModel is not null)
        {
            viewModel.PropertyChanged -= OnViewModelChanged;
        }

        viewModel = DataContext as ViewerInstanceViewModel;
        if (viewModel is not null)
        {
            viewModel.PropertyChanged += OnViewModelChanged;
            input.Attach(viewModel);
        }

        UpdateStatus();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(ViewerInstanceViewModel.StatusText)
            or nameof(ViewerInstanceViewModel.HelpText)
            or nameof(ViewerInstanceViewModel.SummaryText)
            or nameof(ViewerInstanceViewModel.Request)
            or nameof(ViewerInstanceViewModel.RenderStatus)
            or nameof(ViewerInstanceViewModel.ShowRenderStats)
            or nameof(ViewerInstanceViewModel.RenderStatsText))
        {
            UpdateStatus();
        }
    }

    private void UpdateStatus()
    {
        if (viewModel is null)
        {
            statusText.Text = "No viewer instance.";
            return;
        }

        statusText.Text = (string.IsNullOrWhiteSpace(viewModel.StatusText)
            ? viewModel.RendererMode
            : viewModel.StatusText + " · " + viewModel.RendererMode)
            + (viewModel.ShowRenderStats && !string.IsNullOrWhiteSpace(viewModel.RenderStatsText)
                ? " · " + viewModel.RenderStatsText
                : string.Empty);
        AutomationProperties.SetName(this, AccessibleName());
        AutomationProperties.SetHelpText(this, viewModel.AccessibleDescription);
    }

    private string AccessibleName() => viewModel?.AccessibilityName ?? "3D viewer";
}
