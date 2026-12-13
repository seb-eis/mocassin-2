// SPDX-License-Identifier: MIT

using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;
using Mocassin.App.Views.Editors.Matrix;

namespace Mocassin.App.Views.Editors.Energy.SiteEnergies;

/// <summary>
/// The site-energy form document view. Diagnostic focus requests are forwarded to the matrix control.
/// </summary>
internal sealed partial class EnergySiteEnergiesEditorDocumentView : UserControl
{
    private EnergySiteEnergiesEditorDocumentViewModel? viewModel;

    /// <summary>Initializes the view.</summary>
    public EnergySiteEnergiesEditorDocumentView()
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

        viewModel = DataContext as EnergySiteEnergiesEditorDocumentViewModel;
        if (viewModel is not null)
        {
            viewModel.Editor.FocusRequested += OnFocusRequested;
            var pending = viewModel.Editor.PendingFocus;
            if (!string.IsNullOrWhiteSpace(pending))
            {
                Dispatcher.UIThread.Post(
                    () =>
                    {
                        if (viewModel is not null
                            && string.Equals(viewModel.Editor.PendingFocus, pending, StringComparison.Ordinal))
                        {
                            FocusProperty(pending);
                            viewModel.Editor.ConsumePendingFocus();
                        }
                    });
            }
        }
    }

    private void OnFocusRequested(object? sender, string property) => FocusProperty(property);

    private void FocusProperty(string property)
    {
        if (string.Equals(property, "matrix", StringComparison.Ordinal))
        {
            this.FindControl<MatrixControl>("matrix")?.FocusActiveCell();
            return;
        }

        var target = this.GetVisualDescendants()
            .OfType<Control>()
            .FirstOrDefault(control => control.Name == property || control.Tag as string == property);
        target?.Focus();
    }
}
