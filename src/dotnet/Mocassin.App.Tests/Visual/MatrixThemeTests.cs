// SPDX-License-Identifier: MIT

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors.Matrix;
using Mocassin.App.ViewModels.Settings;
using Mocassin.App.Views.Editors.Matrix;

namespace Mocassin.App.Tests.Visual;

/// <summary>
/// Pins the shared matrix's theme resolution, editable selection foreground, and live high-contrast refresh.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class MatrixThemeTests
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
    public Task MatrixResolvesThemeBrushesInLightDarkAndHighContrast() =>
        HeadlessSession.DispatchAsync(
            () =>
            {
                AssertTheme(lightTheme, "#333333", "#1F1F1F", "#E0E0E0", 1d, "#CCE5FF", "#1F1F1F");
                AssertTheme(darkTheme, "#D4D4D4", "#FFFFFF", "#3C3C3C", 1d, "#094771", "#FFFFFF");
                AssertTheme(highContrastTheme, "#FFFFFF", "#FFFFFF", "#FFD700", 2d, "#FFD700", "#000000");
            });

    [Fact]
    public Task MatrixHighContrastToggleAfterRealizationRefreshesBrushesAndBorderThickness() =>
        HeadlessSession.DispatchAsync(
            () =>
            {
                using var appearance = new ApplicationAppearance();
                appearance.Apply(darkTheme);
                var matrix = CreateMatrix();
                var control = new MatrixControl { DataContext = matrix };
                var window = new Window { Width = 500, Height = 320, Content = control };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    AssertMatrixColors(control, "#D4D4D4", "#FFFFFF", "#3C3C3C", 1d, "#094771", "#FFFFFF");

                    appearance.Apply(highContrastTheme);
                    HeadlessSession.Pump(window);
                    AssertMatrixColors(control, "#FFFFFF", "#FFFFFF", "#FFD700", 2d, "#FFD700", "#000000");

                    appearance.Apply(darkTheme);
                    HeadlessSession.Pump(window);
                    AssertMatrixColors(control, "#D4D4D4", "#FFFFFF", "#3C3C3C", 1d, "#094771", "#FFFFFF");
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task MatrixLiveLightDarkSwitchAfterRealizationRefreshesBrushes() =>
        HeadlessSession.DispatchAsync(
            () =>
            {
                using var appearance = new ApplicationAppearance();
                appearance.Apply(lightTheme);
                var matrix = CreateMatrix();
                var control = new MatrixControl { DataContext = matrix };
                var window = new Window { Width = 500, Height = 320, Content = control };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    AssertMatrixColors(control, "#333333", "#1F1F1F", "#E0E0E0", 1d, "#CCE5FF", "#1F1F1F");
                    appearance.Apply(darkTheme);
                    HeadlessSession.Pump(window);
                    AssertMatrixColors(control, "#D4D4D4", "#FFFFFF", "#3C3C3C", 1d, "#094771", "#FFFFFF");
                    appearance.Apply(lightTheme);
                    HeadlessSession.Pump(window);
                    AssertMatrixColors(control, "#333333", "#1F1F1F", "#E0E0E0", 1d, "#CCE5FF", "#1F1F1F");
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task EditableSelectionUsesSelectedBackgroundAndForeground() =>
        HeadlessSession.DispatchAsync(
            () =>
            {
                using var appearance = new ApplicationAppearance();
                appearance.Apply(darkTheme);
                var matrix = new MatrixViewModel();
                matrix.EnableEditing(new NoopEditHandler());
                matrix.Set(
                    "Editable",
                    "Editable matrix",
                    "Row \\ Column",
                    ["A"],
                    [new MatrixRowViewModel("R", [new MatrixCellViewModel("7", null, MatrixCellState.Normal, "R to A: 7")])]);
                matrix.Select(new MatrixCellAddress(0, 0), extend: false);
                var control = new MatrixControl { DataContext = matrix };
                var window = new Window { Width = 400, Height = 240, Content = control };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var cell = FindCellText(control, "7");
                    var border = Assert.IsType<Border>(cell.Parent);
                    AssertColor("#094771", border.Background);
                    AssertColor("#FFFFFF", cell.Foreground);
                }
                finally
                {
                    window.Close();
                }
            });

    private static void AssertTheme(
        AppSettings settings,
        string cellForeground,
        string headerForeground,
        string borderBrush,
        double borderThickness,
        string highlightedBackground,
        string highlightedForeground)
    {
        using var appearance = new ApplicationAppearance();
        appearance.Apply(settings);
        var matrix = CreateMatrix();
        var control = new MatrixControl { DataContext = matrix };
        var window = new Window { Width = 500, Height = 320, Content = control };
        window.Show();
        HeadlessSession.Pump(window);
        try
        {
            AssertMatrixColors(
                control,
                cellForeground,
                headerForeground,
                borderBrush,
                borderThickness,
                highlightedBackground,
                highlightedForeground);
        }
        finally
        {
            window.Close();
        }
    }

    private static void AssertMatrixColors(
        MatrixControl control,
        string cellForeground,
        string headerForeground,
        string borderBrush,
        double borderThickness,
        string highlightedBackground,
        string highlightedForeground)
    {
        var normal = FindCellText(control, "1");
        AssertColor(cellForeground, normal.Foreground);
        var normalBorder = Assert.IsType<Border>(normal.Parent);
        AssertColor(borderBrush, normalBorder.BorderBrush);
        Assert.Equal(borderThickness, normalBorder.BorderThickness.Left);

        var header = control.GetVisualDescendants().OfType<TextBlock>()
            .Single(block => AutomationProperties.GetName(block) == "Acceptor column A");
        AssertColor(headerForeground, header.Foreground);

        var highlighted = FindCellText(control, "2");
        AssertColor(highlightedBackground, highlighted.Background);
        AssertColor(highlightedForeground, highlighted.Foreground);
    }

    private static MatrixViewModel CreateMatrix()
    {
        var matrix = new MatrixViewModel();
        matrix.Set(
            "Test",
            "Test matrix",
            "Row \\ Column",
            ["A"],
            [
                new MatrixRowViewModel("Normal", [new MatrixCellViewModel("1", null, MatrixCellState.Normal, "Normal to A: 1")]),
                new MatrixRowViewModel("Highlighted", [new MatrixCellViewModel("2", null, MatrixCellState.Highlighted, "Highlighted to A: 2")]),
                new MatrixRowViewModel("Barrier", [new MatrixCellViewModel("3", null, MatrixCellState.Barrier, "Barrier to A: 3")]),
                new MatrixRowViewModel("Invalid", [new MatrixCellViewModel("4", null, MatrixCellState.Invalid, "Invalid to A: 4")]),
            ]);
        return matrix;
    }

    private static TextBlock FindCellText(Control control, string text) =>
        control.GetVisualDescendants().OfType<TextBlock>()
            .Single(block => block.Text == text);

    private static void AssertColor(string expected, IBrush? actual)
    {
        var color = Assert.IsAssignableFrom<ISolidColorBrush>(actual).Color;
        Assert.Equal(Color.Parse(expected), color);
    }

    private sealed class NoopEditHandler : IMatrixEditHandler
    {
        public bool IsCellEditable(MatrixCellAddress address) => true;

        public string? GetError(MatrixCellAddress address) => null;

        public MatrixEditResult Commit(MatrixCellAddress address, string text) => MatrixEditResult.Applied(true);

        public Task CopyAsync(MatrixSelection selection) => Task.CompletedTask;

        public Task PasteAsync(MatrixCellAddress target) => Task.CompletedTask;

        public void Clear(MatrixSelection selection)
        {
        }
    }
}
