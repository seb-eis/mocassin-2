// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using Mocassin.App.Tests.Editors.Lattice;
using Mocassin.App.Tests.Editors.Lattice.Dopings;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors.Lattice;
using Mocassin.App.ViewModels.Settings;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Editors.Lattice;
using Mocassin.App.Views.Theming;

namespace Mocassin.App.Tests.Visual;

/// <summary>
/// Pins the shared editor heading line-height rule, the short visible labels with full accessible wording, and
/// the no-clipping sweep.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class EditorTypographyTests
{
    [Fact]
    public void EditorHeadingsUseTheSharedTitleLineHeightRule()
    {
        var editors = RepositoryPaths.Combine("src", "dotnet", "Mocassin.App.Views", "Editors");
        var violations = new List<string>();
        foreach (var file in Directory.EnumerateFiles(editors, "*.axaml", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            foreach (Match match in Regex.Matches(text, "<TextBlock\\b[^>]*>", RegexOptions.Singleline))
            {
                var tag = match.Value;
                if (!tag.Contains("Mocassin.TitleFontSize", StringComparison.Ordinal))
                {
                    continue;
                }

                var hasLineHeight = tag.Contains("Mocassin.TitleLineHeight", StringComparison.Ordinal)
                    || tag.Contains("Classes=\"heading", StringComparison.Ordinal);
                if (!hasLineHeight)
                {
                    violations.Add($"{Path.GetFileName(file)}: {tag.ReplaceLineEndings(" ")}");
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            "Editor TitleFontSize headings must use the heading style or TitleLineHeight:\n"
                + string.Join("\n", violations));
    }

    [Fact]
    public Task TheHeadingStyleDoesNotClipDescendersAtComfortableAndCompactScale() =>
        HeadlessSession.DispatchAsync(
            () =>
            {
                foreach (var (scale, density) in new[] { (1d, Density.Comfortable), (1.5d, Density.Compact) })
                {
                    new AvaloniaThemeApplier().Apply(
                        new AppSettings
                        {
                            Theme = ThemeSelection.Dark,
                            Density = density,
                            FontScale = scale,
                        });
                    var text = new TextBlock
                    {
                        Text = "Structure going",
                        Classes = { "heading" },
                    };
                    var panel = new StackPanel();
                    panel.Children.Add(text);
                    var window = new Window { Width = 600, Height = 180, Content = panel };
                    window.Show();
                    HeadlessSession.Pump(window);
                    try
                    {
                        var titleSize = Assert.IsType<double>(Application.Current!.Resources["Mocassin.TitleFontSize"]);
                        var titleLineHeight = Assert.IsType<double>(Application.Current.Resources["Mocassin.TitleLineHeight"]);
                        Assert.Equal(titleSize, text.FontSize, 3);
                        Assert.Equal(titleLineHeight, text.LineHeight, 3);
                        Assert.Equal(titleLineHeight, text.Bounds.Height, 1);
                        var formatted = new FormattedText(
                            text.Text,
                            CultureInfo.CurrentCulture,
                            FlowDirection.LeftToRight,
                            new Typeface(text.FontFamily, text.FontStyle, text.FontWeight),
                            text.FontSize,
                            text.Foreground);
                        Assert.True(
                            text.Bounds.Height + 0.5 >= formatted.Height,
                            $"Heading at scale {scale} clipped: bounds {text.Bounds.Height:F1} < text {formatted.Height:F1}.");
                    }
                    finally
                    {
                        window.Close();
                    }
                }
            });

    [Fact]
    public Task ShortLabelsKeepFullAccessibleWording()
    {
        var columns = DopingEditorViewModel.Columns;
        var primary = columns.Single(column => column.Header == "Primary");
        var dependent = columns.Single(column => column.Header == "Dependent");
        Assert.Equal("Primary exchange", primary.AccessibleHeaderText);
        Assert.Equal("Dependent exchange", dependent.AccessibleHeaderText);
        Assert.Equal("Primary", primary.Header);
        Assert.Equal("Dependent", dependent.Header);

        return HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
                using var doping = DopingTestSupport.Editor(entry);
                Assert.True(doping.RequestSelection(entry.Project.Dopings.Single().Id.Value));
                var dopingView = new DopingDetailView { DataContext = doping.Detail };
                var dopingWindow = new Window { Width = 500, Height = 600, Content = dopingView };
                dopingWindow.Show();
                HeadlessSession.Pump(dopingWindow);
                try
                {
                    var labels = dopingWindow.GetVisualDescendants().OfType<TextBlock>()
                        .Select(block => block.Text)
                        .ToArray();
                    Assert.Contains("Primary", labels);
                    Assert.Contains("Dependent", labels);
                    Assert.DoesNotContain("Primary exchange", labels);
                    Assert.DoesNotContain("Dependent exchange", labels);
                }
                finally
                {
                    dopingWindow.Close();
                }

                using var exchange = new OccupationExchangeEditorViewModel(entry.Session, new ShellRegionsViewModel());
                Assert.True(exchange.RequestSelection(LatticeTestSupport.CeriumExchange(entry.Project).Id.Value));
                var exchangeView = new OccupationExchangeDetailView { DataContext = exchange.Detail };
                var exchangeWindow = new Window { Width = 500, Height = 600, Content = exchangeView };
                exchangeWindow.Show();
                HeadlessSession.Pump(exchangeWindow);
                try
                {
                    var labels = exchangeWindow.GetVisualDescendants().OfType<TextBlock>()
                        .Select(block => block.Text)
                        .ToArray();
                    Assert.Contains("Source", labels);
                    Assert.Contains("Target", labels);
                    Assert.DoesNotContain("Source particle", labels);
                    Assert.DoesNotContain("Target particle", labels);
                }
                finally
                {
                    exchangeWindow.Close();
                }
            });
    }
}
