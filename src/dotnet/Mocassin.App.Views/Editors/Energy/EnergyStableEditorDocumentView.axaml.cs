// SPDX-License-Identifier: MIT

using Avalonia.Controls;
using Mocassin.App.ViewModels.Editors.Energy;

namespace Mocassin.App.Views.Editors.Energy;

/// <summary>
/// The stable-environment form document view. Diagnostic focus requests are forwarded to the form's named fields.
/// </summary>
internal sealed partial class EnergyStableEditorDocumentView : UserControl
{
    private EnergyStableEditorDocumentViewModel? viewModel;

    /// <summary>
    /// Initializes the view.
    /// </summary>
    public EnergyStableEditorDocumentView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => AttachModel();
    }

    private void AttachModel()
    {
        if (viewModel is not null)
        {
            viewModel.Editor.FocusRequested -= OnFocusRequested;
        }

        viewModel = DataContext as EnergyStableEditorDocumentViewModel;
        if (viewModel is not null)
        {
            viewModel.Editor.FocusRequested += OnFocusRequested;
        }
    }

    private void OnFocusRequested(object? sender, string property)
    {
        if (viewModel is not null)
        {
            viewModel.Stable.Stable.FocusProperty(property);
        }
    }
}
