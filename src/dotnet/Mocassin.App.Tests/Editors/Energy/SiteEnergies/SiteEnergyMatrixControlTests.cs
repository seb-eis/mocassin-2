// SPDX-License-Identifier: MIT
using Avalonia;

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.ViewModels.Editors.Matrix;
using Mocassin.App.Views.Editors.Matrix;

namespace Mocassin.App.Tests.Editors.Energy.SiteEnergies;

/// <summary>
/// Pins the editable matrix branch: one tab stop, Enter/F2 edit, Escape cancel, arrows, and the incremental
/// CellChanged path. The 24B read-only preview guard stays in ChainMatrixPreviewTests.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class SiteEnergyMatrixControlTests
{
    [Fact]
    public Task EnterCommitsOneCellAndEscapeCancels() =>
        HeadlessSession.DispatchAsync(
            () =>
            {
                var handler = new RecordingEditHandler();
                var matrix = new MatrixViewModel();
                matrix.EnableEditing(handler);
                matrix.Set(
                    "Test",
                    "Editable matrix",
                    "Row \\ Column",
                    ["C"],
                    [new MatrixRowViewModel("R", [new MatrixCellViewModel("0", null, MatrixCellState.Normal, "R C")])]);
                var control = new MatrixControl { DataContext = matrix };
                var window = new Window { Width = 400, Height = 200, Content = control };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    Assert.True(control.Focusable);
                    control.Focus();
                    HeadlessSession.Pump(window);
                    window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                    HeadlessSession.Pump(window);
                    var editor = Assert.Single(
                        control.GetVisualDescendants().OfType<TextBox>(),
                        box => box.IsVisible);
                    editor.Text = "1.5";
                    editor.Focus();
                    HeadlessSession.Pump(window);
                    window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                    HeadlessSession.Pump(window);
                    Assert.Equal((new MatrixCellAddress(0, 0), "1.5"), handler.LastCommit);

                    window.KeyPress(Key.F2, RawInputModifiers.None, PhysicalKey.F2, null);
                    HeadlessSession.Pump(window);
                    window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                    HeadlessSession.Pump(window);
                    Assert.Equal(1, handler.CommitCount);

                    Assert.True(control.IsFocused);
                    window.KeyPress(Key.C, RawInputModifiers.Control, PhysicalKey.C, null);
                    HeadlessSession.Pump(window);
                    window.KeyPress(Key.V, RawInputModifiers.Control, PhysicalKey.V, null);
                    HeadlessSession.Pump(window);
                    Assert.Equal(1, handler.CopyCount);
                    Assert.Equal(1, handler.PasteCount);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public void UpdateCellRaisesOneCellChangedAndZeroContentChanged()
    {
        var matrix = new MatrixViewModel();
        matrix.Set(
            "Test",
            "Editable matrix",
            "Row \\ Column",
            ["C"],
            [new MatrixRowViewModel("R", [new MatrixCellViewModel("0", null, MatrixCellState.Normal, "R C")])]);
        var content = 0;
        var cell = 0;
        matrix.ContentChanged += (_, _) => content++;
        matrix.CellChanged += (_, _) => cell++;

        matrix.UpdateCell(
            new MatrixCellAddress(0, 0),
            new MatrixCellViewModel("2", null, MatrixCellState.Highlighted, "R C 2"));

        Assert.Equal(1, cell);
        Assert.Equal(0, content);
        Assert.Equal("2", matrix.GetCell(new MatrixCellAddress(0, 0))!.Text);
    }

    [Fact]
    public Task KeyboardNavigationFocusLossKeepsTheActiveRingAndContainer() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ProjectFixtures.LoadCeriaAsync();
                using var editor = new EnergySiteEnergiesEditorViewModel(
                    entry.Session,
                    new ShellRegionsViewModel(),
                    new RecordingClipboardService(),
                    new FakeStorageService());
                var oSite = entry.Project.Structure.Sites.Single(site => site.Name == "O");
                var oxygen = entry.Project.Particles.Single(particle => particle.Name == "O2-").Id;
                editor.Matrix.SelectSite(oSite.Id.Value, oxygen, focus: false);
                var control = new MatrixControl { DataContext = editor.Matrix.Matrix };
                var other = new TextBox();
                var panel = new StackPanel();
                panel.Children.Add(control);
                panel.Children.Add(other);
                var window = new Window { Width = 700, Height = 450, Content = panel };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    control.Focus();
                    HeadlessSession.Pump(window);
                    var start = editor.Matrix.Matrix.ActiveCell;
                    window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
                    HeadlessSession.Pump(window);
                    Assert.Equal(start.Column + 1, editor.Matrix.Matrix.ActiveCell.Column);
                    window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
                    HeadlessSession.Pump(window);
                    Assert.Equal(start.Row + 1, editor.Matrix.Matrix.ActiveCell.Row);
                    window.KeyPress(Key.Home, RawInputModifiers.None, PhysicalKey.Home, null);
                    HeadlessSession.Pump(window);
                    Assert.Equal(0, editor.Matrix.Matrix.ActiveCell.Column);
                    window.KeyPress(Key.End, RawInputModifiers.None, PhysicalKey.End, null);
                    HeadlessSession.Pump(window);
                    Assert.Equal(editor.Matrix.Matrix.ColumnCount - 1, editor.Matrix.Matrix.ActiveCell.Column);
                    window.KeyPress(Key.PageDown, RawInputModifiers.None, PhysicalKey.PageDown, null);
                    HeadlessSession.Pump(window);
                    Assert.Equal(editor.Matrix.Matrix.Rows.Count - 1, editor.Matrix.Matrix.ActiveCell.Row);

                    window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                    HeadlessSession.Pump(window);
                    var cellEditor = Assert.Single(
                        control.GetVisualDescendants().OfType<TextBox>(),
                        box => box.IsVisible);
                    cellEditor.Text = "0.25";
                    var activeBlock = control.GetVisualDescendants()
                        .OfType<TextBlock>()
                        .Single(block => (AutomationProperties.GetName(block) ?? string.Empty)
                            .StartsWith("Site O transition, particle Vacancy", StringComparison.Ordinal));
                    var activeBorderBefore = Assert.IsType<Border>(activeBlock.Parent);
                    other.Focus();
                    HeadlessSession.Pump(window);

                    var activeBorderAfter = Assert.IsType<Border>(activeBlock.Parent);
                    Assert.Same(activeBorderBefore, activeBorderAfter);
                    Assert.Equal(2, activeBorderAfter.BorderThickness.Left);
                    Assert.Equal("0.25", activeBlock.Text);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task PointerDragExtendsTheSelectionRectangle() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ProjectFixtures.LoadCeriaAsync();
                using var editor = new EnergySiteEnergiesEditorViewModel(
                    entry.Session,
                    new ShellRegionsViewModel(),
                    new RecordingClipboardService(),
                    new FakeStorageService());
                var control = new MatrixControl { DataContext = editor.Matrix.Matrix };
                var window = new Window { Width = 700, Height = 450, Content = control };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var start = FindCell(control, "Site O, particle O2-");
                    var target = FindCell(control, "Site O transition, particle Vacancy");
                    var startPoint = start.TranslatePoint(
                        new Avalonia.Point(start.Bounds.Width / 2, start.Bounds.Height / 2),
                        window) ?? throw new InvalidOperationException("Start cell is not attached.");
                    var targetPoint = target.TranslatePoint(
                        new Avalonia.Point(target.Bounds.Width / 2, target.Bounds.Height / 2),
                        window) ?? throw new InvalidOperationException("Target cell is not attached.");

                    window.MouseDown(startPoint, MouseButton.Left, RawInputModifiers.LeftMouseButton);
                    HeadlessSession.Pump(window);
                    window.MouseMove(targetPoint, RawInputModifiers.LeftMouseButton);
                    HeadlessSession.Pump(window);
                    window.MouseUp(targetPoint, MouseButton.Left, RawInputModifiers.LeftMouseButton);
                    HeadlessSession.Pump(window);

                    Assert.True(editor.Matrix.Matrix.Selection.RowCount >= 2);
                    Assert.True(editor.Matrix.Matrix.Selection.ColumnCount >= 2);
                }
                finally
                {
                    window.Close();
                }
            });

    private static Border FindCell(Control control, string namePrefix) =>
        control.GetVisualDescendants()
            .OfType<Border>()
            .Single(border => border.Child is TextBlock block
                && (AutomationProperties.GetName(block) ?? string.Empty).StartsWith(namePrefix, StringComparison.Ordinal));

    private sealed class RecordingEditHandler : IMatrixEditHandler
    {
        public int CommitCount { get; private set; }

        public int CopyCount { get; private set; }

        public int PasteCount { get; private set; }

        public (MatrixCellAddress Address, string Text) LastCommit { get; private set; }

        public bool IsCellEditable(MatrixCellAddress address) => true;

        public string? GetError(MatrixCellAddress address) => null;

        public MatrixEditResult Commit(MatrixCellAddress address, string text)
        {
            CommitCount++;
            LastCommit = (address, text);
            return MatrixEditResult.Applied(true);
        }

        public Task CopyAsync(MatrixSelection selection)
        {
            CopyCount++;
            return Task.CompletedTask;
        }

        public Task PasteAsync(MatrixCellAddress target)
        {
            PasteCount++;
            return Task.CompletedTask;
        }

        public void Clear(MatrixSelection selection)
        {
        }
    }
}
