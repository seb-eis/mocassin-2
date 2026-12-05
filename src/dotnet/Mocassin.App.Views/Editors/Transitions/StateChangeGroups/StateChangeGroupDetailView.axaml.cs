// SPDX-License-Identifier: MIT

using Avalonia.Controls;

namespace Mocassin.App.Views.Editors.Transitions.StateChangeGroups;

/// <summary>
/// The state-change-group detail view: ordered membership, the source list, inline rules, and the confirmed
/// dependency cascade.
/// </summary>
internal sealed partial class StateChangeGroupDetailView : UserControl
{
    /// <summary>
    /// Initializes the state-change-group detail view.
    /// </summary>
    public StateChangeGroupDetailView()
    {
        InitializeComponent();
    }
}
