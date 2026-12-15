// SPDX-License-Identifier: MIT

using System.Windows.Input;

namespace Mocassin.App.ViewModels.Editors;

/// <summary>
/// One shared editable-list action used by the visible action row and the context menu.
/// </summary>
/// <param name="Id">The stable action identifier.</param>
/// <param name="Label">The visible label.</param>
/// <param name="Command">The command executed by the action.</param>
/// <param name="RequiresSelection">Whether the action targets the clicked or selected row.</param>
/// <param name="HelpText">The accessible help/tooltip text for the action.</param>
internal sealed record EditableListAction(
    string Id,
    string Label,
    ICommand Command,
    bool RequiresSelection,
    string HelpText);
