// SPDX-License-Identifier: MIT

using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Matrix;
using Mocassin.App.ViewModels.Editors.Transitions.Chains;
using Mocassin.App.ViewModels.Editors.Transitions.Kmc;
using Mocassin.App.ViewModels.Editors.Transitions.Mmc;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Settings;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Editors.Matrix;
using Mocassin.App.Views.Viewer;
using Mocassin.App.Views.Editors.Transitions.Preview;
using Mocassin.App.Views.Shell;
using Mocassin.Core.Diagnostics;

namespace Mocassin.App.Tests.Visual;

/// <summary>
/// Light, dark, and high-contrast captures of the 24B slice-2 chain builder and its read-only matrix preview.
/// </summary>
[Trait("Tier", "PR-medium")]
public sealed class TransitionScreenshotTests
{
    private const string regenerateVariable = "MOCASSIN_REGENERATE_VISUAL_BASELINES";

    [Fact]
    public Task TheChainEditorHasVisualBaselines() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                if (!OperatingSystem.IsLinux())
                {
                    return;
                }

                await CaptureAsync("transition-chain-light", Light());
                await CaptureAsync("transition-chain-dark", Dark());
                await CaptureAsync("transition-chain-highcontrast", HighContrast());
                await CaptureAsync("transition-chain-matrix-light", Light(), scrollToMatrix: true);
                await CaptureAsync("transition-chain-matrix-dark", Dark(), scrollToMatrix: true);
                await CaptureAsync(
                    "transition-chain-matrix-highcontrast",
                    HighContrast(),
                    scrollToMatrix: true);
                await CaptureKmcAsync("kinetic-transition-light", Light());
                await CaptureKmcAsync("kinetic-transition-dark", Dark());
                await CaptureKmcAsync("kinetic-transition-highcontrast", HighContrast());
                await CaptureKmcAsync("kinetic-path-light", Light(), scrollToPath: true);
                await CaptureKmcAsync("kinetic-path-dark", Dark(), scrollToPath: true);
                await CaptureKmcAsync("kinetic-path-highcontrast", HighContrast(), scrollToPath: true);
                await CaptureMmcAsync("mmc-transition-light", Light());
                await CaptureMmcAsync("mmc-transition-dark", Dark());
                await CaptureMmcAsync("mmc-transition-highcontrast", HighContrast());
                await CaptureMmcAsync("mmc-matrix-light", Light(), scrollToMatrix: true);
                await CaptureMmcAsync("mmc-matrix-dark", Dark(), scrollToMatrix: true);
                await CaptureMmcAsync("mmc-matrix-highcontrast", HighContrast(), scrollToMatrix: true);
                await CaptureCompileAsync("kinetic-compile-light", Light());
                await CaptureCompileAsync("kinetic-compile-dark", Dark());
                await CaptureCompileAsync("kinetic-compile-highcontrast", HighContrast());
            });


    [Fact]
    public Task HighlightedCellsUseTheSelectedTextRoleInHighContrast() =>
        HeadlessSession.DispatchAsync(
            () =>
            {
                using var appearance = new ApplicationAppearance();
                appearance.Apply(HighContrast());
                var matrix = new MatrixViewModel();
                matrix.Set(
                    "Position 1",
                    "High-contrast matrix",
                    "Donor \\ Acceptor",
                    ["A"],
                    [new MatrixRowViewModel("A", [
                        new MatrixCellViewModel("1", null, MatrixCellState.Highlighted, "A to A: 1"),
                    ])]);
                var control = new MatrixControl { DataContext = matrix };
                var window = new Window { Width = 400, Height = 300, Content = control };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var cell = control.GetVisualDescendants().OfType<TextBlock>()
                        .Single(block => block.Text == "1");
                    Assert.Equal(Color.Parse("#FFD700"), Assert.IsType<SolidColorBrush>(cell.Background).Color);
                    Assert.Equal(Color.Parse("#000000"), Assert.IsType<SolidColorBrush>(cell.Foreground).Color);
                }
                finally
                {
                    window.Close();
                }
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

    private static async Task CaptureAsync(string name, AppSettings settings, bool scrollToMatrix = false)
    {
        using var appearance = new ApplicationAppearance();
        using var workspace = new TempWorkspace();
        using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
        var window = host.Services.GetRequiredService<ShellWindow>();
        appearance.Apply(settings);
        window.Width = 1280;
        window.Height = 900;
        window.Show();
        HeadlessSession.Pump(window);
        try
        {
            var shell = Assert.IsType<ShellViewModel>(window.DataContext);
            var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "vehicle5.mocprj");
            shell.Workspace.Add(entry);
            HeadlessSession.Pump(window);
            Assert.True(await shell.Navigation.NavigateToAsync(
                new ModelPath(ModelEditorDomains.Chain, Guid.Empty),
                NavigationIntent.Activate));
            HeadlessSession.Pump(window);

            var document = Assert.IsType<ModelEditorDocumentViewModel>(shell.Documents.ActiveDocument);
            var editor = Assert.IsType<TransitionChainEditorViewModel>(document.Editor);
            var chain = entry.Project.Chains.Single(candidate => candidate.Name == "Vehicle5");
            Assert.True(editor.RequestSelection(chain.Id.Value));
            HeadlessSession.Pump(window);
            var detail = Assert.IsType<TransitionChainDetailViewModel>(editor.Detail);
            Assert.True(detail.HasMatrices, detail.MatrixExplanation);

            if (scrollToMatrix)
            {
                var scroll = window.GetVisualDescendants().OfType<ScrollViewer>()
                    .First(candidate => candidate.Name == "detailScroll");
                scroll.ScrollToEnd();
                HeadlessSession.Pump(window);
            }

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


    private static async Task CaptureKmcAsync(
        string name,
        AppSettings settings,
        bool scrollToPath = false)
    {
        using var appearance = new ApplicationAppearance();
        using var workspace = new TempWorkspace();
        using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
        var window = host.Services.GetRequiredService<ShellWindow>();
        appearance.Apply(settings);
        window.Width = 1280;
        window.Height = 900;
        window.Show();
        HeadlessSession.Pump(window);
        try
        {
            var shell = Assert.IsType<ShellViewModel>(window.DataContext);
            var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
            shell.Workspace.Add(entry);
            HeadlessSession.Pump(window);
            Assert.True(await shell.Navigation.NavigateToAsync(
                new ModelPath(ModelEditorDomains.KineticTransition, Guid.Empty),
                NavigationIntent.Activate));
            HeadlessSession.Pump(window);

            var document = Assert.IsType<ModelEditorDocumentViewModel>(shell.Documents.ActiveDocument);
            var editor = Assert.IsType<KineticTransitionEditorViewModel>(document.Editor);
            var transition = entry.Project.KineticTransitions.Single();
            Assert.True(editor.RequestSelection(transition.Id.Value));
            HeadlessSession.Pump(window);
            var detail = Assert.IsType<KineticTransitionDetailViewModel>(editor.Detail);
            Assert.True(detail.HasProjection);

            if (scrollToPath)
            {
                var projection = window.GetVisualDescendants().OfType<ViewerControl>().Single();
                projection.BringIntoView();
                HeadlessSession.Pump(window);
            }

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


    private static async Task CaptureMmcAsync(
        string name,
        AppSettings settings,
        bool scrollToMatrix = false)
    {
        using var appearance = new ApplicationAppearance();
        using var workspace = new TempWorkspace();
        using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
        var window = host.Services.GetRequiredService<ShellWindow>();
        appearance.Apply(settings);
        window.Width = 1280;
        window.Height = 900;
        window.Show();
        HeadlessSession.Pump(window);
        try
        {
            var shell = Assert.IsType<ShellViewModel>(window.DataContext);
            var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-mmc.mocprj");
            shell.Workspace.Add(entry);
            HeadlessSession.Pump(window);
            Assert.True(await shell.Navigation.NavigateToAsync(
                new ModelPath(ModelEditorDomains.MetropolisTransition, Guid.Empty),
                NavigationIntent.Activate));
            HeadlessSession.Pump(window);

            var document = Assert.IsType<ModelEditorDocumentViewModel>(shell.Documents.ActiveDocument);
            var editor = Assert.IsType<MetropolisTransitionEditorViewModel>(document.Editor);
            var transition = entry.Project.MetropolisTransitions.Single();
            Assert.True(editor.RequestSelection(transition.Id.Value));
            HeadlessSession.Pump(window);
            var detail = Assert.IsType<MetropolisTransitionDetailViewModel>(editor.Detail);
            Assert.True(detail.HasMatrices);

            if (scrollToMatrix)
            {
                var matrix = window.GetVisualDescendants().OfType<MatrixControl>().First();
                matrix.BringIntoView();
                HeadlessSession.Pump(window);
            }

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


    private static async Task CaptureCompileAsync(string name, AppSettings settings)
    {
        using var appearance = new ApplicationAppearance();
        using var workspace = new TempWorkspace();
        using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
        var window = host.Services.GetRequiredService<ShellWindow>();
        appearance.Apply(settings);
        window.Width = 1280;
        window.Height = 900;
        window.Show();
        HeadlessSession.Pump(window);
        try
        {
            var shell = Assert.IsType<ShellViewModel>(window.DataContext);
            var entry = await ProjectFixtures.LoadAsync("samples", "simulations", "ceria-kmc.mocprj");
            shell.Workspace.Add(entry);
            HeadlessSession.Pump(window);
            Assert.True(await shell.Navigation.NavigateToAsync(
                new ModelPath(ModelEditorDomains.KineticTransition, Guid.Empty),
                NavigationIntent.Activate));
            HeadlessSession.Pump(window);

            var document = Assert.IsType<ModelEditorDocumentViewModel>(shell.Documents.ActiveDocument);
            var editor = Assert.IsType<KineticTransitionEditorViewModel>(document.Editor);
            var transition = entry.Project.KineticTransitions.Single();
            Assert.True(editor.RequestSelection(transition.Id.Value));
            HeadlessSession.Pump(window);
            var detail = Assert.IsType<KineticTransitionDetailViewModel>(editor.Detail);
            var panel = detail.CompilePreview;
            Assert.NotNull(panel);
            await panel.RunCommand.ExecuteAsync(null);
            Assert.True(panel.HasPreview);
            var view = window.GetVisualDescendants().OfType<TransitionCompilePreviewPanelView>().Single();
            view.BringIntoView();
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
