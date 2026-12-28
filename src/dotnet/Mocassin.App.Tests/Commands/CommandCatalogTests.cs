// SPDX-License-Identifier: MIT

using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Mocassin.App.Composition;
using Mocassin.App.ViewModels.Shell;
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

    [Fact]
    public Task EveryShippedCommandHasCanonicalPalettePrefixAndDescription() =>
        HeadlessSession.DispatchAsync(EveryShippedCommandHasCanonicalPalettePrefixAndDescriptionCore);

    private static void EveryShippedCommandHasCanonicalPalettePrefixAndDescriptionCore()
    {
        using var workspace = new TempWorkspace();
        using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
        var shell = host.Services.GetRequiredService<ShellViewModel>();
        var allowed = new HashSet<string>(StringComparer.Ordinal)
        {
            "New", "Open", "Save", "Close", "Reload", "Edit", "Show", "Toggle", "Reset",
            "Navigate", "Theme", "Exit", "Build",
        };

        Assert.NotEmpty(shell.Commands.Commands);
        foreach (var command in shell.Commands.Commands)
        {
            Assert.False(string.IsNullOrWhiteSpace(command.PaletteLabel), $"Missing palette label for {command.Id}.");
            Assert.False(string.IsNullOrWhiteSpace(command.Description), $"Missing description for {command.Id}.");
            var separator = command.PaletteLabel.IndexOf(": ", StringComparison.Ordinal);
            Assert.True(separator > 0, $"Palette label '{command.PaletteLabel}' is not category-prefixed.");
            Assert.Contains(command.PaletteLabel[..separator], allowed);
        }

        var theme = shell.Commands.Find("view.toggleTheme");
        var contrast = shell.Commands.Find("view.toggleHighContrast");
        Assert.NotNull(theme);
        Assert.NotNull(contrast);
        Assert.Equal("Theme: Toggle Light/Dark", theme!.PaletteLabel);
        Assert.Equal("Theme: Toggle High Contrast", contrast!.PaletteLabel);
        Assert.Null(theme.Menu);
        Assert.Null(contrast.Menu);
        Assert.Null(theme.Gesture);
        Assert.Null(contrast.Gesture);
    }

    [Fact]
    public void ThePaletteSearchesDescriptionsAndOrdersByPrefixedLabel()
    {
        var catalog = new CommandCatalog(new GestureFormatter(GesturePlatform.Linux));
        catalog.Add(
            "shell.exit",
            "Exit",
            "File",
            MenuKind.File,
            null,
            new RelayCommand(() => { }),
            "Exit: Application",
            "Discard unsaved work and close.");
        catalog.Add(
            "view.settings",
            "Settings…",
            "View",
            MenuKind.View,
            null,
            new RelayCommand(() => { }),
            "Show: Settings",
            "Open the application settings.");
        var palette = new CommandPaletteViewModel(catalog, () => { });

        palette.SearchText = "discard";
        var match = Assert.Single(palette.Results);
        Assert.Equal("shell.exit", match.Id);

        palette.SearchText = string.Empty;
        Assert.Equal(["Exit: Application", "Show: Settings"], palette.Results.Select(c => c.PaletteLabel));
    }

    [Fact]
    public async Task TheFileMenuEndsWithExit()
    {
        using var host = new ShellTestHost();
        await Task.CompletedTask;
        var file = host.Shell.Menus.Single(menu => menu.Header == "_File");
        Assert.Equal("Exit", file.Items[^1].Header);
        Assert.Equal(["New Project…", "Open Project…", "Save Project", "Save Project As…", "Close Project", "Reload Project", "Exit"], file.Items.Select(item => item.Header));
    }

    [Fact]
    public void PaletteMetadataRejectsBlankValues()
    {
        var catalog = new CommandCatalog(new GestureFormatter(GesturePlatform.Linux));
        Assert.Throws<ArgumentException>(() => catalog.Add("a", "A", "Test", null, null, new RelayCommand(() => { }), " ", "desc"));
        Assert.Throws<ArgumentException>(() => catalog.Add("b", "B", "Test", null, null, new RelayCommand(() => { }), "Show: B", " "));
    }

}
