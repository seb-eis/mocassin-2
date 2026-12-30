// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Commands;

namespace Mocassin.App.ViewModels.Shell;

/// <summary>
/// Builds the shell menu model from the registered menu contributions.
/// </summary>
internal static class ShellMenuFactory
{
    private static readonly MenuKind[] menuOrder =
    [
        MenuKind.File,
        MenuKind.Edit,
        MenuKind.View,
        MenuKind.Model,
        MenuKind.Build,
        MenuKind.Run,
        MenuKind.Help,
    ];

    /// <summary>
    /// Builds the menus in their stable order.
    /// </summary>
    /// <param name="provider">The menu contribution provider.</param>
    /// <returns>The non-empty menus.</returns>
    public static List<MenuViewModel> Build(IMenuItemProvider provider)
    {
        var menus = new List<MenuViewModel>();
        foreach (var menu in menuOrder)
        {
            var items = provider.CreateMenuItems(menu)
                .Select(command => new MenuItemViewModel(
                    command.Title,
                    command.Command,
                    command.Gesture,
                    command.GestureText,
                    command.Description))
                .ToList();
            if (items.Count > 0)
            {
                menus.Add(new MenuViewModel(HeaderFor(menu), items, DescriptionFor(menu)));
            }
        }

        return menus;
    }

    private static string DescriptionFor(MenuKind menu) =>
        menu switch
        {
            MenuKind.File => "Open the File menu for project actions.",
            MenuKind.Edit => "Open the Edit menu for undo and redo actions.",
            MenuKind.View => "Open the View menu for panels, settings, and the command palette.",
            MenuKind.Model => "Open the Model menu for model editors and the 3D viewer.",
            MenuKind.Build => "Open the Build menu for package build actions.",
            MenuKind.Run => "Open the Run menu for run monitoring and analysis actions.",
            MenuKind.Help => "Open the Help menu for keyboard shortcuts.",
            _ => $"Open the {menu} menu.",
        };

    private static string HeaderFor(MenuKind menu) =>
        menu switch
        {
            MenuKind.File => "_File",
            MenuKind.Edit => "_Edit",
            MenuKind.View => "_View",
            MenuKind.Model => "_Model",
            MenuKind.Build => "_Build",
            MenuKind.Run => "_Run",
            MenuKind.Help => "_Help",
            _ => menu.ToString(),
        };
}
