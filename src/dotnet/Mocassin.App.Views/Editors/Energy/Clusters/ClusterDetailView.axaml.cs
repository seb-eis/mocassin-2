// SPDX-License-Identifier: MIT

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Mocassin.App.ViewModels.Editors.Energy;
using Mocassin.App.ViewModels.Editors.Energy.Clusters;

namespace Mocassin.App.Views.Editors.Energy.Clusters;

/// <summary>
/// The cluster detail view. The offset list is the nested scope that owns its add/remove/duplicate keys.
/// </summary>
internal sealed partial class ClusterDetailView : UserControl
{
    /// <summary>
    /// Initializes the view.
    /// </summary>
    public ClusterDetailView()
    {
        InitializeComponent();
        offsetRows.AddHandler(KeyDownEvent, OnOffsetKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private void OnOffsetKeyDown(object? sender, KeyEventArgs args)
    {
        var viewModel = DataContext as ClusterDetailViewModel;
        if (viewModel is null)
        {
            return;
        }

        if (args.Key == Key.N && args.KeyModifiers == KeyModifiers.Control
            && viewModel.AddOffsetCommand.CanExecute(null))
        {
            args.Handled = true;
            viewModel.AddOffsetCommand.Execute(null);
        }
        else if (args.Key == Key.Delete && viewModel.RemoveOffsetCommand.CanExecute(null))
        {
            args.Handled = true;
            viewModel.RemoveOffsetCommand.Execute(null);
        }
        else if (args.Key == Key.D && args.KeyModifiers == KeyModifiers.Control
                 && viewModel.DuplicateOffsetCommand.CanExecute(null))
        {
            args.Handled = true;
            viewModel.DuplicateOffsetCommand.Execute(null);
        }
    }
}
