// SPDX-License-Identifier: MIT

using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Microsoft.Extensions.DependencyInjection;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Settings;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Shell;
using Mocassin.App.Views.Theming;
using Mocassin.Core.Diagnostics;

namespace Mocassin.App.Tests.Visual;

/// <summary>
/// Light, dark, and high-contrast captures of the 25A1 energy editors.
/// </summary>
[Trait("Tier", "PR-medium")]
public sealed class EnergyEditorScreenshotTests
{
    private const string regenerateVariable = "MOCASSIN_REGENERATE_VISUAL_BASELINES";

    [Fact]
    public Task TheEnergyEditorsHaveVisualBaselines() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                if (!OperatingSystem.IsLinux())
                {
                    return;
                }

                await CaptureAsync("energy-stable-light", Light(), ModelEditorDomains.StableEnvironment);
                await CaptureAsync("energy-stable-dark", Dark(), ModelEditorDomains.StableEnvironment);
                await CaptureAsync(
                    "energy-stable-highcontrast",
                    HighContrast(),
                    ModelEditorDomains.StableEnvironment);
                await CaptureAsync("energy-unstable-light", Light(), ModelEditorDomains.UnstableEnvironment);
                await CaptureAsync("energy-unstable-dark", Dark(), ModelEditorDomains.UnstableEnvironment);
                await CaptureAsync(
                    "energy-unstable-highcontrast",
                    HighContrast(),
                    ModelEditorDomains.UnstableEnvironment);
                await CaptureAsync(
                    "energy-stable-narrow-light",
                    Light(),
                    ModelEditorDomains.StableEnvironment,
                    width: 760,
                    height: 900);
            });

    private static AppSettings Light() => new() { Theme = ThemeSelection.Light };

    private static AppSettings Dark() => new() { Theme = ThemeSelection.Dark };

    private static AppSettings HighContrast() => new()
    {
        Theme = ThemeSelection.Dark,
        HighContrast = true,
        Density = Density.Compact,
        ReduceMotion = true,
    };

    private static async Task CaptureAsync(
        string name,
        AppSettings settings,
        string domain,
        double width = 1280,
        double height = 900)
    {
        using var workspace = new TempWorkspace();
        using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
        var window = host.Services.GetRequiredService<ShellWindow>();
        new AvaloniaThemeApplier().Apply(settings);
        window.Width = width;
        window.Height = height;
        window.Show();
        HeadlessSession.Pump(window);
        try
        {
            var shell = Assert.IsType<ShellViewModel>(window.DataContext);
            var entry = await ProjectFixtures.LoadCeriaAsync();
            shell.Workspace.Add(entry);
            HeadlessSession.Pump(window);
            Assert.True(await shell.Navigation.NavigateToAsync(
                new ModelPath(domain, Guid.Empty),
                NavigationIntent.Activate));
            HeadlessSession.Pump(window);
            HeadlessSession.Pump(window);

            using var frame = window.CaptureRenderedFrame()
                ?? throw new InvalidOperationException("The headless window did not produce a frame.");
            var path = BaselinePath(name);
            if (Environment.GetEnvironmentVariable(regenerateVariable) == "1")
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                frame.Save(path, PngBitmapEncoderOptions.Default);
                return;
            }

            Assert.True(File.Exists(path), $"Missing screenshot baseline {path}. Set {regenerateVariable}=1 to create it.");
            using var baseline = new Bitmap(path);
            Assert.Equal(baseline.PixelSize, frame.PixelSize);
        }
        finally
        {
            window.Close();
        }
    }

    private static string BaselinePath(string name) =>
        RepositoryPaths.Combine(
            "src",
            "dotnet",
            "Mocassin.App.Tests",
            "Visual",
            "Baselines",
            name + ".png");
}
