// SPDX-License-Identifier: MIT

using System.ComponentModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Mocassin.App.ViewModels.Editors.Energy;

namespace Mocassin.App.Views.Editors.Energy;

/// <summary>
/// The read-only radial environment shell. The numeric filter table and the summary text are authoritative; the
/// control is not a focus stop.
/// </summary>
internal sealed class EnergyRingDiagramControl : Control
{
    private EnergyRingDiagramViewModel? viewModel;

    /// <summary>
    /// Initializes the diagram control.
    /// </summary>
    public EnergyRingDiagramControl()
    {
        Focusable = false;
        IsHitTestVisible = false;
        DataContextChanged += (_, _) => AttachModel();
    }

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (viewModel is null || !viewModel.HasData || viewModel.Points.Count == 0)
        {
            return;
        }

        var center = new Point(Bounds.Width / 2d, Bounds.Height / 2d);
        var radius = Math.Max(24d, Math.Min(Bounds.Width, Bounds.Height) / 2d - 18d);
        var maxDistance = Math.Max(
            viewModel.Cutoff,
            viewModel.Rings.Count == 0 ? 1d : viewModel.Rings.Max(static ring => ring.Distance));
        if (!double.IsFinite(maxDistance) || maxDistance <= 0d)
        {
            return;
        }

        var accent = FindBrush("Mocassin.AccentBrush", Brushes.SteelBlue);
        var border = FindBrush("Mocassin.BorderBrush", Brushes.Gray);
        var error = FindBrush("Mocassin.ErrorForeground", Brushes.IndianRed);
        var foreground = FindBrush("Mocassin.ForegroundMutedBrush", Brushes.Gray);

        context.DrawEllipse(null, new Pen(border, 1d), center, radius, radius);
        var cutoffRadius = radius * Math.Clamp(viewModel.Cutoff / maxDistance, 0d, 1d);
        context.DrawEllipse(null, new Pen(accent, 2d), center, cutoffRadius, cutoffRadius);
        foreach (var ring in viewModel.Rings)
        {
            var ringRadius = radius * Math.Clamp(ring.Distance / maxDistance, 0d, 1d);
            context.DrawEllipse(null, new Pen(border, 1d, new DashStyle([2d, 3d], 0d)), center, ringRadius, ringRadius);
        }

        foreach (var point in viewModel.Points)
        {
            var pointRadius = radius * Math.Clamp(point.Distance / maxDistance, 0d, 1d);
            var radians = point.AngleDegrees * Math.PI / 180d;
            var position = new Point(
                center.X + (pointRadius * Math.Cos(radians)),
                center.Y + (pointRadius * Math.Sin(radians)));
            var brush = point.IsFilteredBySelection ? error : foreground;
            context.DrawEllipse(brush, null, position, 4d, 4d);
        }
    }

    private void AttachModel()
    {
        if (viewModel is not null)
        {
            viewModel.PropertyChanged -= OnViewModelChanged;
        }

        viewModel = DataContext as EnergyRingDiagramViewModel;
        if (viewModel is not null)
        {
            viewModel.PropertyChanged += OnViewModelChanged;
            AutomationProperties.SetName(this, "Radial environment shell");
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

    private IBrush FindBrush(string key, IBrush fallback) =>
        this.TryFindResource(key, out var value) && value is IBrush brush ? brush : fallback;
}
