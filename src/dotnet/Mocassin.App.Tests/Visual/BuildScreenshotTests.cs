// SPDX-License-Identifier: MIT

using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Build;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Settings;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Editors.Build;
using Mocassin.App.Views.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Project;

namespace Mocassin.App.Tests.Visual;

[Trait("Tier", "PR-medium")]
public sealed class BuildScreenshotTests
{
    private const string regenerateVariable = "MOCASSIN_REGENERATE_VISUAL_BASELINES";

    [Fact]
    public Task TheBuildWorkspaceHasVisualBaselines() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                if (!OperatingSystem.IsLinux())
                {
                    return;
                }

                foreach (var (name, settings, width, height) in new[]
                {
                    ("build-workspace-light", new AppSettings { Theme = ThemeSelection.Light }, 1280d, 900d),
                    ("build-workspace-dark", new AppSettings { Theme = ThemeSelection.Dark }, 1280d, 900d),
                    (
                        "build-workspace-highcontrast",
                        new AppSettings
                        {
                            Theme = ThemeSelection.Dark,
                            HighContrast = true,
                            Density = Density.Compact,
                            ReduceMotion = true,
                        },
                        1280d,
                        900d),
                    ("build-workspace-narrow-light", new AppSettings { Theme = ThemeSelection.Light }, 760d, 900d),
                })
                {
                    await CaptureWorkspaceAsync(name, settings, width, height);
                }
            });

    [Fact]
    public Task TheBuildResultAndRecoveryHaveVisualBaselines() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                if (!OperatingSystem.IsLinux())
                {
                    return;
                }

                await CaptureResultAsync();
                await CaptureRecoveryAsync();
            });

    private static async Task CaptureWorkspaceAsync(string name, AppSettings settings, double width, double height)
    {
        using var workspace = new TempWorkspace();
        using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Combine("appdata") });
        using var appearance = new ApplicationAppearance();
        var window = host.Services.GetRequiredService<ShellWindow>();
        appearance.Apply(settings);
        window.Width = width;
        window.Height = height;
        window.Show();
        HeadlessSession.Pump(window);
        try
        {
            var shell = Assert.IsType<ShellViewModel>(window.DataContext);
            var entry = await LoadWarningFixtureAsync(workspace, mutate: null);
            shell.Workspace.Add(entry);
            HeadlessSession.Pump(window);
            Assert.True(await shell.Navigation.NavigateToAsync(
                new ModelPath(ModelEditorDomains.BuildTemplate, entry.Id),
                NavigationIntent.Activate));
            HeadlessSession.Pump(window);
            Assert.Contains(window.GetVisualDescendants(), visual => visual is BuildWorkspaceDocumentView);
            Assert.DoesNotContain(
                window.GetVisualDescendants().OfType<TextBlock>(),
                block => (block.Text ?? string.Empty).Contains("View not found", StringComparison.Ordinal));
            SaveOrCompare(name, window);
        }
        finally
        {
            window.Close();
        }
    }

    private static async Task CaptureResultAsync()
    {
        using var workspace = new TempWorkspace();
        using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Combine("appdata") });
        using var appearance = new ApplicationAppearance();
        var window = host.Services.GetRequiredService<ShellWindow>();
        appearance.Apply(new AppSettings { Theme = ThemeSelection.Light });
        window.Width = 1280;
        window.Height = 900;
        window.Show();
        HeadlessSession.Pump(window);
        try
        {
            var shell = Assert.IsType<ShellViewModel>(window.DataContext);
            var entry = await LoadWarningFixtureAsync(workspace, mutate: null);
            shell.Workspace.Add(entry);
            HeadlessSession.Pump(window);
            Assert.True(await shell.Navigation.NavigateToAsync(
                new ModelPath(ModelEditorDomains.BuildTemplate, entry.Id),
                NavigationIntent.Activate));
            HeadlessSession.Pump(window);
            var document = Assert.IsType<BuildWorkspaceDocumentViewModel>(shell.Documents.ActiveDocument);
            document.Build.OutputPath = workspace.Combine("capture.msl");
            await document.Build.BuildAsync();
            document.Build.SelectSection(BuildWorkspaceSection.Build);
            HeadlessSession.Pump(window);
            Assert.Equal("Succeeded", document.Build.Result.OutcomeText);
            Assert.NotEmpty(document.Build.JobTable.Rows);
            SaveOrCompare("build-result-jobtable-light", window);
        }
        finally
        {
            window.Close();
        }
    }

    private static async Task CaptureRecoveryAsync()
    {
        using var workspace = new TempWorkspace();
        using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Combine("appdata") });
        using var appearance = new ApplicationAppearance();
        var window = host.Services.GetRequiredService<ShellWindow>();
        appearance.Apply(new AppSettings { Theme = ThemeSelection.Light });
        window.Width = 1280;
        window.Height = 900;
        window.Show();
        HeadlessSession.Pump(window);
        try
        {
            var shell = Assert.IsType<ShellViewModel>(window.DataContext);
            var entry = await LoadWarningFixtureAsync(
                workspace,
                project => project with
                {
                    BuildTemplates = [project.BuildTemplates[0] with { Name = " ", OutputName = "../bad" }],
                });
            shell.Workspace.Add(entry);
            HeadlessSession.Pump(window);
            Assert.True(await shell.Navigation.NavigateToAsync(
                new ModelPath(ModelEditorDomains.BuildTemplate, entry.Id),
                NavigationIntent.Activate));
            HeadlessSession.Pump(window);
            var document = Assert.IsType<BuildWorkspaceDocumentViewModel>(shell.Documents.ActiveDocument);
            Assert.True(document.Build.IsRecoveryMode);
            Assert.True(document.Build.RecoveryBannerVisible);
            SaveOrCompare("build-recovery-light", window);
        }
        finally
        {
            window.Close();
        }
    }

    private static async Task<ProjectWorkspaceEntry> LoadWarningFixtureAsync(
        TempWorkspace workspace,
        Func<Project, Project>? mutate)
    {
        var path = workspace.Combine("capture.mocprj");
        var source = RepositoryPaths.Combine("tests", "contracts", "project-parameterization-warning.mocprj");
        var project = ProjectJson.Deserialize(await File.ReadAllBytesAsync(source));
        project = mutate is null ? project : mutate(project);
        await File.WriteAllTextAsync(path, ProjectJson.Serialize(project, indented: false));
        return new ProjectWorkspaceEntry(project, path);
    }

    private static void SaveOrCompare(string name, Window window)
    {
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
        using var expected = new Bitmap(path);
        using var stream = new MemoryStream();
        frame.Save(stream, PngBitmapEncoderOptions.Default);
        stream.Position = 0;
        using var actual = new Bitmap(stream);
        Assert.Equal(expected.PixelSize, actual.PixelSize);
        Assert.InRange(ChangedPixels(expected, actual), 0, expected.PixelSize.Width * expected.PixelSize.Height / 20);
    }

    private static int ChangedPixels(Bitmap expected, Bitmap actual)
    {
        var width = expected.PixelSize.Width;
        var height = expected.PixelSize.Height;
        var stride = width * 4;
        var a = CopyPixels(expected, stride);
        var b = CopyPixels(actual, stride);
        var changed = 0;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var offset = (y * stride) + (x * 4);
                if (Math.Abs(a[offset] - b[offset]) > 8 ||
                    Math.Abs(a[offset + 1] - b[offset + 1]) > 8 ||
                    Math.Abs(a[offset + 2] - b[offset + 2]) > 8)
                {
                    changed++;
                }
            }
        }

        return changed;
    }

    private static byte[] CopyPixels(Bitmap bitmap, int stride)
    {
        var size = stride * bitmap.PixelSize.Height;
        var pointer = Marshal.AllocHGlobal(size);
        try
        {
            bitmap.CopyPixels(new Avalonia.PixelRect(0, 0, bitmap.PixelSize.Width, bitmap.PixelSize.Height), pointer, size, stride);
            var bytes = new byte[size];
            Marshal.Copy(pointer, bytes, 0, size);
            return bytes;
        }
        finally
        {
            Marshal.FreeHGlobal(pointer);
        }
    }

    private static string BaselinePath(string name) =>
        RepositoryPaths.Combine("src", "dotnet", "Mocassin.App.Tests", "Visual", "Baselines", name + ".png");
}
