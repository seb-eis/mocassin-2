// SPDX-License-Identifier: MIT

namespace Mocassin.App.ViewModels.Editors;

/// <summary>
/// Selects where the shared document view places an editor's auxiliary panel relative to the master-detail surface.
/// </summary>
internal enum ModelEditorAuxiliaryPlacement
{
    /// <summary>
    /// The auxiliary card shares the top auto-sized card stack with the toolbar, banners, and action bar. This is the
    /// default for every editor whose auxiliary content is a short leading panel.
    /// </summary>
    Top,

    /// <summary>
    /// The auxiliary card is a star-sized region below the master-detail surface, separated by a horizontal
    /// splitter. The doping editor uses this because its sequence and preview are tall.
    /// </summary>
    Bottom,
}
