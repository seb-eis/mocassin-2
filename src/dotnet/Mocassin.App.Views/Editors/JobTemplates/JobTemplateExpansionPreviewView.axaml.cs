// SPDX-License-Identifier: MIT

using Avalonia.Controls;
using Avalonia.Input;
using Mocassin.App.ViewModels.Editors.JobTemplates;

namespace Mocassin.App.Views.Editors.JobTemplates;

internal sealed partial class JobTemplateExpansionPreviewView : UserControl
{
    public JobTemplateExpansionPreviewView()
    {
        InitializeComponent();
    }

    private void OnDiagnosticActivated(object? sender, TappedEventArgs e)
    {
        if (DataContext is JobTemplateExpansionPreviewViewModel viewModel &&
            PreviewDiagnosticsList.SelectedItem is JobTemplateDiagnosticRow row)
        {
            viewModel.ActivateDiagnostic(row);
        }
    }

    private void OnDiagnosticKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter ||
            DataContext is not JobTemplateExpansionPreviewViewModel viewModel ||
            PreviewDiagnosticsList.SelectedItem is not JobTemplateDiagnosticRow row)
        {
            return;
        }

        viewModel.ActivateDiagnostic(row);
        e.Handled = true;
    }
}
