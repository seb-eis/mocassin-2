// SPDX-License-Identifier: MIT

using System.ComponentModel;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Mocassin.App.ViewModels.Editors.Energy;

namespace Mocassin.App.Views.Editors.Energy;

/// <summary>
/// The nested interaction-filter list and selected-row form. The list is one tab stop and owns
/// Ctrl+N/Delete/Ctrl+D/Enter while it has focus; the document view yields inside the nested scope.
/// </summary>
internal sealed partial class EnergyFilterTableView : UserControl
{
    private EnergyFilterTableViewModel? viewModel;
    private bool syncingSelection;

    /// <summary>
    /// Initializes the view.
    /// </summary>
    public EnergyFilterTableView()
    {
        InitializeComponent();
        NestedEditorScope.SetIsScope(this, true);
        DataContextChanged += (_, _) => AttachModel();
        filters.SelectionChanged += OnSelectionChanged;
        filters.AddHandler(KeyDownEvent, OnListKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
        addFilter.AddHandler(KeyDownEvent, OnAddKeyDown, RoutingStrategies.Bubble, handledEventsToo: true);
        filters.DoubleTapped += (_, _) => FocusFirstField();
        AutomationProperties.SetName(filters, "Interaction filters");
    }

    private void AttachModel()
    {
        if (viewModel is not null)
        {
            viewModel.PropertyChanged -= OnModelPropertyChanged;
        }

        viewModel = DataContext as EnergyFilterTableViewModel;
        if (viewModel is not null)
        {
            viewModel.PropertyChanged += OnModelPropertyChanged;
        }

        SyncSelection();
    }

    private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(EnergyFilterTableViewModel.SelectedRow))
        {
            SyncSelection();
        }
    }

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs args)
    {
        if (viewModel is null || syncingSelection)
        {
            return;
        }

        viewModel.SelectedRow = filters.SelectedItem as EnergyFilterRowViewModel;
    }

    private void SyncSelection()
    {
        if (viewModel is null || syncingSelection)
        {
            return;
        }

        syncingSelection = true;
        try
        {
            if (!ReferenceEquals(filters.SelectedItem, viewModel.SelectedRow))
            {
                filters.SelectedItem = viewModel.SelectedRow;
            }
        }
        finally
        {
            syncingSelection = false;
        }
    }

    private void OnListKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Handled || viewModel is null)
        {
            return;
        }

        if (args.Key == Key.Tab && (args.KeyModifiers & (KeyModifiers.Shift | KeyModifiers.Control)) == 0)
        {
            args.Handled = true;
            if (addFilter.Focusable && addFilter.IsEffectivelyEnabled)
            {
                addFilter.Focus();
            }
            else
            {
                FocusFirstField();
            }

            return;
        }

        if (args.Key == Key.Enter)
        {
            args.Handled = true;
            FocusFirstField();
            return;
        }

        if (args.Key == Key.Delete && viewModel.RemoveCommand.CanExecute(null))
        {
            args.Handled = true;
            viewModel.RemoveCommand.Execute(null);
            return;
        }

        if (args.Key == Key.N
            && args.KeyModifiers == KeyModifiers.Control
            && viewModel.AddCommand.CanExecute(null))
        {
            args.Handled = true;
            viewModel.AddCommand.Execute(null);
            return;
        }

        if (args.Key == Key.D
            && (args.KeyModifiers & KeyModifiers.Control) != 0
            && viewModel.DuplicateCommand.CanExecute(null))
        {
            args.Handled = true;
            viewModel.DuplicateCommand.Execute(null);
        }
    }

    private void OnAddKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key == Key.Tab && (args.KeyModifiers & (KeyModifiers.Shift | KeyModifiers.Control)) == 0)
        {
            args.Handled = true;
            FocusFirstField();
        }
    }

    /// <summary>
    /// Focuses the nested filter list.
    /// </summary>
    /// <returns><see langword="true"/> when the list received focus.</returns>
    public bool FocusList() => filters.Focus();

    private void FocusFirstField()
    {
        var target = this.GetVisualDescendants()
            .OfType<Control>()
            .FirstOrDefault(control => control.Name == "filterStartText"
                && control.Focusable
                && control.IsEffectivelyEnabled
                && control.IsEffectivelyVisible);
        target?.Focus();
    }
}
