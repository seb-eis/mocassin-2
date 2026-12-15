// SPDX-License-Identifier: MIT

using Avalonia.Controls;
using Avalonia.Input;
using Mocassin.App.ViewModels.Documents.Project;

namespace Mocassin.App.Views.Documents.Project;

/// <summary>Read-only project JSON view.</summary>
internal sealed partial class ProjectJsonView : UserControl
{
    /// <summary>Initializes the view.</summary>
    public ProjectJsonView() => InitializeComponent();

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || DataContext is not ProjectJsonViewModel viewModel)
        {
            return;
        }

        e.Handled = true;
        if (viewModel.FindNextCommand.CanExecute(null))
        {
            viewModel.FindNextCommand.Execute(null);
        }
    }
}
