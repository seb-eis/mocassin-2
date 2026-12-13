// SPDX-License-Identifier: MIT

using Avalonia.Controls;

namespace Mocassin.App.Views.Editors.Lattice;

/// <summary>
/// The occupation-exchange detail form: name, stable-site/source/target pickers, derived default/charge/usage,
/// inline validation and advisories, and Apply/Revert.
/// </summary>
internal sealed partial class OccupationExchangeDetailView : UserControl
{
    /// <summary>
    /// Initializes the occupation-exchange detail view.
    /// </summary>
    public OccupationExchangeDetailView()
    {
        InitializeComponent();
    }
}
