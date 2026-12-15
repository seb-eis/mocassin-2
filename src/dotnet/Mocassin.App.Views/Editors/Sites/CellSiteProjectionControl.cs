// SPDX-License-Identifier: MIT

using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Mocassin.App.ViewModels.Editors.Sites;
using Mocassin.App.Views.Theming;

namespace Mocassin.App.Views.Editors.Sites;

/// <summary>
/// The read-only 2D P1 site projection. Points belonging to the selected site's orbit are drawn larger and in the
/// accent role; all other P1 positions are smaller and muted. The orbit and whole-structure lists remain the text
/// equivalent.
/// </summary>
internal sealed class CellSiteProjectionControl : Canvas
{
    private CellSiteDetailViewModel? viewModel;

    /// <summary>
    /// Initializes the site projection control.
    /// </summary>
    public CellSiteProjectionControl()
    {
        Width = SiteProjection.Canvas;
        Height = SiteProjection.Canvas;
        Focusable = false;
        IsHitTestVisible = false;
        AutomationProperties.SetName(this, "P1 projection");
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

        viewModel = DataContext as CellSiteDetailViewModel;
        if (viewModel is not null)
        {
            viewModel.PropertyChanged += OnViewModelChanged;
            viewModel.ProjectionPoints.CollectionChanged += OnPointsChanged;
        }

        Rebuild();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(CellSiteDetailViewModel.SelectedPlane)
            or nameof(CellSiteDetailViewModel.ProjectionHelpText)
            or nameof(CellSiteDetailViewModel.ProjectionPoints))
        {
            UpdateHelpText();
        }

        if (args.PropertyName is nameof(CellSiteDetailViewModel.SelectedPlane)
            or nameof(CellSiteDetailViewModel.ProjectionPoints))
        {
            Rebuild();
        }
    }

    private void OnPointsChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        UpdateHelpText();
        Rebuild();
    }

    private void Rebuild()
    {
        Children.Clear();
        UpdateHelpText();
        if (viewModel is null)
        {
            return;
        }

        var accent = ThemeResource.Brush(this, "Mocassin.AccentBrush", Brushes.SteelBlue);
        var muted = ThemeResource.Brush(this, "Mocassin.ForegroundMutedBrush", Brushes.Gray);
        foreach (var point in viewModel.ProjectionPoints)
        {
            var radius = point.IsSelectedOrbit ? 5d : 3d;
            var dot = new Ellipse
            {
                Width = radius * 2d,
                Height = radius * 2d,
                Fill = point.IsSelectedOrbit ? accent : muted,
            };
            Canvas.SetLeft(dot, point.X - radius);
            Canvas.SetTop(dot, point.Y - radius);
            Children.Add(dot);
        }
    }

    private void UpdateHelpText()
    {
        if (viewModel is not null)
        {
            AutomationProperties.SetHelpText(this, viewModel.ProjectionHelpText);
        }
    }
}
