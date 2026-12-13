// SPDX-License-Identifier: MIT

using Avalonia.Controls;

namespace Mocassin.App.Views.Editors.Structure;

/// <summary>
/// The cell-parameter information view: the live cell vectors, volume, and geometry diagnostics. It is the derived
/// half of the cell-parameter form and shares the <c>CellParameterEditorViewModel</c> with the editable half.
/// </summary>
internal sealed partial class CellParametersInformationView : UserControl
{
    /// <summary>
    /// Initializes the cell-parameter information view.
    /// </summary>
    public CellParametersInformationView()
    {
        InitializeComponent();
    }
}
