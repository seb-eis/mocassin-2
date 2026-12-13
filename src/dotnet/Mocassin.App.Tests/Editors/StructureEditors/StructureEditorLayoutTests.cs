// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Structure;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Editors;
using Mocassin.App.Views.Editors.Structure;
using Mocassin.Symmetry.Structure;

namespace Mocassin.App.Tests.Editors.StructureEditors;

/// <summary>
/// Pins the structure form split: the left card owns the settable space-group and cell controls, the right card owns
/// the derived space-group/cell information and the structure summary, and each card scrolls independently.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class StructureEditorLayoutTests
{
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
                var view = new StructureEditorDocumentView
                {
                    DataContext = new StructureEditorDocumentViewModel(
                        ModelEditorDomains.StructureEditor,
                        editor),
                };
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
                var view = new StructureEditorDocumentView
                {
                    DataContext = new StructureEditorDocumentViewModel(
                        ModelEditorDomains.StructureEditor,
                        editor),
                };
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

    [Fact]
    public async Task BothColumnsOwnAnIndependentScrollViewer()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        await HeadlessSession.DispatchAsync(
            () =>
            {
                using var editor = CreateEditor(entry);
                var view = new StructureEditorDocumentView
                {
                    DataContext = new StructureEditorDocumentViewModel(
                        ModelEditorDomains.StructureEditor,
                        editor),
                };
                var window = Show(view, 1000, 400);
                try
                {
                    Assert.Equal(2, view.Columns.ColumnDefinitions.Count);
                    Assert.Same(view.EditableScroll, view.EditableCard.Child);
                    Assert.Same(view.DerivedScroll, view.DerivedCard.Child);
                    Assert.NotSame(view.EditableScroll, view.DerivedScroll);

                    var editableWidth = view.Columns.ColumnDefinitions[0].ActualWidth;
                    var derivedWidth = view.Columns.ColumnDefinitions[1].ActualWidth;
                    Assert.True(editableWidth > 0d && derivedWidth > 0d);
                    Assert.Equal(0.45d, editableWidth / (editableWidth + derivedWidth), 2);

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
                }
                finally
                {
                    window.Close();
                }
            });
    }

    [Fact]
    public async Task TheSpaceGroupSearchKeepsTheInitialFocus()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        await HeadlessSession.DispatchAsync(
            () =>
            {
                using var editor = CreateEditor(entry);
                var view = new StructureEditorDocumentView
                {
                    DataContext = new StructureEditorDocumentViewModel(
                        ModelEditorDomains.StructureEditor,
                        editor),
                };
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
}
