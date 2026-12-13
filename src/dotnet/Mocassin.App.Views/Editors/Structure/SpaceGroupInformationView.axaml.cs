// SPDX-License-Identifier: MIT

using Avalonia.Controls;

namespace Mocassin.App.Views.Editors.Structure;

/// <summary>
/// The space-group information view: operation count, multiplicity, crystal system, current setting, the operation
/// list, the compatibility/orbit preview, and the candidate diagnostics. It is the derived half of the space-group
/// form and shares the <c>SpaceGroupEditorViewModel</c> with the editable half.
/// </summary>
internal sealed partial class SpaceGroupInformationView : UserControl
{
    /// <summary>
    /// Initializes the space-group information view.
    /// </summary>
    public SpaceGroupInformationView()
    {
        InitializeComponent();
    }
}
