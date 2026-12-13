// SPDX-License-Identifier: MIT

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Mocassin.App.Views.Editors;

/// <summary>
/// The structure form document view. It splits the editable space-group and cell-parameter controls (left card) from
/// their derived information and the structure summary (right card), with the framework toolbar and read-only banner
/// above both.
/// </summary>
/// <remarks>
/// Initial focus: the space-group search field, the first editable control of the first form
/// (<c>ui-interaction-contract.md</c> §8 rule 1).
/// </remarks>
internal sealed partial class StructureEditorDocumentView : UserControl
{
    /// <summary>
    /// Initializes the structure form view.
    /// </summary>
    public StructureEditorDocumentView()
    {
        InitializeComponent();
        AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(FocusInitial);
    }

    /// <summary>
    /// Gets the two-column content grid, used by the headless layout tests.
    /// </summary>
    internal Grid Columns => StructureColumns;

    /// <summary>
    /// Gets the editable left card, used by the headless layout tests.
    /// </summary>
    internal Border EditableCard => StructureEditableCard;

    /// <summary>
    /// Gets the derived right card, used by the headless layout tests.
    /// </summary>
    internal Border DerivedCard => StructureDerivedCard;

    /// <summary>
    /// Gets the left column's scroll viewer, used by the headless layout tests.
    /// </summary>
    internal ScrollViewer EditableScroll => StructureEditableScroll;

    /// <summary>
    /// Gets the right column's scroll viewer, used by the headless layout tests.
    /// </summary>
    internal ScrollViewer DerivedScroll => StructureDerivedScroll;

    private void FocusInitial()
    {
        var search = this.GetVisualDescendants()
            .OfType<TextBox>()
            .FirstOrDefault(box => string.Equals(
                AutomationProperties.GetName(box),
                "Space-group search",
                StringComparison.Ordinal));
        search?.Focus();
    }
}
