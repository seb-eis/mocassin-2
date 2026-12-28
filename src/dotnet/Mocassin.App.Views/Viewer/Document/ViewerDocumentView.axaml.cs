// SPDX-License-Identifier: MIT

using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Mocassin.App.ViewModels.Viewer.Document;

namespace Mocassin.App.Views.Viewer.Document;

/// <summary>
/// Full-viewer document host. The reusable viewport control, resizable settings/legend panel, and toolbar bind
/// to the document view model.
/// </summary>
internal sealed partial class ViewerDocumentView : UserControl
{
    private const double minimumPanelFraction = 0.20;
    private const double maximumPanelFraction = 0.60;
    private ViewerDocumentViewModel? viewModel;
    private double panelFraction = 0.28;

    /// <summary>
    /// Initializes the view.
    /// </summary>
    public ViewerDocumentView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => AttachModel();
        ViewerSettingsSplitter.AddHandler(PointerReleasedEvent, OnSplitterReleased, RoutingStrategies.Bubble);
        ViewerSettingsSplitter.SizeChanged += (_, _) => ApplyPanelFraction();
    }

    /// <summary>Gets the resizable viewport/settings grid for headless tests.</summary>
    internal Grid BodyGrid => ViewerBodyGrid;

    /// <summary>Gets the settings/legend panel border for headless tests.</summary>
    internal Border SettingsPanel => ViewerSettingsPanel;

    /// <summary>Gets the splitter for headless tests.</summary>
    internal GridSplitter SettingsSplitter => ViewerSettingsSplitter;

    /// <summary>Gets the current panel fraction used by the layout.</summary>
    internal double PanelFraction => panelFraction;

    /// <summary>Commits the realized splitter widths into a bounded panel fraction (used by pointer release/tests).</summary>
    internal void CommitSplitterFraction()
    {
        var viewportWidth = ViewerBodyGrid.ColumnDefinitions[0].ActualWidth;
        var panelWidth = ViewerBodyGrid.ColumnDefinitions[2].ActualWidth;
        var total = viewportWidth + panelWidth;
        if (!double.IsFinite(total) || total <= 0d || panelWidth <= 0d)
        {
            return;
        }

        panelFraction = Math.Clamp(panelWidth / total, minimumPanelFraction, maximumPanelFraction);
        ApplyPanelFraction();
    }

    /// <summary>Sets a panel fraction for deterministic layout tests.</summary>
    internal void ApplyPanelFraction(double fraction)
    {
        panelFraction = Math.Clamp(fraction, minimumPanelFraction, maximumPanelFraction);
        ApplyPanelFraction();
    }

    private void AttachModel()
    {
        if (viewModel is not null)
        {
            viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        viewModel = DataContext as ViewerDocumentViewModel;
        if (viewModel is not null)
        {
            viewModel.PropertyChanged += OnViewModelPropertyChanged;
        }

        ApplyPanelFraction();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ViewerDocumentViewModel.IsSettingsPanelVisible))
        {
            ApplyPanelFraction();
        }
    }

    private void OnSplitterReleased(object? sender, PointerReleasedEventArgs args) => CommitSplitterFraction();

    private void ApplyPanelFraction()
    {
        if (ViewerBodyGrid.ColumnDefinitions.Count < 3)
        {
            return;
        }

        var visible = viewModel?.IsSettingsPanelVisible ?? true;
        if (!visible)
        {
            ViewerBodyGrid.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
            ViewerBodyGrid.ColumnDefinitions[1].Width = new GridLength(0);
            ViewerBodyGrid.ColumnDefinitions[2].Width = new GridLength(0);
            return;
        }

        ViewerBodyGrid.ColumnDefinitions[0].Width = new GridLength(1d - panelFraction, GridUnitType.Star);
        ViewerBodyGrid.ColumnDefinitions[1].Width = new GridLength(4);
        ViewerBodyGrid.ColumnDefinitions[2].Width = new GridLength(panelFraction, GridUnitType.Star);
    }
}
