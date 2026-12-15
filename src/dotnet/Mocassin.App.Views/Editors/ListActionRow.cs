// SPDX-License-Identifier: MIT

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Mocassin.App.ViewModels.Editors;

namespace Mocassin.App.Views.Editors;

/// <summary>
/// Builds the visible button row from the same ordered <see cref="EditableListAction"/> list the context menu
/// renders. The shared main-table row uses this helper; nested list surfaces keep their explicit view buttons in
/// the same order and commands.
/// </summary>
internal static class ListActionRow
{
    /// <summary>
    /// Creates one horizontal action row for the given ordered actions.
    /// </summary>
    /// <param name="actions">The ordered shared actions.</param>
    /// <returns>The realized button row.</returns>
    public static StackPanel Create(IReadOnlyList<EditableListAction> actions)
    {
        ArgumentNullException.ThrowIfNull(actions);
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
        };
        foreach (var action in actions)
        {
            panel.Children.Add(CreateButton(action));
        }

        return panel;
    }

    /// <summary>
    /// Creates one visible action button with the shared accessible name, help text, and tooltip mapping.
    /// </summary>
    /// <param name="action">The shared action.</param>
    /// <returns>The realized button.</returns>
    public static Button CreateButton(EditableListAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        var button = new Button
        {
            Content = action.Label,
            Command = action.Command,
            Margin = default,
        };
        AutomationProperties.SetName(button, AccessibleName(action));
        AutomationProperties.SetHelpText(button, action.HelpText);
        ToolTip.SetTip(button, action.HelpText);
        return button;
    }

    private static string AccessibleName(EditableListAction action) => action.Id switch
    {
        "add" => "Add model object",
        "remove" => "Remove selected model object",
        "duplicate" => "Duplicate selected model object",
        "moveUp" => "Move selected model object up",
        "moveDown" => "Move selected model object down",
        _ => action.Label,
    };
}
