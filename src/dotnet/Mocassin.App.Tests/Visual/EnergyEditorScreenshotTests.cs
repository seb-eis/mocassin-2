// SPDX-License-Identifier: MIT

using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using Avalonia.Media.Imaging;
using Microsoft.Extensions.DependencyInjection;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Energy;
using Mocassin.App.ViewModels.Editors.Energy.Clusters;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Settings;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Shell;
using Mocassin.Core.Diagnostics;

namespace Mocassin.App.Tests.Visual;

/// <summary>
/// Light, dark, and high-contrast captures of the 25A1/25A2 energy editors, with content and pixel-similarity checks.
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
                await CaptureAsync(
                    "energy-stable-filter-light",
                    Light(),
                    ModelEditorDomains.StableEnvironment,
                    configureFilter: true);
                await CaptureAsync(
                    "energy-stable-advisory-light",
                    Light(),
                    ModelEditorDomains.StableEnvironment,
                    scrollToCost: true);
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
                await CaptureAsync(
                    "energy-unstable-narrow-light",
                    Light(),
                    ModelEditorDomains.UnstableEnvironment,
                    width: 760,
                    height: 900);
                await CaptureAsync("energy-cluster-light", Light(), ModelEditorDomains.Cluster);
                await CaptureAsync("energy-cluster-dark", Dark(), ModelEditorDomains.Cluster);
                await CaptureAsync(
                    "energy-cluster-highcontrast",
                    HighContrast(),
                    ModelEditorDomains.Cluster);
                await CaptureAsync(
                    "energy-cluster-narrow-light",
                    Light(),
                    ModelEditorDomains.Cluster,
                    width: 760,
                    height: 900);
                await CaptureAsync(
                    "energy-cluster-compiled-light",
                    Light(),
                    ModelEditorDomains.Cluster,
                    scrollToCompiled: true);
                await CaptureAsync(
                    "parameterization-workspace-light",
                    Light(),
                    ModelEditorDomains.Parameterization,
                    width: 1280,
                    height: 900,
                    configureSiteEnergies: true);
                await CaptureAsync(
                    "parameterization-workspace-dark",
                    Dark(),
                    ModelEditorDomains.Parameterization,
                    width: 1280,
                    height: 900,
                    configureSiteEnergies: true);
                await CaptureAsync(
                    "parameterization-workspace-highcontrast",
                    HighContrast(),
                    ModelEditorDomains.Parameterization,
                    width: 1280,
                    height: 900,
                    configureSiteEnergies: true);
                await CaptureAsync(
                    "parameterization-workspace-narrow-light",
                    Light(),
                    ModelEditorDomains.Parameterization,
                    width: 760,
                    height: 900,
                    configureSiteEnergies: true);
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
        double height = 900,
        bool configureFilter = false,
        bool scrollToCost = false,
        bool scrollToCompiled = false,
        bool configureSiteEnergies = false)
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
            var entry = await ProjectFixtures.LoadCeriaAsync();
            shell.Workspace.Add(entry);
            HeadlessSession.Pump(window);
            Assert.True(await shell.Navigation.NavigateToAsync(
                new ModelPath(domain, Guid.Empty),
                NavigationIntent.Activate));
            HeadlessSession.Pump(window);
            HeadlessSession.Pump(window);

            if (shell.Documents.ActiveDocument is EnergyStableEditorDocumentViewModel stableDocument)
            {
                var stable = stableDocument.Stable;
                if (configureFilter)
                {
                    ConfigureFilter(stable, entry.Project);
                }

                stable.Stable.SelectedDiagramSite ??= stable.Stable.DiagramSites.FirstOrDefault();
                stable.Stable.RefreshPreviewNow();
                HeadlessSession.Pump(window);
                Assert.True(
                    stable.Stable.Summary.PairImages > 0,
                    $"The stable preview is empty: {stable.Stable.Summary.DiagnosticsText}");
                Assert.True(stable.Stable.CostPreview.IsAvailable, stable.Stable.CostPreview.AvailabilityText);
                Assert.True(stable.Stable.CostPreview.PairImages > 0);
                if (scrollToCost)
                {
                    var scroll = window.GetVisualDescendants().OfType<ScrollViewer>()
                        .Single(candidate => candidate.Name == "formScroll");
                    scroll.ScrollToEnd();
                    HeadlessSession.Pump(window);
                }
            }
            else if (shell.Documents.ActiveDocument is ModelEditorDocumentViewModel unstableDocument
                && unstableDocument.Editor is EnergyUnstableEditorViewModel unstable)
            {
                var site = entry.Project.Structure.Sites.First(
                    candidate => candidate.Stability == Core.Model.Structure.SiteStability.Unstable);
                Assert.True(unstable.RequestSelection(site.Id.Value));
                HeadlessSession.Pump(window);
                var detail = Assert.IsType<UnstableEnvironmentDetailViewModel>(unstable.Detail);
                detail.RefreshPreviewNow();
                HeadlessSession.Pump(window);
                Assert.True(detail.SampledImages > 0, "The unstable sampled pair count is empty.");
                Assert.True(detail.ShellSummary.HasData, "The unstable radial shell is empty.");
                Assert.True(detail.EmbeddedViewer.HasScene);
            }
            else if (shell.Documents.ActiveDocument is ModelEditorDocumentViewModel siteDocument
                && siteDocument.Editor is Mocassin.App.ViewModels.Editors.Parameterization.ParameterizationWorkspaceEditorViewModel siteWorkspace)
            {
                var template = Assert.Single(entry.Project.Parameterizations);
                Assert.True(siteWorkspace.RequestSelection(template.Id.Value));
                var detail = Assert.IsType<Mocassin.App.ViewModels.Editors.Parameterization.ParameterizationTemplateDetailViewModel>(
                    siteWorkspace.Detail);
                var oSite = entry.Project.Structure.Sites.Single(site => site.Name == "O");
                var oxygen = entry.Project.Particles.Single(particle => particle.Name == "O2-").Id;
                detail.SiteEnergies.Matrix.SelectSite(oSite.Id.Value, oxygen, focus: false);
                HeadlessSession.Pump(window);
            }
            else if (shell.Documents.ActiveDocument is ModelEditorDocumentViewModel clusterDocument
                && clusterDocument.Editor is EnergyClustersEditorViewModel clusterEditor)
            {
                var cluster = entry.Project.Model.Clusters.Single();
                Assert.True(clusterEditor.RequestSelection(cluster.Id.Value));
                HeadlessSession.Pump(window);
                var detail = Assert.IsType<ClusterDetailViewModel>(clusterEditor.Detail);
                detail.RefreshPreviewNow();
                HeadlessSession.Pump(window);
                Assert.True(detail.EmbeddedViewer.HasScene, "The cluster mini preview is empty.");
                Assert.True(detail.PreviewSummary.HasData);
                Assert.True(detail.RawPermutationCount > 0, "The cluster permutation preview is empty.");
                Assert.True(detail.CompilePreview is not null, "The compiled preview panel is missing.");
                if (scrollToCompiled)
                {
                    var scroll = window.GetVisualDescendants().OfType<ScrollViewer>()
                        .Single(candidate => candidate.Name == "detailScroll");
                    scroll.ScrollToEnd();
                    HeadlessSession.Pump(window);
                }
            }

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
            AssertSimilar(path, frame);
        }
        finally
        {
            window.Close();
        }
    }

    private static void ConfigureFilter(
        EnergyStableEditorViewModel stable,
        Mocassin.Core.Project.Project project)
    {
        stable.Stable.SelectedDiagramSite = stable.Stable.DiagramSites.First();
        stable.Stable.RefreshPreviewNow();
        var center = stable.Stable.SelectedDiagramSite!.Value;
        var shell = new Mocassin.Symmetry.Energy.EnergyGeometryPreviewService()
            .TryCreateShell(project.Model, center, out _);
        var point = shell!.Points.First(candidate => candidate.SiteId != center);
        stable.Stable.Filters.AddCommand.Execute(null);
        var row = Assert.IsType<EnergyFilterRowViewModel>(stable.Stable.Filters.SelectedRow);
        row.StartText = (point.DistanceAngstrom - 0.01).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        row.EndText = (point.DistanceAngstrom + 0.01).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        row.SiteAPicker.Selected = row.SiteAPicker.FilteredOptions.First(option => option.Value == center);
        row.SiteBPicker.Selected = row.SiteBPicker.FilteredOptions.First(option => option.Value == point.SiteId);
        row.IsEnabled = false;
        stable.Stable.RefreshPreviewNow();
        Assert.Contains("removed by the selected filter", stable.Stable.ShellSummary.SummaryText, StringComparison.OrdinalIgnoreCase);
        Assert.True(stable.Stable.EmbeddedViewer.HasScene);
    }

    private static void AssertSimilar(string baselinePath, WriteableBitmap actual)
    {
        using var expected = new Bitmap(baselinePath);
        using var stream = new MemoryStream();
        actual.Save(stream, PngBitmapEncoderOptions.Default);
        stream.Position = 0;
        using var actualBitmap = new Bitmap(stream);
        Assert.Equal(expected.PixelSize, actualBitmap.PixelSize);
        var width = expected.PixelSize.Width;
        var height = expected.PixelSize.Height;
        var stride = width * 4;
        var expectedPixels = CopyPixels(expected, stride);
        var actualPixels = CopyPixels(actualBitmap, stride);
        var changed = 0;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var offset = (y * stride) + (x * 4);
                if (Math.Abs(expectedPixels[offset] - actualPixels[offset]) > 8
                    || Math.Abs(expectedPixels[offset + 1] - actualPixels[offset + 1]) > 8
                    || Math.Abs(expectedPixels[offset + 2] - actualPixels[offset + 2]) > 8)
                {
                    changed++;
                }
            }
        }

        var total = width * height;
        Assert.True(
            changed <= total / 20,
            $"The {Path.GetFileName(baselinePath)} screenshot changed in {changed} pixels (>{total / 20}).");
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
        RepositoryPaths.Combine(
            "src",
            "dotnet",
            "Mocassin.App.Tests",
            "Visual",
            "Baselines",
            name + ".png");
}
