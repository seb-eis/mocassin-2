// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using Mocassin.App.Tests.Editors.Lattice;
using Mocassin.App.Tests.Editors.Lattice.Dopings;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors.Lattice;
using Mocassin.App.Views.Editors.Dummies;
using Mocassin.App.Views.Editors.Energy;
using Mocassin.App.Views.Editors.JobTemplates;
using Mocassin.App.Views.Editors.Build;
using Mocassin.App.Views.Editors.Energy.Clusters;
using Mocassin.App.Views.Editors.Lattice;
using Mocassin.App.Views.Editors.Parameterization;
using Mocassin.App.Views.Editors.Particles;
using Mocassin.App.Views.Editors.Sets;
using Mocassin.App.Views.Editors.Sites;
using Mocassin.App.Views.Editors.Simulations;
using Mocassin.App.Views.Editors.Structure;
using Mocassin.App.Views.Editors.Transitions.Chains;
using Mocassin.App.Views.Editors.Transitions.Kmc;
using Mocassin.App.Views.Editors.Transitions.Mmc;
using Mocassin.App.Views.Editors.Transitions.StateChangeGroups;
using Mocassin.App.Views.Editors.Transitions.StateChanges;
using Mocassin.App.ViewModels.Settings;
using Mocassin.App.ViewModels.Shell;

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
    public Task ActualEditorHeadingsDoNotClipDescendersInLightAndDark() =>
        HeadlessSession.DispatchAsync(
            () =>
            {
                using var appearance = new ApplicationAppearance();
                foreach (var (settings, expectedForeground) in new[]
                {
                    (
                        new AppSettings { Theme = ThemeSelection.Light, Density = Density.Compact, FontScale = 1.5 },
                        "#1F1F1F"),
                    (
                        new AppSettings { Theme = ThemeSelection.Dark, Density = Density.Compact, FontScale = 1.5 },
                        "#FFFFFF"),
                })
                {
                    appearance.Apply(settings);
                    var titleSize = Assert.IsType<double>(Application.Current!.Resources["Mocassin.TitleFontSize"]);
                    var titleLineHeight = Assert.IsType<double>(Application.Current.Resources["Mocassin.TitleLineHeight"]);
                    var headingCount = 0;
                    foreach (var view in CreateHeadingViews())
                    {
                        var window = new Window { Width = 420, Height = 700, Content = view };
                        window.Show();
                        HeadlessSession.Pump(window);
                        try
                        {
                            var headings = window.GetVisualDescendants().OfType<TextBlock>()
                                .Where(block => block.IsEffectivelyVisible && block.Classes.Contains("heading"))
                                .ToArray();
                            Assert.NotEmpty(headings);
                            foreach (var block in headings)
                            {
                                headingCount++;
                                Assert.Equal(titleSize, block.FontSize, 3);
                                Assert.Equal(titleLineHeight, block.LineHeight, 3);
                                if (!string.IsNullOrEmpty(block.Text))
                                {
                                    var formatted = new FormattedText(
                                        block.Text,
                                        CultureInfo.CurrentCulture,
                                        FlowDirection.LeftToRight,
                                        new Typeface(block.FontFamily, block.FontStyle, block.FontWeight),
                                        block.FontSize,
                                        block.Foreground);
                                    Assert.True(
                                        block.Bounds.Height + 0.5 >= formatted.Height,
                                        $"{view.GetType().Name} heading '{block.Text}' clipped vertically "
                                            + $"({block.Bounds.Height:F1} < {formatted.Height:F1}).");
                                }

                                if (!string.Equals(
                                        AutomationProperties.GetName(block),
                                        "Dummy position marker",
                                        StringComparison.Ordinal))
                                {
                                    AssertColor(expectedForeground, block.Foreground);
                                }
                            }
                        }
                        finally
                        {
                            window.Close();
                        }
                    }

                    Assert.True(headingCount >= 21, $"Only {headingCount} actual editor headings were checked.");
                }
            });

    [Fact]
    public Task FixedWidthEditorLabelsDoNotClipAtCompactScale() =>
        HeadlessSession.DispatchAsync(
            () =>
            {
                using var appearance = new ApplicationAppearance();
                foreach (var (settings, _) in new[]
                {
                    (
                        new AppSettings { Theme = ThemeSelection.Light, Density = Density.Compact, FontScale = 1.5 },
                        "#1F1F1F"),
                    (
                        new AppSettings { Theme = ThemeSelection.Dark, Density = Density.Compact, FontScale = 1.5 },
                        "#FFFFFF"),
                })
                {
                    appearance.Apply(settings);
                    var checkedLabels = 0;
                    foreach (var view in CreateLabelViews())
                    {
                        var window = new Window { Width = 420, Height = 700, Content = view };
                        window.Show();
                        HeadlessSession.Pump(window);
                        try
                        {
                            var labels = window.GetVisualDescendants().OfType<TextBlock>()
                                .Where(block => block.IsEffectivelyVisible)
                                .Where(block => !string.IsNullOrWhiteSpace(block.Text))
                                .Where(block => !block.Classes.Contains("heading"))
                                .Where(block => block.TextWrapping == TextWrapping.NoWrap)
                                .Where(block => block.TextTrimming == TextTrimming.None)
                                .ToArray();
                            foreach (var label in labels)
                            {
                                var formatted = new FormattedText(
                                    label.Text!,
                                    CultureInfo.CurrentCulture,
                                    FlowDirection.LeftToRight,
                                    new Typeface(label.FontFamily, label.FontStyle, label.FontWeight),
                                    label.FontSize,
                                    label.Foreground);
                                Assert.True(
                                    label.Bounds.Width + 0.5 >= formatted.Width,
                                    $"{view.GetType().Name} label '{label.Text}' clipped horizontally "
                                        + $"({label.Bounds.Width:F1} < {formatted.Width:F1}).");
                                Assert.True(
                                    label.Bounds.Height + 0.5 >= formatted.Height,
                                    $"{view.GetType().Name} label '{label.Text}' clipped vertically "
                                        + $"({label.Bounds.Height:F1} < {formatted.Height:F1}).");
                                checkedLabels++;
                            }
                        }
                        finally
                        {
                            window.Close();
                        }
                    }

                    Assert.True(checkedLabels >= 90, $"Only {checkedLabels} actual editor labels were checked.");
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

    private static IEnumerable<UserControl> CreateHeadingViews()
    {
        yield return new DummyPositionDetailView();
        yield return new ClusterDetailView();
        yield return new StableEnvironmentFormView();
        yield return new UnstableEnvironmentDetailView();
        yield return new BuildingBlockDetailView();
        yield return new DopingDetailView();
        yield return new DopingEditorAuxiliaryView();
        yield return new OccupationExchangeDetailView();
        yield return new ParticleDetailView();
        yield return new ParticleSetDetailView();
        yield return new CellSiteDetailView();
        yield return new CellParametersInformationView();
        yield return new CellParametersView();
        yield return new SpaceGroupEditorView();
        yield return new SpaceGroupInformationView();
        yield return new StructureSummaryView();
        yield return new TransitionChainDetailView();
        yield return new KineticTransitionDetailView();
        yield return new MetropolisTransitionDetailView();
        yield return new StateChangeGroupDetailView();
        yield return new StateChangeDetailView();
        yield return new SimulationDetailView();
        yield return new ParameterizationTemplateDetailView();
        yield return new JobTemplateTemplateDetailView();
        yield return new JobTemplateCollectionDetailView();
        yield return new JobTemplateConfigDetailView();
        yield return new JobTemplateNewTemplateView();
        yield return new JobTemplateNewCollectionView();
        yield return new BuildTemplateDetailView();
        yield return new BuildPanelView();
        yield return new BuildDeployHistoryView();
        yield return new BuildJobTableView();
    }

    private static IEnumerable<UserControl> CreateLabelViews()
    {
        foreach (var view in CreateHeadingViews())
        {
            yield return view;
        }

        yield return new EnergyFilterTableView();
    }

    private static void AssertColor(string expected, IBrush? actual)
    {
        var color = Assert.IsAssignableFrom<ISolidColorBrush>(actual).Color;
        Assert.Equal(Color.Parse(expected), color);
    }
}
