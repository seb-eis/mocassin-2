// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Structure;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Editors;
using Mocassin.App.Views.Editors.Structure;
using Mocassin.App.Views.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Symmetry.Structure;

namespace Mocassin.App.Tests.Editors.StructureEditors;

/// <summary>
/// Pins the structure form split: the left card owns the settable space-group and cell controls, the right card owns
/// the derived space-group/cell information and the structure summary, and each card scrolls independently without
/// clipping its rows or actions at the shell's recorded editor widths.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class StructureEditorLayoutTests
{
    private const double editableFraction = 0.45d;
    private const double derivedFraction = 0.55d;

    private static readonly string[] editableAutomationNames =
    [
        "Space-group search",
        "Space-group results",
        "Space-group axis and origin settings",
        "a",
        "b",
        "c",
        "α",
        "β",
        "γ",
        "Apply space group",
        "Cancel space-group change",
        "Apply cell parameters",
        "Revert cell parameters",
        "Reset cell to cubic",
        "Reset cell to defaults",
    ];

    private static readonly string[] derivedAutomationNames =
    [
        "Space-group operations",
        "Space-group compatibility",
        "Space-group orbit preview",
        "Space-group diagnostics",
        "Cell geometry diagnostics",
        "Structure summary orbit table",
    ];

    private static readonly string[] derivedLabels =
    [
        "Operations",
        "General multiplicity",
        "Crystal system",
        "Crystal system:",
        "Current",
        "Cell vectors",
        "Volume",
        "Geometry",
        "Orbit table",
        "Structure summary",
    ];

    [Fact]
    public async Task TheEditableCardHoldsOnlyTheSettableControls()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        await HeadlessSession.DispatchAsync(
            () =>
            {
                using var editor = CreateEditor(entry);
                var view = CreateView(editor);
                var window = Show(view, 1000, 800);
                try
                {
                    var left = view.EditableCard;

                    Assert.Empty(left.GetVisualDescendants().OfType<SpaceGroupInformationView>());
                    Assert.Empty(left.GetVisualDescendants().OfType<CellParametersInformationView>());
                    Assert.Empty(left.GetVisualDescendants().OfType<StructureSummaryView>());

                    var controls = left.GetVisualDescendants().OfType<Control>().ToArray();
                    foreach (var name in editableAutomationNames)
                    {
                        Assert.Contains(controls, control => AutomationProperties.GetName(control) == name);
                    }

                    foreach (var name in derivedAutomationNames)
                    {
                        Assert.DoesNotContain(controls, control => AutomationProperties.GetName(control) == name);
                    }

                    var labels = left.GetVisualDescendants().OfType<TextBlock>()
                        .Select(text => text.Text)
                        .ToArray();
                    foreach (var label in derivedLabels)
                    {
                        Assert.DoesNotContain(label, labels);
                    }
                }
                finally
                {
                    window.Close();
                }
            });
    }

    [Fact]
    public async Task TheDerivedCardHoldsOnlyTheDerivedInformation()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        await HeadlessSession.DispatchAsync(
            () =>
            {
                using var editor = CreateEditor(entry);
                var view = CreateView(editor);
                var window = Show(view, 1000, 900);
                try
                {
                    var right = view.DerivedCard;

                    Assert.Single(right.GetVisualDescendants().OfType<SpaceGroupInformationView>());
                    Assert.Single(right.GetVisualDescendants().OfType<CellParametersInformationView>());
                    Assert.Single(right.GetVisualDescendants().OfType<StructureSummaryView>());
                    Assert.Empty(right.GetVisualDescendants().OfType<SpaceGroupEditorView>());
                    Assert.Empty(right.GetVisualDescendants().OfType<CellParametersView>());

                    var controls = right.GetVisualDescendants().OfType<Control>().ToArray();
                    foreach (var name in derivedAutomationNames)
                    {
                        Assert.Contains(controls, control => AutomationProperties.GetName(control) == name);
                    }

                    foreach (var name in editableAutomationNames)
                    {
                        Assert.DoesNotContain(controls, control => AutomationProperties.GetName(control) == name);
                    }

                    var authored = controls.Where(control => control.TemplatedParent is null).ToArray();
                    Assert.DoesNotContain(authored, control => control is TextBox or ComboBox);
                    Assert.DoesNotContain(authored, control => control is Button);

                    var labels = right.GetVisualDescendants().OfType<TextBlock>()
                        .Select(text => text.Text)
                        .ToArray();
                    foreach (var label in derivedLabels)
                    {
                        Assert.Contains(label, labels);
                    }
                }
                finally
                {
                    window.Close();
                }
            });
    }

    [Theory]
    [InlineData(684d)]
    [InlineData(510d)]
    public async Task BothColumnsOwnAnIndependentScrollViewer(double editorWidth)
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        await HeadlessSession.DispatchAsync(
            () =>
            {
                using var editor = CreateEditor(entry);
                var view = CreateView(editor);
                var window = Show(view, editorWidth, 400);
                try
                {
                    Assert.Equal(2, view.Columns.ColumnDefinitions.Count);
                    Assert.Same(view.EditableScroll, view.EditableCard.Child);
                    Assert.Same(view.DerivedScroll, view.DerivedCard.Child);
                    Assert.NotSame(view.EditableScroll, view.DerivedScroll);

                    // The split contract is pinned exactly in the XAML and survives layout.
                    Assert.Equal(editableFraction, view.Columns.ColumnDefinitions[0].Width.Value, 6);
                    Assert.Equal(GridUnitType.Star, view.Columns.ColumnDefinitions[0].Width.GridUnitType);
                    Assert.Equal(derivedFraction, view.Columns.ColumnDefinitions[1].Width.Value, 6);
                    Assert.Equal(GridUnitType.Star, view.Columns.ColumnDefinitions[1].Width.GridUnitType);

                    var editableWidth = view.Columns.ColumnDefinitions[0].ActualWidth;
                    var derivedWidth = view.Columns.ColumnDefinitions[1].ActualWidth;
                    Assert.True(editableWidth > 0d && derivedWidth > 0d);
                    Assert.InRange(
                        editableWidth / (editableWidth + derivedWidth),
                        editableFraction - 0.01d,
                        editableFraction + 0.01d);

                    // Both columns have more content than the short window can show, so each scrolls on its own.
                    Assert.True(
                        view.EditableScroll.Extent.Height > view.EditableScroll.Viewport.Height,
                        $"The editable column does not overflow "
                        + $"({view.EditableScroll.Extent.Height} <= {view.EditableScroll.Viewport.Height}).");
                    Assert.True(
                        view.DerivedScroll.Extent.Height > view.DerivedScroll.Viewport.Height,
                        $"The derived column does not overflow "
                        + $"({view.DerivedScroll.Extent.Height} <= {view.DerivedScroll.Viewport.Height}).");

                    view.EditableScroll.Offset = new Vector(0d, 24d);
                    HeadlessSession.Pump(window);
                    Assert.True(view.EditableScroll.Offset.Y > 0d);
                    Assert.Equal(0d, view.DerivedScroll.Offset.Y);

                    view.DerivedScroll.Offset = new Vector(0d, 24d);
                    HeadlessSession.Pump(window);
                    Assert.True(view.DerivedScroll.Offset.Y > 0d);
                    Assert.True(view.EditableScroll.Offset.Y > 0d);

                    AssertNoHorizontalClipping(view);
                }
                finally
                {
                    window.Close();
                }
            });
    }

    [Theory]
    [InlineData(1200d, 800d, 684d)]
    [InlineData(900d, 600d, 510d)]
    public Task TheRealShellCentreWidthKeepsBothCardsUsable(
        double windowWidth,
        double windowHeight,
        double documentedCentreWidth) =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var workspace = new TempWorkspace();
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
                var window = host.Services.GetRequiredService<ShellWindow>();
                window.Width = windowWidth;
                window.Height = windowHeight;
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var shell = Assert.IsType<ShellViewModel>(window.DataContext);
                    var entry = await ProjectFixtures.LoadCeriaAsync();
                    shell.Workspace.Add(entry);
                    HeadlessSession.Pump(window);
                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.Structure, Guid.Empty),
                        NavigationIntent.Activate));
                    HeadlessSession.Pump(window);
                    HeadlessSession.Pump(window);

                    var view = window.GetVisualDescendants().OfType<StructureEditorDocumentView>().Single();

                    // The shell defaults keep the centre at 0.58 of the window minus the two 6 px splitters; the
                    // document tab content host then removes 12 px before this view.
                    var centreWidth = window.Bounds.Width * 0.58d - 12d;
                    Assert.Equal(documentedCentreWidth, centreWidth, 1d);
                    Assert.Equal(documentedCentreWidth - 12d, view.Bounds.Width, 1d);
                    AssertNoHorizontalClipping(view);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public async Task TheSpaceGroupSearchKeepsTheInitialFocus()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        await HeadlessSession.DispatchAsync(
            () =>
            {
                using var editor = CreateEditor(entry);
                var view = CreateView(editor);
                var window = Show(view, 1000, 800);
                try
                {
                    var search = view.GetVisualDescendants().OfType<TextBox>()
                        .Single(box => AutomationProperties.GetName(box) == "Space-group search");
                    Assert.True(search.IsFocused);
                }
                finally
                {
                    window.Close();
                }
            });
    }

    private static StructureEditorDocumentView CreateView(StructureEditorViewModel editor) =>
        new()
        {
            DataContext = new StructureEditorDocumentViewModel(
                ModelEditorDomains.StructureEditor,
                editor),
        };

    private static StructureEditorViewModel CreateEditor(ProjectWorkspaceEntry entry) =>
        new(
            entry.Session,
            new ShellRegionsViewModel(),
            new StructurePreviewService(),
            new StructureValidator());

    private static Window Show(StructureEditorDocumentView view, double width, double height)
    {
        var window = new Window { Width = width, Height = height, Content = view };
        window.Show();
        HeadlessSession.Pump(window);
        HeadlessSession.Pump(window);
        return window;
    }

    private static void AssertNoHorizontalClipping(StructureEditorDocumentView view)
    {
        var leftViewport = view.EditableScroll.Viewport.Width;
        var rightViewport = view.DerivedScroll.Viewport.Width;
        Assert.True(leftViewport >= 150d, $"The editable column is only {leftViewport:0.#} px wide.");
        Assert.True(rightViewport >= 190d, $"The derived column is only {rightViewport:0.#} px wide.");

        // The search and the six cell fields stay usable; a star-width input shrinks instead of clipping.
        var search = view.EditableCard.GetVisualDescendants().OfType<TextBox>()
            .Single(box => AutomationProperties.GetName(box) == "Space-group search");
        Assert.True(
            search.Bounds.Width >= leftViewport - 30d && search.Bounds.Width >= 150d,
            $"The search box is only {search.Bounds.Width:0.#} px (column {leftViewport:0.#} px).");
        foreach (var label in new[] { "a", "b", "c", "α", "β", "γ" })
        {
            var field = view.EditableCard.GetVisualDescendants().OfType<TextBox>()
                .Single(box => AutomationProperties.GetName(box) == label);
            Assert.True(field.Bounds.Width >= 70d, $"The cell field '{label}' is only {field.Bounds.Width:0.#} px.");
        }

        // Every wide list wraps instead of adding a horizontal scrollbar or clipping its rows.
        AssertListFitsWithoutHorizontalOverflow(view.EditableCard, "Space-group results");
        AssertListFitsWithoutHorizontalOverflow(view.DerivedCard, "Space-group operations");
        AssertListFitsWithoutHorizontalOverflow(view.DerivedCard, "Space-group orbit preview");
        AssertListFitsWithoutHorizontalOverflow(view.DerivedCard, "Structure summary orbit table");

        // The cell action row wraps to multiple lines and stays inside the card.
        AssertActionsWrap(view.EditableCard, "Apply cell parameters");

        AssertNoTextClipping(view.EditableCard);
        AssertNoTextClipping(view.DerivedCard);
    }

    private static void AssertListFitsWithoutHorizontalOverflow(Avalonia.Visual root, string automationName)
    {
        var list = root.GetVisualDescendants().OfType<ListBox>()
            .Single(box => AutomationProperties.GetName(box) == automationName);
        var scroll = list.GetVisualDescendants().OfType<ScrollViewer>().First();
        Assert.True(list.Bounds.Width > 0d, $"{automationName} was not realized.");
        Assert.True(scroll.Viewport.Width > 0d, $"{automationName} has no viewport.");
        Assert.True(scroll.Extent.Height > 0d, $"{automationName} rendered no rows.");
        Assert.Equal(ScrollBarVisibility.Disabled, scroll.HorizontalScrollBarVisibility);
        Assert.True(
            scroll.Extent.Width <= scroll.Viewport.Width + 1d,
            $"{automationName} overflows horizontally "
            + $"(extent {scroll.Extent.Width:0.#} > viewport {scroll.Viewport.Width:0.#}).");
    }

    private static void AssertActionsWrap(Avalonia.Visual root, string actionAutomationName)
    {
        var action = root.GetVisualDescendants().OfType<Button>()
            .Single(button => AutomationProperties.GetName(button) == actionAutomationName);
        var panel = action.GetVisualAncestors().OfType<WrapPanel>().First();
        var controls = panel.Children.OfType<Control>()
            .Where(control => control.IsEffectivelyVisible)
            .ToArray();
        Assert.NotEmpty(controls);
        foreach (var control in controls)
        {
            Assert.True(
                control.Bounds.Width <= panel.Bounds.Width + 1d,
                $"'{AutomationProperties.GetName(control)}' is wider than its action row.");
            var right = control.TranslatePoint(new Point(control.Bounds.Width, 0d), panel)!.Value.X;
            Assert.True(
                right <= panel.Bounds.Width + 1d,
                $"'{AutomationProperties.GetName(control)}' overflows its action row.");
        }

        var tallest = controls.Max(control => control.Bounds.Height);
        Assert.True(
            panel.Bounds.Height > tallest + 1d,
            $"The action row did not wrap (height {panel.Bounds.Height:0.#}, tallest {tallest:0.#}).");
    }

    private static void AssertNoTextClipping(Avalonia.Visual root)
    {
        foreach (var text in root.GetVisualDescendants().OfType<TextBlock>())
        {
            if (!text.IsEffectivelyVisible
                || string.IsNullOrWhiteSpace(text.Text)
                || text.TextWrapping == TextWrapping.Wrap
                || text.Bounds.Width <= 0d
                || text.DesiredSize.Width <= 0d)
            {
                continue;
            }

            Assert.True(
                text.DesiredSize.Width <= text.Bounds.Width + 1d,
                $"Text '{text.Text}' needs {text.DesiredSize.Width:0.#} px but has {text.Bounds.Width:0.#} px.");
        }
    }
}
