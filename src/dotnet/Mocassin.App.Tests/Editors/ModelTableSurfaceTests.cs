// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Mocassin.App.Tests.Editors.Lattice;
using Mocassin.App.Tests.Editors.Lattice.Dopings;
using Mocassin.App.Tests.Editors.Parameterization;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors.ModelTable;
using Mocassin.App.ViewModels.Editors.Particles;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Editors;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Particles;
using Mocassin.Core.Units;

namespace Mocassin.App.Tests.Editors;

/// <summary>
/// Headless tests for the production table surface: one shared column list, alignment at two widths, the
/// one-tab-stop rule with <c>Home</c>/<c>End</c> + <c>Tab</c>, and bounded virtualization.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ModelTableSurfaceTests
{
    private static readonly string[] narrowHeaderNames = ["Vacancy", "Index", "Usage"];

    [Theory]
    [InlineData(1280)]
    [InlineData(720)]
    public async Task HeaderAndRowsShareTheColumnListAndStayAligned(int width)
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        await HeadlessSession.DispatchAsync(
            () =>
            {
                using var editor = new TestParticleEditor(entry.Session, new Mocassin.App.ViewModels.Shell.ShellRegionsViewModel());
                var (window, surface, _, _) = CreateWindow(editor, width, 640);
                try
                {
                    Assert.Equal(TestParticleEditor.TestColumns.Count, surface.Header.ColumnDefinitions.Count);
                    var rowGrid = FirstRowGrid(surface);
                    Assert.NotNull(rowGrid);
                    Assert.Equal(surface.Header.ColumnDefinitions.Count, rowGrid!.ColumnDefinitions.Count);
                    for (var index = 0; index < surface.Header.ColumnDefinitions.Count; index++)
                    {
                        Assert.Equal(
                            surface.Header.ColumnDefinitions[index].Width,
                            rowGrid.ColumnDefinitions[index].Width);
                        Assert.Equal(
                            surface.Header.ColumnDefinitions[index].MinWidth,
                            rowGrid.ColumnDefinitions[index].MinWidth);
                    }

                    Assert.True(surface.Header.Bounds.Width > 0d);
                    Assert.InRange(Math.Abs(surface.Header.Bounds.Width - rowGrid.Bounds.Width), 0d, 2d);
                }
                finally
                {
                    window.Close();
                }
            });
    }

    [Theory]
    [InlineData(Key.Home, PhysicalKey.Home)]
    [InlineData(Key.End, PhysicalKey.End)]
    public async Task HomeOrEndThenTabReachesTheFooterThenTheDetailPane(Key key, PhysicalKey physicalKey)
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        await HeadlessSession.DispatchAsync(
            () =>
            {
                using var editor = new TestParticleEditor(entry.Session, new Mocassin.App.ViewModels.Shell.ShellRegionsViewModel());
                var (window, surface, detail, footer) = CreateWindow(editor, 900, 640);
                try
                {
                    Assert.All(
                        surface.Rows.GetVisualDescendants().OfType<ListBoxItem>(),
                        item => Assert.False(item.IsTabStop));

                    surface.Rows.Focus();
                    HeadlessSession.Pump(window);
                    Assert.True(
                        surface.Rows.IsKeyboardFocusWithin,
                        $"List not focused: {window.FocusManager?.GetFocusedElement()?.GetType().Name}");
                    window.KeyPress(key, RawInputModifiers.None, physicalKey, null);
                    HeadlessSession.Pump(window);
                    window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
                    HeadlessSession.Pump(window);

                    var focused = window.FocusManager?.GetFocusedElement();
                    Assert.True(
                        ReferenceEquals(footer, focused),
                        $"Focused {focused?.GetType().Name} name='{(focused as Control)?.Name}' "
                        + $"withinList={surface.Rows.IsKeyboardFocusWithin} footerAttached={footer.IsAttachedToVisualTree()}");

                    window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
                    HeadlessSession.Pump(window);
                    var detailFocused = window.FocusManager?.GetFocusedElement();
                    Assert.True(
                        ReferenceEquals(detail, detailFocused),
                        $"Focused {detailFocused?.GetType().Name} name='{(detailFocused as Control)?.Name}' "
                        + $"withinList={surface.Rows.IsKeyboardFocusWithin} detailAttached={detail.IsAttachedToVisualTree()}");
                }
                finally
                {
                    window.Close();
                }
            });
    }

    [Fact]
    public async Task OneThousandRowsAreVirtualizedAndTheLastRowIsSelectable()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var particles = Enumerable.Range(0, 1_000)
            .Select(index => new Particle(
                ParticleId.New(),
                $"Particle {index}",
                "X",
                new ChargeElementary(0d),
                false))
            .ToImmutableArray();
        var project = entry.Project with
        {
            Model = entry.Project.Model with { Particles = particles },
        };
        var session = ProjectSession.CreateStandalone(project, "thousand.mocprj");

        await HeadlessSession.DispatchAsync(
            () =>
            {
                using var editor = new TestParticleEditor(session, new Mocassin.App.ViewModels.Shell.ShellRegionsViewModel());
                var (window, surface, _, _) = CreateWindow(editor, 900, 360);
                try
                {
                    Assert.Equal(1_000, surface.Rows.ItemCount);
                    var realized = surface.Rows.GetVisualDescendants().OfType<ListBoxItem>().Count();
                    Assert.InRange(realized, 1, 999);

                    var last = particles[^1];
                    Assert.True(editor.RequestSelection(last.Id.Value));
                    HeadlessSession.Pump(window);
                    Assert.Equal(last.Id.Value, editor.Table.SelectedRow?.ObjectId);

                    surface.Rows.ScrollIntoView(editor.Table.SelectedRow!);
                    HeadlessSession.Pump(window);
                    var lastContainer = surface.Rows.GetVisualDescendants()
                        .OfType<ListBoxItem>()
                        .FirstOrDefault(item => ReferenceEquals(item.DataContext, editor.Table.SelectedRow));
                    Assert.NotNull(lastContainer);
                }
                finally
                {
                    window.Close();
                }
            });
    }

    [Fact]
    public Task SortIndicatorsStayFullyVisibleInNarrowColumns() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ProjectFixtures.LoadCeriaAsync();
                using var editor = new ParticlesEditorViewModel(entry.Session, new ShellRegionsViewModel());
                var surface = new ModelTableSurface { DataContext = editor };
                var window = new Window { Width = 900, Height = 500, Content = surface };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    foreach (var header in narrowHeaderNames)
                    {
                        var column = editor.Table.Columns.Single(candidate => candidate.Header == header);
                        editor.Table.SortBy(column);
                        HeadlessSession.Pump(window);
                        var button = surface.Header.Children.OfType<Button>()
                            .Single(candidate => AutomationProperties.GetName(candidate) == $"{header} column header");
                        var indicator = button.GetVisualDescendants().OfType<TextBlock>()
                            .Single(block => block.IsVisible && (block.Text == "▲" || block.Text == "▼"));
                        Assert.True(indicator.Bounds.Width > 0d, $"{header} sort indicator has no width.");
                        var formatted = new FormattedText(
                            indicator.Text!,
                            CultureInfo.CurrentCulture,
                            FlowDirection.LeftToRight,
                            new Typeface(indicator.FontFamily, indicator.FontStyle, indicator.FontWeight),
                            indicator.FontSize,
                            indicator.Foreground);
                        Assert.True(
                            indicator.Bounds.Width + 0.5 >= formatted.Width,
                            $"{header} sort indicator is clipped ({indicator.Bounds.Width:F1} < {formatted.Width:F1}).");
                    }
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task DopingHeadersKeepVisibleShortLabelsAndFullAccessibleNames() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
                using var editor = DopingTestSupport.Editor(entry);
                var surface = new ModelTableSurface { DataContext = editor };
                var window = new Window { Width = 1200, Height = 500, Content = surface };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var primaryButton = surface.Header.Children.OfType<Button>()
                        .Single(candidate => AutomationProperties.GetName(candidate) == "Primary exchange column header");
                    var dependentButton = surface.Header.Children.OfType<Button>()
                        .Single(candidate => AutomationProperties.GetName(candidate) == "Dependent exchange column header");
                    Assert.Contains(
                        primaryButton.GetVisualDescendants().OfType<TextBlock>(),
                        block => block.IsVisible && block.Text == "Primary");
                    Assert.Contains(
                        dependentButton.GetVisualDescendants().OfType<TextBlock>(),
                        block => block.IsVisible && block.Text == "Dependent");
                    Assert.DoesNotContain(
                        primaryButton.GetVisualDescendants().OfType<TextBlock>(),
                        block => block.Text == "Primary exchange");
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public async Task SearchAndTypedSortOperateOnTheRowProjection()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        await HeadlessSession.DispatchAsync(
            () =>
            {
                using var editor = new TestParticleEditor(entry.Session, new Mocassin.App.ViewModels.Shell.ShellRegionsViewModel());
                var total = editor.Table.TotalCount;

                editor.Table.SearchText = "Ce";
                Assert.True(editor.Table.MatchCount < total);
                Assert.All(
                    editor.Table.Rows,
                    row => Assert.Contains(
                        "Ce",
                        row.Cells[0].Text,
                        StringComparison.OrdinalIgnoreCase));

                editor.Table.ClearFilters();
                editor.Table.SortBy(TestParticleEditor.TestColumns[1]);
                var charges = editor.Table.Rows.Select(row => (double)row.Cells[1].SortKey!).ToArray();
                Assert.Equal(charges.Order(), charges);
            });
    }

    [Fact]
    public async Task RowAnnouncementAndSearchIncludeTheHiddenTemplateId()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        using var editor = ParameterizationTestSupport.Create(entry);
        await ParameterizationTestSupport.CompileAsync(editor);
        var template = Assert.Single(entry.Project.Parameterizations);
        var hiddenId = template.Id.Value.ToString("D");
        await HeadlessSession.DispatchAsync(
            () =>
            {
                var surface = new ModelTableSurface { DataContext = editor };
                var window = new Window { Width = 900, Height = 500, Content = surface };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    editor.Table.SearchText = hiddenId;
                    HeadlessSession.Pump(window);
                    var row = surface.Rows.GetVisualDescendants().OfType<ListBoxItem>()
                        .Select(item => item.GetVisualDescendants().OfType<Grid>().FirstOrDefault())
                        .FirstOrDefault(grid => grid is not null);
                    Assert.NotNull(row);
                    Assert.Single(surface.Rows.GetVisualDescendants().OfType<ListBoxItem>());
                    var announcement = AutomationProperties.GetName(row!);
                    Assert.Contains(template.Name, announcement, StringComparison.Ordinal);
                    Assert.Contains(hiddenId, announcement, StringComparison.Ordinal);
                }
                finally
                {
                    window.Close();
                }
            });
    }

    private static (Window Window, ModelTableSurface Surface, TextBox Detail, Button Footer) CreateWindow(
        TestParticleEditor editor,
        int width,
        int height)
    {
        var detail = new TextBox { Name = "name" };
        var pane = new StackPanel();
        pane.Children.Add(detail);
        var footer = new Button { Content = "Add", Name = "footer" };
        var surface = new ModelTableSurface
        {
            DataContext = editor,
            DetailPane = pane,
            NextTabTarget = footer,
        };
        var root = new Grid();
        root.Children.Add(surface);
        root.Children.Add(footer);
        root.Children.Add(new Border
        {
            Child = pane,
            Width = 240,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
        });
        var window = new Window
        {
            Width = width,
            Height = height,
            Content = root,
        };
        window.Show();
        HeadlessSession.Pump(window);
        return (window, surface, detail, footer);
    }

    private static Grid? FirstRowGrid(ModelTableSurface surface) =>
        surface.Rows.GetVisualDescendants()
            .OfType<ListBoxItem>()
            .SelectMany(item => item.GetVisualDescendants().OfType<Grid>())
            .FirstOrDefault(grid => grid.Classes.Contains("model-row"));
}
