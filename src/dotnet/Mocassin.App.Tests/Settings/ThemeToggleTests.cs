// SPDX-License-Identifier: MIT

using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Settings;
using Mocassin.App.ViewModels.Shell;

namespace Mocassin.App.Tests.Settings;

/// <summary>Verifies the light/dark and high-contrast palette commands.</summary>
[Trait("Tier", "PR-fast")]
public sealed class ThemeToggleTests
{
    [Fact]
    public void NextThemeFlipsExplicitAndSystemSelections()
    {
        Assert.Equal(ThemeSelection.Dark, ThemeToggle.NextTheme(ThemeSelection.Light, ThemeSelection.Light));
        Assert.Equal(ThemeSelection.Light, ThemeToggle.NextTheme(ThemeSelection.Dark, ThemeSelection.Dark));
        Assert.Equal(ThemeSelection.Light, ThemeToggle.NextTheme(ThemeSelection.System, ThemeSelection.Dark));
        Assert.Equal(ThemeSelection.Dark, ThemeToggle.NextTheme(ThemeSelection.System, ThemeSelection.Light));
    }

    [Fact]
    public async Task ThemeCommandsPersistAndPreserveOrthogonalSettings()
    {
        using var host = new ShellTestHost(
            AppSettings.Default with { Theme = ThemeSelection.Light, HighContrast = false });
        var themeCommand = Assert.IsAssignableFrom<IAsyncRelayCommand>(
            host.Shell.Commands.Find("view.toggleTheme")!.Command);
        var contrastCommand = Assert.IsAssignableFrom<IAsyncRelayCommand>(
            host.Shell.Commands.Find("view.toggleHighContrast")!.Command);

        await themeCommand.ExecuteAsync(null);
        Assert.Equal(ThemeSelection.Dark, host.Settings.Current.Theme);
        Assert.Equal(ThemeSelection.Dark, host.SettingsStore.Saved!.Theme);

        await contrastCommand.ExecuteAsync(null);
        Assert.True(host.Settings.Current.HighContrast);
        Assert.Equal(ThemeSelection.Dark, host.Settings.Current.Theme);

        await contrastCommand.ExecuteAsync(null);
        Assert.False(host.Settings.Current.HighContrast);
        Assert.Equal(ThemeSelection.Dark, host.Settings.Current.Theme);
    }

    [Fact]
    public Task SystemToggleUsesTheResolvedEffectiveTheme() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var workspace = new TempWorkspace();
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
                var shell = host.Services.GetRequiredService<ShellViewModel>();
                var settings = host.Services.GetRequiredService<ISettingsService>();
                var applier = host.Services.GetRequiredService<IThemeApplier>();
                await settings.UpdateAsync(settings.Current with { Theme = ThemeSelection.System });
                var effective = applier.ResolveEffectiveTheme(ThemeSelection.System);
                var expected = ThemeToggle.NextTheme(ThemeSelection.System, effective);
                var command = Assert.IsAssignableFrom<IAsyncRelayCommand>(
                    shell.Commands.Find("view.toggleTheme")!.Command);

                await command.ExecuteAsync(null);

                Assert.Equal(expected, settings.Current.Theme);
                Assert.NotEqual(ThemeSelection.System, settings.Current.Theme);
            });
}
