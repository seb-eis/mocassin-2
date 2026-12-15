// SPDX-License-Identifier: MIT

using CommunityToolkit.Mvvm.Input;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Commands;

namespace Mocassin.App.Tests.Commands;

/// <summary>
/// Verifies the command catalog, gestures, palette, and menus.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class CommandCatalogTests
{
    [Fact]
    public void DuplicateCommandIdsAreRejected()
    {
        var catalog = new CommandCatalog(new GestureFormatter(GesturePlatform.Linux));
        catalog.Add("test.run", "Run", "Test", MenuKind.View, null, new RelayCommand(() => { }), "Run: Test", "Run a test command.");

        Assert.Throws<InvalidOperationException>(
            () => catalog.Add("test.run", "Again", "Test", null, null, new RelayCommand(() => { }), "Run: Again", "Run again."));
    }

    [Fact]
    public void GesturesUseThePlatformPrimaryModifier()
    {
        var gesture = new KeyGestureDescriptor("P", GestureModifier.Primary | GestureModifier.Shift);

        Assert.Equal("Ctrl+Shift+P", new GestureFormatter(GesturePlatform.Linux).Format(gesture));
        Assert.Equal("Ctrl+Shift+P", new GestureFormatter(GesturePlatform.Windows).Format(gesture));
        Assert.Equal("Cmd+Shift+P", new GestureFormatter(GesturePlatform.MacOS).Format(gesture));
    }

    [Fact]
    public void ThePaletteFiltersByTitleIdCategoryAndGesture()
    {
        var catalog = new CommandCatalog(new GestureFormatter(GesturePlatform.Linux));
        var executed = false;
        catalog.Add(
            "view.palette",
            "Command Palette",
            "View",
            MenuKind.View,
            new KeyGestureDescriptor("P", GestureModifier.Primary | GestureModifier.Shift),
            new RelayCommand(() => executed = true),
            "Show: Command Palette",
            "Open the command palette.");
        catalog.Add("shell.exit", "Exit", "File", MenuKind.File, null, new RelayCommand(() => { }), "Exit: Application", "Exit the application.");
        var closed = false;
        var palette = new CommandPaletteViewModel(catalog, () => closed = true);

        palette.SearchText = "palette";
        Assert.Single(palette.Results);

        palette.SearchText = "Ctrl+Shift+P";
        Assert.Single(palette.Results);

        palette.SearchText = "file";
        Assert.Single(palette.Results);

        palette.SearchText = string.Empty;
        Assert.Equal(2, palette.Results.Count);

        palette.SelectedCommand = catalog.Find("view.palette");
        palette.ExecuteSelectedCommand.Execute(null);

        Assert.True(executed);
        Assert.True(closed);
    }

    [Fact]
    public void TheMenuProviderReturnsCommandsByMenu()
    {
        var catalog = new CommandCatalog(new GestureFormatter(GesturePlatform.Windows));
        catalog.Add("file.exit", "Exit", "File", MenuKind.File, null, new RelayCommand(() => { }), "Exit: Application", "Exit the application.");
        catalog.Add("view.projects", "Projects", "View", MenuKind.View, null, new RelayCommand(() => { }), "Toggle: Projects Panel", "Toggle the projects panel.");
        var provider = new ShellMenuProvider(catalog);

        Assert.Single(provider.CreateMenuItems(MenuKind.File));
        Assert.Single(provider.CreateMenuItems(MenuKind.View));
        Assert.Empty(provider.CreateMenuItems(MenuKind.Help));
    }

    [Fact]
    public void NewProjectUsesCtrlShiftN()
    {
        using var host = new ShellTestHost();
        var command = host.Shell.Commands.Find("project.new");

        Assert.NotNull(command);
        Assert.Equal(
            new KeyGestureDescriptor("N", GestureModifier.Primary | GestureModifier.Shift),
            command!.Gesture);
        Assert.Equal(
            "Ctrl+Shift+N",
            new GestureFormatter(GesturePlatform.Linux).Format(command.Gesture!.Value));
    }

    [Fact]
    public void TheCheatSheetGroupsCommandsWithGestures()
    {
        var catalog = new CommandCatalog(new GestureFormatter(GesturePlatform.Linux));
        catalog.Add(
            "view.palette",
            "Command Palette",
            "View",
            MenuKind.View,
            new KeyGestureDescriptor("P", GestureModifier.Primary),
            new RelayCommand(() => { }),
            "Show: Command Palette",
            "Open the command palette.");
        catalog.Add("shell.exit", "Exit", "File", MenuKind.File, null, new RelayCommand(() => { }), "Exit: Application", "Exit the application.");

        var cheatSheet = new ShortcutCheatSheetViewModel(catalog, () => { });

        var group = Assert.Single(cheatSheet.Groups);
        Assert.Equal("View", group.Title);
        Assert.Single(group.Commands);
    }
}
