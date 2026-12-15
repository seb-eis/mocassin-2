// SPDX-License-Identifier: MIT

using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Mocassin.App.ViewModels.Editors.Sites;
using Mocassin.App.ViewModels.Editors.Transitions.Kmc;
using Mocassin.App.Views.Theming;

namespace Mocassin.App.Views.Editors.Transitions.Kmc;

/// <summary>
/// The read-only 2D path projection. Points carry a glyph, index, and word so stability is never colour-only.
/// </summary>
internal sealed class KineticPathProjectionControl : Canvas
{
    private KineticTransitionDetailViewModel? viewModel;

    /// <summary>
    /// Initializes the projection control.
    /// </summary>
    public KineticPathProjectionControl()
    {
        Width = SiteProjection.Canvas;
        Height = SiteProjection.Canvas;
        Focusable = false;
        AutomationProperties.SetName(this, "Path projection");
        DataContextChanged += (_, _) => AttachModel();
        AttachedToVisualTree += (_, _) => Rebuild();
        ThemeResource.AttachRefresh(this, Rebuild);
    }

    private void AttachModel()
    {
        if (viewModel is not null)
        {
            viewModel.PropertyChanged -= OnViewModelChanged;
            viewModel.ProjectionPoints.CollectionChanged -= OnPointsChanged;
        }

        viewModel = DataContext as KineticTransitionDetailViewModel;
        if (viewModel is not null)
        {
            viewModel.PropertyChanged += OnViewModelChanged;
            viewModel.ProjectionPoints.CollectionChanged += OnPointsChanged;
        }

        Rebuild();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(KineticTransitionDetailViewModel.ProjectionPoints) or
            nameof(KineticTransitionDetailViewModel.HasProjection))
        {
            Rebuild();
        }
    }

    private void OnPointsChanged(object? sender, NotifyCollectionChangedEventArgs args) => Rebuild();

    private void Rebuild()
    {
        Children.Clear();
        if (viewModel is null)
        {
            return;
        }

        foreach (var point in viewModel.ProjectionPoints)
        {
            var dot = new Ellipse
            {
                Width = 14d,
                Height = 14d,
                Fill = FindBrush("Mocassin.AccentBrush", Brushes.SteelBlue),
                Stroke = FindBrush("Mocassin.BorderBrush", Brushes.Gray),
                StrokeThickness = 1d,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Canvas.SetLeft(dot, point.X - 7d);
            Canvas.SetTop(dot, point.Y - 7d);
            Children.Add(dot);

            var label = new TextBlock
            {
                Text = $"{point.Index + 1} {point.Glyph}",
                Foreground = FindBrush("Mocassin.ForegroundStrongBrush", Brushes.White),
                FontWeight = FontWeight.SemiBold,
            };
            AutomationProperties.SetName(label, point.AccessibleName);
            Canvas.SetLeft(label, point.X + 8d);
            Canvas.SetTop(label, point.Y - 8d);
            Children.Add(label);
        }
    }

    private IBrush FindBrush(string key, IBrush fallback) => ThemeResource.Brush(this, key, fallback);
}
