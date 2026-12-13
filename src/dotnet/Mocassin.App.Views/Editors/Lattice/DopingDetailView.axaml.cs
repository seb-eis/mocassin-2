// SPDX-License-Identifier: MIT

using Avalonia.Controls;

namespace Mocassin.App.Views.Editors.Lattice;

/// <summary>
/// The doping detail form: name, priority, primary/dependent pickers, compensation toggle, derived charge deltas,
/// required ratio, usage, inline validation, and Apply/Revert.
/// </summary>
internal sealed partial class DopingDetailView : UserControl
{
    /// <summary>
    /// Initializes the doping detail view.
    /// </summary>
    public DopingDetailView()
    {
        InitializeComponent();
    }
}
