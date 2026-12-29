// SPDX-License-Identifier: MIT

using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using Avalonia.Media.Imaging;
using Microsoft.Extensions.DependencyInjection;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.JobTemplates;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Settings;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Documents;
using Mocassin.App.Views.Shell;
using Mocassin.Core.Diagnostics;

namespace Mocassin.App.Tests.Visual;

[Trait("Tier", "PR-medium")]
public sealed class JobTemplateScreenshotTests
{
    private const string regenerateVariable = "MOCASSIN_REGENERATE_VISUAL_BASELINES";

    [Fact]
    public Task TheJobTemplateEditorHasVisualBaselines() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                if (!OperatingSystem.IsLinux())
                {
                    return;
                }

                foreach (var (name, settings, width, height) in new[]
                {
                    ("job-template-editor-light", new AppSettings { Theme = ThemeSelection.Light }, 1280d, 900d),
                    ("job-template-editor-dark", new AppSettings { Theme = ThemeSelection.Dark }, 1280d, 900d),
                    (
                        "job-template-editor-highcontrast",
                        new AppSettings
                        {
                            Theme = ThemeSelection.Dark,
                            HighContrast = true,
                            Density = Density.Compact,
                            ReduceMotion = true,
                        },
                        1280d,
                        900d),
                    ("job-template-editor-narrow-light", new AppSettings { Theme = ThemeSelection.Light }, 760d, 900d),
                })
                {
                    await CaptureAsync(name, settings, width, height);
                }
            });

    private static async Task CaptureAsync(string name, AppSettings settings, double width, double height)
    {
        using var workspace = new TempWorkspace();
        using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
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
            var entry = await ProjectFixtures.LoadAsync("samples", "jobs", "ceria-temperature-sweep.mocprj");
            shell.Workspace.Add(entry);
            HeadlessSession.Pump(window);
            Assert.True(await shell.Navigation.NavigateToAsync(
                new ModelPath(ModelEditorDomains.JobTemplate, Guid.Empty),
                NavigationIntent.Activate));
            HeadlessSession.Pump(window);
            var document = Assert.IsType<Mocassin.App.ViewModels.Documents.JobTemplateEditorDocumentViewModel>(
                shell.Documents.ActiveDocument);
            document.JobTemplates.SelectNode(JobTemplateNodeRef.Template(entry.Project.JobTemplates[0].Id));
            await document.JobTemplates.CompileAsync();
            await document.JobTemplates.RefreshPreviewNowAsync();
            HeadlessSession.Pump(window);
            Assert.Contains(
                window.GetVisualDescendants(),
                visual => visual is JobTemplateEditorDocumentView);
            Assert.DoesNotContain(
                window.GetVisualDescendants().OfType<TextBlock>(),
                block => (block.Text ?? string.Empty).Contains("View not found", StringComparison.Ordinal));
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
        finally
        {
            window.Close();
        }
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
