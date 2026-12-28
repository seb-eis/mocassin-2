// SPDX-License-Identifier: MIT

using Avalonia.Controls;

namespace Mocassin.App.Views.Viewer.Document;

/// <summary>
/// Full-viewer document host. The reusable viewport control and toolbar bind to the document view model.
/// </summary>
internal sealed partial class ViewerDocumentView : UserControl
{
    /// <summary>
    /// Initializes the view.
    /// </summary>
    public ViewerDocumentView()
    {
        InitializeComponent();
    }
}
