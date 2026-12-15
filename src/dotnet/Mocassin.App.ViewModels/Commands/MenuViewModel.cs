// SPDX-License-Identifier: MIT

namespace Mocassin.App.ViewModels.Commands;

/// <summary>
/// One top-level shell menu.
/// </summary>
/// <param name="Header">The visible header.</param>
/// <param name="Items">The menu items.</param>
/// <param name="Description">The short accessible help text for the top-level menu.</param>
internal sealed record MenuViewModel(
    string Header,
    IReadOnlyList<MenuItemViewModel> Items,
    string Description = "");
