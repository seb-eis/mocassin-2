// SPDX-License-Identifier: MIT

using Avalonia.Controls;
using Avalonia.VisualTree;

namespace Mocassin.App.Views.Editors.Energy;

/// <summary>
/// The stable-environment form view. Focus requests from diagnostic navigation are resolved by control name.
/// </summary>
internal sealed partial class StableEnvironmentFormView : UserControl
{
    /// <summary>
    /// Initializes the view.
    /// </summary>
    public StableEnvironmentFormView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => AttachModel();
    }

    private Mocassin.App.ViewModels.Editors.Energy.StableEnvironmentFormViewModel? viewModel;

    private void AttachModel()
    {
        if (viewModel is not null)
        {
            viewModel.FocusRequested -= OnFocusRequested;
        }

        viewModel = DataContext as Mocassin.App.ViewModels.Editors.Energy.StableEnvironmentFormViewModel;
        if (viewModel is not null)
        {
            viewModel.FocusRequested += OnFocusRequested;
        }
    }

    private void OnFocusRequested(object? sender, string property)
    {
        var target = property switch
        {
            "cutoff" => this.FindControl<TextBox>("cutoff"),
            "filters" => this.FindControl<EnergyFilterTableView>("filterSection"),
            _ => this.GetVisualDescendants()
                .OfType<Control>()
                .FirstOrDefault(control => control.Name == property || control.Tag as string == property),
        };
        if (target is EnergyFilterTableView filterView && property == "filters")
        {
            filterView.FocusList();
        }
        else
        {
            target?.Focus();
        }
    }
}
