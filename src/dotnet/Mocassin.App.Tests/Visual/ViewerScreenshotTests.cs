// SPDX-License-Identifier: MIT

using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.Tests.Viewer;
using Mocassin.App.ViewModels.Settings;
using Mocassin.App.ViewModels.Viewer.Scene;
using Mocassin.App.Views.Platform;
using Mocassin.App.Views.Viewer;
using Mocassin.App.Views.Viewer.Document;
using Mocassin.Rendering.Backend;

namespace Mocassin.App.Tests.Visual;

/// <summary>
/// Headless software-renderer baselines for the full viewer and embedded viewer preview.
/// </summary>
[Trait("Tier", "PR-medium")]
public sealed class ViewerScreenshotTests
{
    private const string regenerateVariable = "MOCASSIN_REGENERATE_VISUAL_BASELINES";

    [Fact]
    public Task FullViewerHasLightDarkHighContrastAndNarrowBaselines() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                if (!OperatingSystem.IsLinux())
                {
                    return;
                }

                foreach (var (name, settings, width, height) in new[]
                {
                    ("viewer-light", new AppSettings { Theme = ThemeSelection.Light }, 1000d, 700d),
                    ("viewer-dark", new AppSettings { Theme = ThemeSelection.Dark }, 1000d, 700d),
                    (
                        "viewer-highcontrast",
                        new AppSettings
                        {
                            Theme = ThemeSelection.Dark,
                            HighContrast = true,
                            Density = Density.Compact,
                            ReduceMotion = true,
                        },
                        1000d,
                        700d),
                    ("viewer-narrow-light", new AppSettings { Theme = ThemeSelection.Light }, 720d, 700d),
                })
                {
                    await CaptureFullAsync(name, settings, width, height);
                }
            });

    [Fact]
    public Task EmbeddedPreviewHasHeadlessSoftwareBaseline() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                if (!OperatingSystem.IsLinux())
                {
                    return;
                }

                var entry = await ProjectFixtures.LoadCeriaAsync();
                var request = ViewerTestSupport.ProjectRequest(
                    entry,
                    ViewerScenePresentation.Embedded with
                    {
                        ShowTransitions = false,
                        ShowPairs = false,
                        ShowClusters = false,
                    });
                var instance = ViewerTestSupport.CreateLoadedInstance(entry, request);
                var card = new Border
                {
                    Width = 360,
                    Height = 260,
                    Child = new ViewerControl { DataContext = instance },
                };
                var window = new Window { Width = 380, Height = 280, Content = card };
                using var appearance = new ApplicationAppearance();
                try
                {
                    using var forced = ForceSoftware();
                    appearance.Apply(new AppSettings { Theme = ThemeSelection.Light });
                    window.Show();
                    HeadlessSession.Pump(window);
                    HeadlessSession.Pump(window);
                    using var frame = window.CaptureRenderedFrame()
                        ?? throw new InvalidOperationException("The headless embedded viewer did not produce a frame.");
                    SaveOrCompare("viewer-embedded-light", frame);
                }
                finally
                {
                    window.Close();
                    instance.Dispose();
                }
            });

    private static async Task CaptureFullAsync(string name, AppSettings settings, double width, double height)
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var document = ViewerTestSupport.CreateDocument(entry);
        await document.EnsureInitializedAsync();
        var view = new ViewerDocumentView { DataContext = document };
        var window = new Window { Width = width, Height = height, Content = view };
        using var appearance = new ApplicationAppearance();
        try
        {
            using var forced = ForceSoftware();
            appearance.Apply(settings);
            window.Show();
            HeadlessSession.Pump(window);
            HeadlessSession.Pump(window);
            using var frame = window.CaptureRenderedFrame()
                ?? throw new InvalidOperationException("The headless full viewer did not produce a frame.");
            SaveOrCompare(name, frame);
        }
        finally
        {
            window.Close();
            document.Dispose();
        }
    }

    private static Reset ForceSoftware()
    {
        AvaloniaRenderWindowRegistry.ForceSoftwareForTests = true;
        AvaloniaRenderWindowRegistry.PlatformOverrideForTests = RenderSurfacePlatform.Headless;
        return new Reset();
    }

    private static void SaveOrCompare(string name, WriteableBitmap frame)
    {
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
        var width = expected.PixelSize.Width;
        var height = expected.PixelSize.Height;
        var stride = width * 4;
        var expectedPixels = CopyPixels(expected, stride);
        var actualPixels = CopyPixels(actual, stride);
        var changed = 0;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var offset = (y * stride) + (x * 4);
                if (Math.Abs(expectedPixels[offset] - actualPixels[offset]) > 8 ||
                    Math.Abs(expectedPixels[offset + 1] - actualPixels[offset + 1]) > 8 ||
                    Math.Abs(expectedPixels[offset + 2] - actualPixels[offset + 2]) > 8)
                {
                    changed++;
                }
            }
        }

        Assert.True(
            changed <= (width * height) / 20,
            $"The {Path.GetFileName(path)} screenshot changed in {changed} pixels (>{(width * height) / 20}).");
    }

    private static byte[] CopyPixels(Bitmap bitmap, int stride)
    {
        var size = stride * bitmap.PixelSize.Height;
        var pointer = Marshal.AllocHGlobal(size);
        try
        {
            bitmap.CopyPixels(
                new PixelRect(0, 0, bitmap.PixelSize.Width, bitmap.PixelSize.Height),
                pointer,
                size,
                stride);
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

    private sealed class Reset : IDisposable
    {
        public void Dispose()
        {
            AvaloniaRenderWindowRegistry.ForceSoftwareForTests = false;
            AvaloniaRenderWindowRegistry.PlatformOverrideForTests = null;
        }
    }
}
