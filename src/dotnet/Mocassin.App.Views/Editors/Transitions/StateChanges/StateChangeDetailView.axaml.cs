// SPDX-License-Identifier: MIT

using Avalonia.Controls;

namespace Mocassin.App.Views.Editors.Transitions.StateChanges;

/// <summary>
/// The state-change detail view: name, donor/acceptor pickers, derived badges, inline rules, and the confirmed
/// dependency cascade.
/// </summary>
internal sealed partial class StateChangeDetailView : UserControl
{
    /// <summary>
    /// Initializes the state-change detail view.
    /// </summary>
    public StateChangeDetailView()
    {
        InitializeComponent();
    }
}
