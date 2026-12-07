// SPDX-License-Identifier: MIT

namespace Mocassin.App.ViewModels.Editors;

/// <summary>
/// The document shape an editor descriptor uses.
/// </summary>
internal enum ModelEditorDocumentShape
{
    /// <summary>
    /// A table selects and a type-specific detail pane edits.
    /// </summary>
    MasterDetail,

    /// <summary>
    /// A single form (or a small stack of forms) with no table selection.
    /// </summary>
    Form,
}
