// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Mocassin.App.ViewModels.Editors.Matrix;

namespace Mocassin.App.Views.Editors.Matrix;

/// <summary>
/// The shared read-only matrix control. A custom peer exposes the table role; every cell and both axes carry an
/// accessible name. The read-only preview has no selection, sorting, or editing, and is not a focus stop.
/// </summary>
internal sealed partial class MatrixControl : UserControl
{
    private MatrixViewModel? viewModel;

    /// <summary>
    /// Initializes the matrix control.
    /// </summary>
    public MatrixControl()
    {
        InitializeComponent();
        Focusable = false;
        DataContextChanged += (_, _) => AttachModel();
        AttachedToVisualTree += (_, _) => Rebuild();
    }

    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new MatrixAutomationPeer(this);

    private void AttachModel()
    {
        if (viewModel is not null)
        {
            viewModel.ContentChanged -= OnContentChanged;
        }

        viewModel = DataContext as MatrixViewModel;
        if (viewModel is not null)
        {
            viewModel.ContentChanged += OnContentChanged;
            AutomationProperties.SetName(this, viewModel.AccessibleName);
            AutomationProperties.SetHelpText(
                this,
                "Read-only matrix. Rows are donors and columns are acceptors.");
        }

        Rebuild();
    }

    private void OnContentChanged(object? sender, EventArgs args)
    {
        if (viewModel is not null)
        {
            AutomationProperties.SetName(this, viewModel.AccessibleName);
        }

        Rebuild();
    }

    private void Rebuild()
    {
        matrixHost.Children.Clear();
        if (viewModel is null)
        {
            return;
        }

        var columnCount = viewModel.ColumnCount;
        if (columnCount == 0)
        {
            return;
        }

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions(string.Join(",", Enumerable.Repeat("Auto", columnCount + 1))),
            RowDefinitions = new RowDefinitions(string.Join(",", Enumerable.Repeat("Auto", viewModel.Rows.Count + 1))),
        };

        grid.Children.Add(CreateCell(
            viewModel.CornerLabel,
            column: 0,
            row: 0,
            header: true,
            accessibleName: "Matrix axes"));
        for (var column = 0; column < columnCount; column++)
        {
            grid.Children.Add(CreateCell(
                viewModel.ColumnLabels[column],
                column + 1,
                row: 0,
                header: true,
                accessibleName: $"Acceptor column {viewModel.ColumnLabels[column]}"));
        }

        for (var row = 0; row < viewModel.Rows.Count; row++)
        {
            var item = viewModel.Rows[row];
            grid.Children.Add(CreateCell(
                item.Label,
                column: 0,
                row + 1,
                header: true,
                accessibleName: $"Donor row {item.Label}"));
            for (var column = 0; column < item.Cells.Length && column < columnCount; column++)
            {
                grid.Children.Add(CreateCell(
                    item.Cells[column].Text,
                    column + 1,
                    row + 1,
                    accessibleName: item.Cells[column].AccessibleName,
                    cell: item.Cells[column]));
            }
        }

        matrixHost.Children.Add(new TextBlock
        {
            Text = viewModel.Title,
            FontWeight = FontWeight.SemiBold,
            Foreground = FindBrush("Mocassin.ForegroundStrongBrush", Brushes.White),
            Margin = new Thickness(0, 0, 0, 4),
        });
        matrixHost.Children.Add(grid);
        if (viewModel.HasNotes)
        {
            matrixHost.Children.Add(new TextBlock
            {
                Text = viewModel.Notes,
                Foreground = FindBrush("Mocassin.ForegroundMutedBrush", Brushes.Gray),
                TextWrapping = TextWrapping.Wrap,
                Classes = { "caption" },
            });
        }
    }

    private Border CreateCell(
        string text,
        int column,
        int row,
        bool header = false,
        string accessibleName = "",
        MatrixCellViewModel? cell = null)
    {
        var block = new TextBlock
        {
            Text = text,
            Padding = new Thickness(6, 4),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            FontWeight = header ? FontWeight.SemiBold : FontWeight.Normal,
            Foreground = header
                ? FindBrush("Mocassin.ForegroundStrongBrush", Brushes.White)
                : FindBrush("Mocassin.ForegroundBrush", Brushes.White),
        };
        AutomationProperties.SetName(block, string.IsNullOrWhiteSpace(accessibleName) ? text : accessibleName);

        if (cell is not null)
        {
            if (!string.IsNullOrWhiteSpace(cell.Tooltip))
            {
                ToolTip.SetTip(block, cell.Tooltip);
            }

            switch (cell.State)
            {
                case MatrixCellState.Highlighted:
                    block.Background = FindBrush("Mocassin.SelectedBackground", Brushes.Transparent);
                    block.Foreground = FindBrush("Mocassin.SelectedForeground", Brushes.White);
                    break;
                case MatrixCellState.Invalid:
                    block.Background = FindBrush("Mocassin.ErrorBackground", Brushes.Transparent);
                    block.Foreground = FindBrush("Mocassin.ErrorForeground", Brushes.White);
                    break;
                case MatrixCellState.Disabled:
                    block.Foreground = FindBrush("Mocassin.DisabledForegroundBrush", Brushes.Gray);
                    break;
            }
        }

        var border = new Border
        {
            BorderBrush = FindBrush("Mocassin.BorderBrush", Brushes.Gray),
            BorderThickness = FindThickness("Mocassin.BorderThickness", new Thickness(1)),
            Child = block,
        };
        Grid.SetColumn(border, column);
        Grid.SetRow(border, row);
        return border;
    }

    private IBrush FindBrush(string key, IBrush fallback) =>
        this.TryFindResource(key, out var value) && value is IBrush brush ? brush : fallback;

    private Thickness FindThickness(string key, Thickness fallback) =>
        this.TryFindResource(key, out var value) && value is Thickness thickness ? thickness : fallback;
}
