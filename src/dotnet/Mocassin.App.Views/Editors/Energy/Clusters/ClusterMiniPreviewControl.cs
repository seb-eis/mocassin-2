// SPDX-License-Identifier: MIT

using System.ComponentModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Mocassin.App.ViewModels.Editors.Energy.Clusters;
using Mocassin.App.Views.Theming;

namespace Mocassin.App.Views.Editors.Energy.Clusters;

/// <summary>
/// The read-only 2D cluster mini preview. The numeric offset table is authoritative.
/// </summary>
internal sealed class ClusterMiniPreviewControl : Control
{
    private ClusterMiniPreviewViewModel? viewModel;

    /// <summary>
    /// Initializes the preview control.
    /// </summary>
    public ClusterMiniPreviewControl()
    {
        Focusable = false;
        IsHitTestVisible = false;
        DataContextChanged += (_, _) => AttachModel();
        ThemeResource.AttachRefresh(this, InvalidateVisual);
    }

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (viewModel is null || !viewModel.HasData)
        {
            return;
        }

        var scale = Math.Min(Bounds.Width, Bounds.Height) / 300d;
        if (!double.IsFinite(scale) || scale <= 0d)
        {
            return;
        }

        var border = FindBrush("Mocassin.BorderBrush", Brushes.Gray);
        var foreground = FindBrush("Mocassin.ForegroundMutedBrush", Brushes.Gray);
        var accent = FindBrush("Mocassin.AccentBrush", Brushes.SteelBlue);
        var error = FindBrush("Mocassin.ErrorForeground", Brushes.IndianRed);
        var borderThickness = ThemeResource.Thickness(this, "Mocassin.BorderThickness", new Thickness(1d)).Left;
        context.DrawRectangle(null, new Pen(border, borderThickness), new Rect(0, 0, Bounds.Width, Bounds.Height));
        foreach (var point in viewModel.Points)
        {
            var position = new Point(point.X * scale, point.Y * scale);
            var isCentre = point.Glyph == "●";
            var brush = point.HasWarning ? error : point.IsSelected ? accent : foreground;
            var radius = isCentre ? 6d : point.IsSelected ? 5d : 3.5d;
            context.DrawEllipse(brush, null, position, radius, radius);
        }
    }

    private void AttachModel()
    {
        if (viewModel is not null)
        {
            viewModel.PropertyChanged -= OnViewModelChanged;
        }

        viewModel = DataContext as ClusterMiniPreviewViewModel;
        if (viewModel is not null)
        {
            viewModel.PropertyChanged += OnViewModelChanged;
            AutomationProperties.SetName(this, "Cluster mini preview");
            AutomationProperties.SetHelpText(this, viewModel.SummaryText);
        }

        InvalidateVisual();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (viewModel is not null)
        {
            AutomationProperties.SetHelpText(this, viewModel.SummaryText);
        }

        InvalidateVisual();
    }

    private IBrush FindBrush(string key, IBrush fallback) => ThemeResource.Brush(this, key, fallback);
}
