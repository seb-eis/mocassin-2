// SPDX-License-Identifier: MIT

using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Commands;
using Mocassin.App.ViewModels.Consoles;
using Mocassin.App.ViewModels.Settings;

namespace Mocassin.App.ViewModels.Shell;

/// <summary>
/// Presentation state: layout capture/application/persistence and command registration for
/// <see cref="ShellViewModel"/>.
/// </summary>
internal sealed partial class ShellViewModel
{
    private bool applyingLayout;
    private Task pendingLayoutPersist = Task.CompletedTask;
    private bool suppressSettingsApply;

    private void OnRegionPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (applyingLayout)
        {
            return;
        }

        if (e.PropertyName is nameof(ShellRegionsViewModel.IsProjectsVisible)
            or nameof(ShellRegionsViewModel.IsInspectorVisible)
            or nameof(ShellRegionsViewModel.IsConsoleVisible)
            or nameof(ShellRegionsViewModel.LeftFraction)
            or nameof(ShellRegionsViewModel.RightFraction)
            or nameof(ShellRegionsViewModel.ConsoleFraction)
            or nameof(ShellRegionsViewModel.EditorFraction))
        {
            ScheduleLayoutPersist();
        }
    }

    /// <summary>
    /// Gets the pending layout-persistence task; tests await it before disposing the data directory.
    /// </summary>
    internal Task PendingLayoutPersist => pendingLayoutPersist;

    private void OnConsolePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!applyingLayout && e.PropertyName is nameof(ConsoleViewModel.ActiveChannel))
        {
            ScheduleLayoutPersist();
        }
    }

    /// <summary>
    /// Restores the refreshed default fractions and every region's visibility through the normal persist path.
    /// Theme, density, recent files, and the active console tab are not reset.
    /// </summary>
    [RelayCommand]
    internal void ResetLayout()
    {
        applyingLayout = true;
        try
        {
            Regions.IsProjectsVisible = true;
            Regions.IsInspectorVisible = true;
            Regions.IsConsoleVisible = true;
            Regions.LeftFraction = SettingsDefaults.DefaultLeftFraction;
            Regions.RightFraction = SettingsDefaults.DefaultRightFraction;
            Regions.ConsoleFraction = SettingsDefaults.DefaultConsoleFraction;
            Regions.EditorFraction = SettingsDefaults.DefaultEditorFraction;
        }
        finally
        {
            applyingLayout = false;
        }

        ScheduleLayoutPersist();
    }

    private void ScheduleLayoutPersist()
    {
        var previous = pendingLayoutPersist;
        pendingLayoutPersist = PersistLayoutAfterAsync(previous, CaptureLayout());
    }

    private LayoutSettings CaptureLayout() => new()
    {
        LeftVisible = Regions.IsProjectsVisible,
        RightVisible = Regions.IsInspectorVisible,
        ConsoleVisible = Regions.IsConsoleVisible,
        LeftFraction = Regions.LeftFraction,
        RightFraction = Regions.RightFraction,
        ConsoleFraction = Regions.ConsoleFraction,
        EditorFraction = Regions.EditorFraction,
        ActiveConsoleChannel = Console.ActiveChannel?.Id ?? SettingsDefaults.DefaultConsoleChannel,
    };

    private async Task PersistLayoutAfterAsync(Task previous, LayoutSettings layout)
    {
        await previous.ConfigureAwait(true);
        try
        {
            await PersistLayoutAsync(layout).ConfigureAwait(true);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            consoleService.Write(
                ConsoleSeverity.Warning,
                "settings",
                $"The layout could not be saved: {exception.Message}");
        }
    }

    private void ApplySettings(AppSettings value)
    {
        StatusBar.SetAppearance(
            string.Create(
                CultureInfo.InvariantCulture,
                $"{value.Theme} · {value.Density} · {value.FontScale:0.00}×"));
        applyingLayout = true;
        Regions.IsProjectsVisible = value.Layout.LeftVisible;
        Regions.IsInspectorVisible = value.Layout.RightVisible;
        Regions.IsConsoleVisible = value.Layout.ConsoleVisible;
        Regions.LeftFraction = value.Layout.LeftFraction;
        Regions.RightFraction = value.Layout.RightFraction;
        Regions.ConsoleFraction = value.Layout.ConsoleFraction;
        Regions.EditorFraction = value.Layout.EditorFraction;
        Console.ActiveChannel =
            Console.Channels.FirstOrDefault(channel => channel.Id == value.Layout.ActiveConsoleChannel)
            ?? Console.Channels.FirstOrDefault();
        applyingLayout = false;
    }

    private async Task PersistLayoutAsync(LayoutSettings layout)
    {
        AppSettingsSaveResult result;
        suppressSettingsApply = true;
        try
        {
            result = await settings.MutateAsync(current => current with { Layout = layout });
        }
        finally
        {
            suppressSettingsApply = false;
        }

        if (!result.IsSuccess)
        {
            consoleService.Write(
                ConsoleSeverity.Warning,
                "settings",
                result.Message ?? "The layout could not be saved.");
        }
    }

    /// <summary>
    /// Toggles between the light and dark themes, resolving System from the effective platform variant.
    /// </summary>
    [RelayCommand]
    private async Task ToggleThemeAsync()
    {
        var currentTheme = settings.Current.Theme;
        var effective = themeApplier.ResolveEffectiveTheme(currentTheme);
        var next = ThemeToggle.NextTheme(currentTheme, effective);
        var result = await settings.MutateAsync(current => current with { Theme = next });
        if (!result.IsSuccess)
        {
            consoleService.Write(
                ConsoleSeverity.Warning,
                "settings",
                result.Message ?? "The theme could not be saved.");
        }
    }

    /// <summary>
    /// Toggles the high-contrast override while preserving the underlying light/dark theme.
    /// </summary>
    [RelayCommand]
    private async Task ToggleHighContrastAsync()
    {
        var result = await settings.MutateAsync(
            current => current with { HighContrast = !current.HighContrast });
        if (!result.IsSuccess)
        {
            consoleService.Write(
                ConsoleSeverity.Warning,
                "settings",
                result.Message ?? "The theme could not be saved.");
        }
    }


    private void RegisterCommands(ICommandCatalog catalog)
    {
        catalog.Add(
            "view.projects",
            "Toggle Projects",
            "View",
            MenuKind.View,
            new KeyGestureDescriptor("1", GestureModifier.Alt),
            Regions.ToggleProjectsCommand,
            "Toggle: Projects Panel",
            "Show or hide the projects and explorer panel.");
        catalog.Add(
            "view.inspector",
            "Toggle Inspector",
            "View",
            MenuKind.View,
            new KeyGestureDescriptor("2", GestureModifier.Alt),
            Regions.ToggleInspectorCommand,
            "Toggle: Inspector Panel",
            "Show or hide the inspector panel.");
        catalog.Add(
            "view.console",
            "Toggle Console",
            "View",
            MenuKind.View,
            new KeyGestureDescriptor("0", GestureModifier.Alt),
            Regions.ToggleConsoleCommand,
            "Toggle: Console Panel",
            "Show or hide the console and validation panel.");
        catalog.Add(
            "view.resetLayout",
            "Reset Layout",
            "View",
            MenuKind.View,
            null,
            ResetLayoutCommand,
            "Reset: Layout",
            "Restore the default panel proportions and show every region.");
        catalog.Add(
            "project.new",
            "New Project…",
            "Project",
            MenuKind.File,
            new KeyGestureDescriptor("N", GestureModifier.Primary | GestureModifier.Shift),
            NewProjectCommand,
            "New: Project",
            "Create a new project from a starter template.");
        catalog.Add(
            "project.open",
            "Open Project…",
            "Project",
            MenuKind.File,
            new KeyGestureDescriptor("O", GestureModifier.Primary),
            OpenProjectCommand,
            "Open: Project",
            "Open an existing project file.");
        catalog.Add(
            "project.save",
            "Save Project",
            "Project",
            MenuKind.File,
            new KeyGestureDescriptor("S", GestureModifier.Primary),
            saveProjectCommand,
            "Save: Project",
            "Save the active project.");
        catalog.Add(
            "project.saveAs",
            "Save Project As…",
            "Project",
            MenuKind.File,
            new KeyGestureDescriptor("S", GestureModifier.Primary | GestureModifier.Shift),
            saveAsProjectCommand,
            "Save: Project As",
            "Save the active project to a new file.");
        catalog.Add(
            "project.close",
            "Close Project",
            "Project",
            MenuKind.File,
            null,
            closeProjectCommand,
            "Close: Project",
            "Close the active project.");
        catalog.Add(
            "project.reload",
            "Reload Project",
            "Project",
            MenuKind.File,
            new KeyGestureDescriptor("R", GestureModifier.Primary),
            reloadProjectCommand,
            "Reload: Project",
            "Reload the active project from disk.");
        editCommands.Register(catalog);
        catalog.Add(
            "view.settings",
            "Settings…",
            "View",
            MenuKind.View,
            new KeyGestureDescriptor("OemComma", GestureModifier.Primary),
            new RelayCommand(() => Settings.Open()),
            "Show: Settings",
            "Open the application settings.");
        catalog.Add(
            "view.palette",
            "Command Palette",
            "View",
            MenuKind.View,
            new KeyGestureDescriptor("P", GestureModifier.Primary | GestureModifier.Shift),
            ShowPaletteCommand,
            "Show: Command Palette",
            "Search and run any command.");
        catalog.Add(
            "help.shortcuts",
            "Keyboard Shortcuts",
            "Help",
            MenuKind.Help,
            new KeyGestureDescriptor("F1"),
            ShowShortcutsCommand,
            "Show: Keyboard Shortcuts",
            "Show the keyboard shortcut reference.");
        catalog.Add(
            "view.toggleTheme",
            "Toggle Light/Dark Theme",
            "View",
            null,
            null,
            ToggleThemeCommand,
            "Theme: Toggle Light/Dark",
            "Switch between the light and dark themes.");
        catalog.Add(
            "view.toggleHighContrast",
            "Toggle High Contrast",
            "View",
            null,
            null,
            ToggleHighContrastCommand,
            "Theme: Toggle High Contrast",
            "Turn high-contrast colours and borders on or off.");
        catalog.Add(
            "navigation.back",
            "Back",
            "Navigation",
            null,
            new KeyGestureDescriptor("Left", GestureModifier.Alt),
            backCommand,
            "Navigate: Back",
            "Go back to the previous navigation target.");
        catalog.Add(
            "navigation.forward",
            "Forward",
            "Navigation",
            null,
            new KeyGestureDescriptor("Right", GestureModifier.Alt),
            forwardCommand,
            "Navigate: Forward",
            "Go forward to the next navigation target.");
        catalog.Add(
            "document.close",
            "Close Document",
            "Document",
            null,
            new KeyGestureDescriptor("W", GestureModifier.Primary),
            closeActiveCommand,
            "Close: Document",
            "Close the active document tab.");
        catalog.Add(
            "document.closeAll",
            "Close All Documents",
            "Document",
            null,
            new KeyGestureDescriptor("W", GestureModifier.Primary | GestureModifier.Shift),
            new AsyncRelayCommand(Documents.CloseAllAsync),
            "Close: All Documents",
            "Close every open document tab.");
        catalog.Add(
            "document.next",
            "Next Document",
            "Document",
            null,
            new KeyGestureDescriptor("Tab", GestureModifier.Primary),
            new RelayCommand(NextDocument),
            "Show: Next Document",
            "Activate the next document tab.");
        catalog.Add(
            "document.previous",
            "Previous Document",
            "Document",
            null,
            new KeyGestureDescriptor("Tab", GestureModifier.Primary | GestureModifier.Shift),
            new RelayCommand(PreviousDocument),
            "Show: Previous Document",
            "Activate the previous document tab.");
        catalog.Add(
            "shell.exit",
            "Exit",
            "File",
            MenuKind.File,
            null,
            ExitCommand,
            "Exit: Application",
            "Close MOCASSIN after saving or discarding unsaved changes.");
    }

}
