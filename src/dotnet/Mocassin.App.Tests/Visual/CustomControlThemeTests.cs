// SPDX-License-Identifier: MIT

using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Media;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors.Energy;
using Mocassin.App.ViewModels.Editors.Energy.Clusters;
using Mocassin.App.ViewModels.Editors.Sites;
using Mocassin.App.ViewModels.Editors.Transitions.Kmc;
using Mocassin.App.ViewModels.Settings;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Editors.Energy;
using Mocassin.App.Views.Editors.Energy.Clusters;
using Mocassin.App.Views.Editors.Sites;
using Mocassin.App.Views.Editors.Transitions.Kmc;
using Mocassin.App.Views.Theming;
using Mocassin.Packages.Energy;
using Mocassin.Symmetry.Energy;
using Mocassin.Symmetry.Structure;
using Mocassin.Symmetry.Transitions;

namespace Mocassin.App.Tests.Visual;

/// <summary>
/// Pins theme resolution and the coalesced light/dark/high-contrast refresh for the custom code-behind controls.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class CustomControlThemeTests
{
    private static readonly AppSettings lightTheme = new() { Theme = ThemeSelection.Light };
    private static readonly AppSettings darkTheme = new() { Theme = ThemeSelection.Dark };
    private static readonly AppSettings highContrastTheme = new()
    {
        Theme = ThemeSelection.Dark,
        HighContrast = true,
        Density = Density.Compact,
        ReduceMotion = true,
    };

    [Fact]
    public Task AllCustomDrawingControlsRefreshOnHighContrastToggleAfterRealization() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                await AssertRingRefreshesAsync();
                await AssertClusterPreviewRefreshesAsync();
                await AssertKineticProjectionRefreshesAsync();
                await AssertSiteProjectionRefreshesAsync();
            });

    private static async Task AssertRingRefreshesAsync()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = new EnergyStableEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            new EnergyPreviewService(),
            new EnergyGeometryPreviewService(),
            new EnergyGeometryValidator());
        editor.Stable.SelectedDiagramSite = editor.Stable.DiagramSites.First();
        editor.Stable.RefreshPreviewNow();
        var ring = editor.Stable.Ring;
        Assert.True(ring.HasData);
        var point = ring.Points.First(candidate => !candidate.IsFilteredBySelection);
        var maxDistance = Math.Max(ring.Cutoff, ring.Rings.Count == 0 ? 1d : ring.Rings.Max(static candidate => candidate.Distance));
        var center = new Point(120d, 120d);
        var radius = 120d - 18d;
        var pointRadius = radius * Math.Clamp(point.Distance / maxDistance, 0d, 1d);
        var radians = point.AngleDegrees * Math.PI / 180d;
        var sample = new Point(
            center.X + (pointRadius * Math.Cos(radians)),
            center.Y + (pointRadius * Math.Sin(radians)));

        new AvaloniaThemeApplier().Apply(lightTheme);
        var control = new EnergyRingDiagramControl { DataContext = ring, Width = 240d, Height = 240d };
        var window = new Window { Width = 240d, Height = 240d, Content = control };
        window.Show();
        HeadlessSession.Pump(window);
        try
        {
            AssertPixel(window, sample, "#6F6F6F");
            new AvaloniaThemeApplier().Apply(darkTheme);
            HeadlessSession.Pump(window);
            AssertPixel(window, sample, "#9D9D9D");
            new AvaloniaThemeApplier().Apply(highContrastTheme);
            HeadlessSession.Pump(window);
            AssertPixel(window, sample, "#E0E0E0");
            new AvaloniaThemeApplier().Apply(darkTheme);
            HeadlessSession.Pump(window);
            AssertPixel(window, sample, "#9D9D9D");
            new AvaloniaThemeApplier().Apply(lightTheme);
            HeadlessSession.Pump(window);
            AssertPixel(window, sample, "#6F6F6F");
        }
        finally
        {
            window.Close();
        }
    }

    private static async Task AssertClusterPreviewRefreshesAsync()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = new EnergyClustersEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            new EnergyPreviewService(),
            new EnergyGeometryPreviewService(),
            new EnergyGeometryValidator(),
            TimeProvider.System,
            new InlineUiDispatcher(),
            new EnergyCompilePreviewSource(new EnergyCompilePreviewService()),
            new EnergyPreviewController(),
            new ProjectDocumentHasher());
        var cluster = entry.Project.Model.Clusters.Single();
        Assert.True(editor.RequestSelection(cluster.Id.Value));
        var detail = Assert.IsType<ClusterDetailViewModel>(editor.Detail);
        detail.RefreshPreviewNow();
        var preview = detail.MiniPreview;
        Assert.True(preview.HasData);
        var centerPoint = preview.Points.First(candidate => candidate.Glyph == "●");
        var sample = new Point(centerPoint.X, centerPoint.Y);

        new AvaloniaThemeApplier().Apply(lightTheme);
        var control = new ClusterMiniPreviewControl { DataContext = preview, Width = 300d, Height = 300d };
        var window = new Window { Width = 300d, Height = 300d, Content = control };
        window.Show();
        HeadlessSession.Pump(window);
        try
        {
            AssertPixel(window, sample, "#6F6F6F");
            new AvaloniaThemeApplier().Apply(darkTheme);
            HeadlessSession.Pump(window);
            AssertPixel(window, sample, "#9D9D9D");
            new AvaloniaThemeApplier().Apply(highContrastTheme);
            HeadlessSession.Pump(window);
            AssertPixel(window, sample, "#E0E0E0");
            new AvaloniaThemeApplier().Apply(darkTheme);
            HeadlessSession.Pump(window);
            AssertPixel(window, sample, "#9D9D9D");
            new AvaloniaThemeApplier().Apply(lightTheme);
            HeadlessSession.Pump(window);
            AssertPixel(window, sample, "#6F6F6F");
        }
        finally
        {
            window.Close();
        }
    }

    private static async Task AssertKineticProjectionRefreshesAsync()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        using var editor = new KineticTransitionEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            new TransitionPreviewService(),
            new TransitionPathValidator());
        var transition = entry.Project.KineticTransitions.Single();
        Assert.True(editor.RequestSelection(transition.Id.Value));
        var detail = Assert.IsType<KineticTransitionDetailViewModel>(editor.Detail);
        Assert.True(detail.HasProjection);

        new AvaloniaThemeApplier().Apply(lightTheme);
        var control = new KineticPathProjectionControl { DataContext = detail };
        var window = new Window { Width = 300d, Height = 300d, Content = control };
        window.Show();
        HeadlessSession.Pump(window);
        try
        {
            AssertKineticColors(control, "#007ACC", "#E0E0E0", "#1F1F1F");
            new AvaloniaThemeApplier().Apply(darkTheme);
            HeadlessSession.Pump(window);
            AssertKineticColors(control, "#007ACC", "#3C3C3C", "#FFFFFF");
            new AvaloniaThemeApplier().Apply(highContrastTheme);
            HeadlessSession.Pump(window);
            AssertKineticColors(control, "#FFD700", "#FFD700", "#FFFFFF");
            new AvaloniaThemeApplier().Apply(darkTheme);
            HeadlessSession.Pump(window);
            AssertKineticColors(control, "#007ACC", "#3C3C3C", "#FFFFFF");
            new AvaloniaThemeApplier().Apply(lightTheme);
            HeadlessSession.Pump(window);
            AssertKineticColors(control, "#007ACC", "#E0E0E0", "#1F1F1F");
        }
        finally
        {
            window.Close();
        }
    }

    private static async Task AssertSiteProjectionRefreshesAsync()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = new SitesEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            new StructurePreviewService(),
            new StructureValidator());
        var site = entry.Project.Structure.Sites.First(candidate => candidate.Name == "O");
        Assert.True(editor.RequestSelection(site.Id.Value));
        var detail = Assert.IsType<CellSiteDetailViewModel>(editor.Detail);
        var selected = detail.ProjectionPoints.First(point => point.IsSelectedOrbit);
        var other = detail.ProjectionPoints.First(point => !point.IsSelectedOrbit);
        var selectedIndex = detail.ProjectionPoints.IndexOf(selected);

        new AvaloniaThemeApplier().Apply(lightTheme);
        var control = new CellSiteProjectionControl { DataContext = detail };
        var window = new Window { Width = 300d, Height = 300d, Content = control };
        window.Show();
        HeadlessSession.Pump(window);
        try
        {
            var otherIndex = detail.ProjectionPoints.IndexOf(other);
            AssertSiteProjectionColors(control, detail, selectedIndex, otherIndex, "#007ACC", "#6F6F6F");
            Assert.Contains("plane", AutomationProperties.GetHelpText(control), StringComparison.OrdinalIgnoreCase);

            new AvaloniaThemeApplier().Apply(darkTheme);
            HeadlessSession.Pump(window);
            AssertSiteProjectionColors(control, detail, selectedIndex, otherIndex, "#007ACC", "#9D9D9D");
            new AvaloniaThemeApplier().Apply(highContrastTheme);
            HeadlessSession.Pump(window);
            AssertSiteProjectionColors(control, detail, selectedIndex, otherIndex, "#FFD700", "#E0E0E0");
            new AvaloniaThemeApplier().Apply(darkTheme);
            HeadlessSession.Pump(window);
            AssertSiteProjectionColors(control, detail, selectedIndex, otherIndex, "#007ACC", "#9D9D9D");
            new AvaloniaThemeApplier().Apply(lightTheme);
            HeadlessSession.Pump(window);
            AssertSiteProjectionColors(control, detail, selectedIndex, otherIndex, "#007ACC", "#6F6F6F");
        }
        finally
        {
            window.Close();
        }
    }

    private static void AssertKineticColors(
        KineticPathProjectionControl control,
        string fill,
        string stroke,
        string labelForeground)
    {
        var dot = control.Children.OfType<Ellipse>().First();
        AssertColor(fill, dot.Fill);
        AssertColor(stroke, dot.Stroke);
        var label = control.Children.OfType<TextBlock>().First();
        AssertColor(labelForeground, label.Foreground);
    }

    private static void AssertSiteProjectionColors(
        CellSiteProjectionControl control,
        CellSiteDetailViewModel detail,
        int selectedIndex,
        int otherIndex,
        string selectedFill,
        string otherFill)
    {
        var dots = control.Children.OfType<Ellipse>().ToArray();
        Assert.Equal(detail.ProjectionPoints.Count, dots.Length);
        AssertColor(selectedFill, dots[selectedIndex].Fill);
        AssertColor(otherFill, dots[otherIndex].Fill);
        Assert.True(dots[selectedIndex].Width > dots[otherIndex].Width);
    }

    private static void AssertPixel(Window window, Point logicalPoint, string expected)
    {
        using var frame = window.CaptureRenderedFrame()
            ?? throw new InvalidOperationException("The headless window did not produce a frame.");
        var scaleX = frame.PixelSize.Width / window.Bounds.Width;
        var scaleY = frame.PixelSize.Height / window.Bounds.Height;
        var x = Math.Clamp((int)Math.Round(logicalPoint.X * scaleX), 0, frame.PixelSize.Width - 1);
        var y = Math.Clamp((int)Math.Round(logicalPoint.Y * scaleY), 0, frame.PixelSize.Height - 1);
        var pointer = Marshal.AllocHGlobal(4);
        try
        {
            frame.CopyPixels(new PixelRect(x, y, 1, 1), pointer, 4, 4);
            var bytes = new byte[4];
            Marshal.Copy(pointer, bytes, 0, 4);
            var actual = $"#{bytes[2]:X2}{bytes[1]:X2}{bytes[0]:X2}";
            Assert.True(
                string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase),
                $"Pixel at ({x},{y}) was {actual} (BGRA {bytes[0]},{bytes[1]},{bytes[2]},{bytes[3]}), expected {expected}.");
        }
        finally
        {
            Marshal.FreeHGlobal(pointer);
        }
    }

    private static void AssertColor(string expected, IBrush? actual)
    {
        var color = Assert.IsAssignableFrom<ISolidColorBrush>(actual).Color;
        Assert.Equal(Color.Parse(expected), color);
    }
}
