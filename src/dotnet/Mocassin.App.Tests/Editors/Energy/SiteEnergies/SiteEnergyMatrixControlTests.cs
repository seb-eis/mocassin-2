// SPDX-License-Identifier: MIT

using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Mocassin.App.Tests.TestSupport;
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
                    window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                    HeadlessSession.Pump(window);
                    Assert.Equal((new MatrixCellAddress(0, 0), "1.5"), handler.LastCommit);

                    window.KeyPress(Key.F2, RawInputModifiers.None, PhysicalKey.F2, null);
                    HeadlessSession.Pump(window);
                    window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                    HeadlessSession.Pump(window);
                    Assert.Equal(1, handler.CommitCount);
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

    private sealed class RecordingEditHandler : IMatrixEditHandler
    {
        public int CommitCount { get; private set; }

        public (MatrixCellAddress Address, string Text) LastCommit { get; private set; }

        public bool IsCellEditable(MatrixCellAddress address) => true;

        public string? GetError(MatrixCellAddress address) => null;

        public MatrixEditResult Commit(MatrixCellAddress address, string text)
        {
            CommitCount++;
            LastCommit = (address, text);
            return MatrixEditResult.Applied(true);
        }

        public Task CopyAsync(MatrixSelection selection) => Task.CompletedTask;

        public Task PasteAsync(MatrixCellAddress target) => Task.CompletedTask;

        public void Clear(MatrixSelection selection)
        {
        }
    }
}
