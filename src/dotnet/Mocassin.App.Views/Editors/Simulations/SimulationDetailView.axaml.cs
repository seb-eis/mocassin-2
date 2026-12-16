// SPDX-License-Identifier: MIT

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Mocassin.App.ViewModels.Editors.Simulations;

namespace Mocassin.App.Views.Editors.Simulations;

/// <summary>
/// The simulation detail view: focusable section targets, the multiline Ctrl+Enter apply gesture, and the form
/// surface.
/// </summary>
internal sealed partial class SimulationDetailView : UserControl
{
    /// <summary>
    /// Initializes the simulation detail view.
    /// </summary>
    public SimulationDetailView()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnTunnelKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private void OnTunnelKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key != Key.Enter
            || (args.KeyModifiers & KeyModifiers.Control) == 0
            || DataContext is not SimulationDetailViewModel viewModel)
        {
            return;
        }

        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is not TextBox { AcceptsReturn: true })
        {
            return;
        }

        if (viewModel.ApplyCommand.CanExecute(null))
        {
            args.Handled = true;
            viewModel.ApplyCommand.Execute(null);
        }
    }
}
