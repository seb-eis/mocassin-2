// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Mocassin.App.ViewModels.Editors.Matrix;
using Mocassin.App.Views.Theming;

namespace Mocassin.App.Views.Editors.Matrix;

/// <summary>
/// The shared matrix control. The read-only branch is the 24B preview; the editable branch adds the roving active
/// cell, one tab stop, the single cell editor, and the keyboard/clipboard contract. A custom peer exposes the
/// table role; every cell and both axes carry an accessible name.
/// </summary>
internal sealed partial class MatrixControl : UserControl
{
    private readonly Dictionary<MatrixCellAddress, Border> cellBorders = [];
    private MatrixViewModel? viewModel;
    private Grid? grid;
    private TextBox? cellEditor;
    private Border? activeBorder;
    private bool cancelEditor;
    private bool isDragging;
    private MatrixCellAddress dragAnchor;

    /// <summary>
    /// Initializes the matrix control.
    /// </summary>
    public MatrixControl()
    {
        InitializeComponent();
        Focusable = false;
        DataContextChanged += (_, _) => AttachModel();
        AttachedToVisualTree += (_, _) => Rebuild();
        ThemeResource.AttachRefresh(this, Rebuild);
        KeyDown += OnKeyDown;
        PointerMoved += OnPointerMoved;
        PointerReleased += OnPointerReleased;
    }

    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new MatrixAutomationPeer(this);

    /// <summary>
    /// Focuses the control and reveals the active cell.
    /// </summary>
    public void FocusActiveCell()
    {
        if (viewModel?.IsEditable == true)
        {
            Focus();
            activeBorder?.BringIntoView();
        }
    }

    private void AttachModel()
    {
        if (viewModel is not null)
        {
            viewModel.ContentChanged -= OnContentChanged;
            viewModel.CellChanged -= OnCellChanged;
            viewModel.SelectionChanged -= OnSelectionChanged;
        }

        viewModel = DataContext as MatrixViewModel;
        Focusable = viewModel?.IsEditable == true;
        NestedEditorScope.SetIsScope(this, viewModel?.IsEditable == true);
        if (viewModel is not null)
        {
            viewModel.ContentChanged += OnContentChanged;
            viewModel.CellChanged += OnCellChanged;
            viewModel.SelectionChanged += OnSelectionChanged;
            AutomationProperties.SetName(this, viewModel.AccessibleName);
            AutomationProperties.SetHelpText(
                this,
                viewModel.IsEditable
                    ? "Editable matrix. Use arrow keys to move, Enter or F2 to edit, Escape to cancel, "
                        + "Ctrl+C/Ctrl+V to copy and paste."
                    : "Read-only matrix. Rows are donors and columns are acceptors.");
        }

        Rebuild();
    }

    private void OnContentChanged(object? sender, EventArgs args) => Rebuild();

    private void OnCellChanged(object? sender, MatrixCellAddress address)
    {
        if (viewModel is null || !cellBorders.TryGetValue(address, out var border))
        {
            return;
        }

        var cell = viewModel.GetCell(address);
        if (cell is null)
        {
            return;
        }

        ApplyCell(border, cell);
        UpdateSelectionVisuals();
        if (address == viewModel.ActiveCell)
        {
            UpdateActiveName();
        }
    }

    private void OnSelectionChanged(object? sender, EventArgs args)
    {
        UpdateSelectionVisuals();
        UpdateActiveName();
        activeBorder?.BringIntoView();
    }

    private void Rebuild()
    {
        matrixHost.Children.Clear();
        cellBorders.Clear();
        activeBorder = null;
        cellEditor = null;
        grid = null;
        if (viewModel is null)
        {
            return;
        }

        var columnCount = viewModel.ColumnCount;
        if (columnCount == 0)
        {
            return;
        }

        var editable = viewModel.IsEditable;
        grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions(string.Join(",", Enumerable.Repeat("Auto", columnCount + 1))),
            RowDefinitions = new RowDefinitions(string.Join(",", Enumerable.Repeat("Auto", viewModel.Rows.Count + 1))),
        };

        grid.Children.Add(CreateHeaderCell(
            viewModel.CornerLabel,
            column: 0,
            row: 0,
            accessibleName: "Matrix axes"));
        for (var column = 0; column < columnCount; column++)
        {
            var label = viewModel.ColumnLabels[column];
            var accessible = viewModel.ColumnAccessibleNames.IsDefaultOrEmpty
                || column >= viewModel.ColumnAccessibleNames.Length
                ? editable ? $"Particle column {label}" : $"Acceptor column {label}"
                : viewModel.ColumnAccessibleNames[column];
            grid.Children.Add(CreateHeaderCell(label, column + 1, row: 0, accessibleName: accessible));
        }

        for (var row = 0; row < viewModel.Rows.Count; row++)
        {
            var item = viewModel.Rows[row];
            var accessible = item.AccessibleName
                ?? (editable ? $"Site row {item.Label}" : $"Donor row {item.Label}");
            grid.Children.Add(CreateHeaderCell(item.Label, column: 0, row + 1, accessibleName: accessible));
            for (var column = 0; column < item.Cells.Length && column < columnCount; column++)
            {
                var address = new MatrixCellAddress(row, column);
                var cell = item.Cells[column];
                var border = CreateDataCell(cell, address, column + 1, row + 1, editable);
                cellBorders[address] = border;
                grid.Children.Add(border);
            }
        }

        if (editable)
        {
            cellEditor = CreateCellEditor();
            grid.Children.Add(cellEditor);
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

        if (editable)
        {
            UpdateSelectionVisuals();
            UpdateActiveName();
            if (viewModel.IsEditing)
            {
                ShowEditor();
            }
        }
        else
        {
            AutomationProperties.SetName(this, viewModel.AccessibleName);
        }
    }

    private Border CreateHeaderCell(string text, int column, int row, string accessibleName)
    {
        var block = new TextBlock
        {
            Text = text,
            Padding = new Thickness(6, 4),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            FontWeight = FontWeight.SemiBold,
            Foreground = FindBrush("Mocassin.ForegroundStrongBrush", Brushes.White),
        };
        AutomationProperties.SetName(block, string.IsNullOrWhiteSpace(accessibleName) ? text : accessibleName);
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

    private Border CreateDataCell(
        MatrixCellViewModel cell,
        MatrixCellAddress address,
        int column,
        int row,
        bool editable)
    {
        var block = new TextBlock
        {
            Text = cell.Text,
            Padding = new Thickness(6, 4),
            MinWidth = 64,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = FindBrush("Mocassin.ForegroundBrush", Brushes.White),
        };
        AutomationProperties.SetName(block, CellAccessibleName(cell));
        if (!string.IsNullOrWhiteSpace(cell.Tooltip))
        {
            ToolTip.SetTip(block, cell.Tooltip);
        }

        var border = new Border
        {
            BorderBrush = FindBrush("Mocassin.BorderBrush", Brushes.Gray),
            BorderThickness = FindThickness("Mocassin.BorderThickness", new Thickness(1)),
            Child = block,
        };
        Grid.SetColumn(border, column);
        Grid.SetRow(border, row);
        border.Tag = address;
        ApplyCell(border, cell);

        if (editable)
        {
            border.PointerPressed += (_, args) =>
            {
                if (!args.GetCurrentPoint(border).Properties.IsLeftButtonPressed)
                {
                    return;
                }

                Focus();
                viewModel?.Select(address, (args.KeyModifiers & KeyModifiers.Shift) != 0);
                dragAnchor = address;
                isDragging = true;
                args.Pointer.Capture(border);
                args.Handled = true;
            };
            border.DoubleTapped += (_, args) =>
            {
                viewModel?.Select(address, extend: false);
                BeginEdit();
                args.Handled = true;
            };
        }

        return border;
    }

    private TextBox CreateCellEditor()
    {
        var editor = new TextBox
        {
            IsVisible = false,
            MinWidth = 64,
            Padding = new Thickness(4, 2),
            VerticalContentAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center,
        };
        AutomationProperties.SetName(editor, "Matrix cell editor");
        editor.KeyDown += OnEditorKeyDown;
        editor.LostFocus += (_, _) =>
        {
            if (!cancelEditor && editor.IsVisible)
            {
                CommitEditor();
            }
        };
        return editor;
    }

    private void ShowEditor()
    {
        if (cellEditor is null || viewModel is null)
        {
            return;
        }

        var cell = viewModel.GetCell(viewModel.ActiveCell);
        if (cell is null)
        {
            return;
        }

        cancelEditor = false;
        Grid.SetColumn(cellEditor, viewModel.ActiveCell.Column + 1);
        Grid.SetRow(cellEditor, viewModel.ActiveCell.Row + 1);
        cellEditor.ZIndex = 2;
        cellEditor.Text = cell.Text;
        cellEditor.IsVisible = true;
        ToolTip.SetTip(cellEditor, null);
        AutomationProperties.SetHelpText(cellEditor, string.Empty);
        Dispatcher.UIThread.Post(() =>
        {
            cellEditor.Focus();
            cellEditor.SelectAll();
        });
    }

    private void BeginEdit()
    {
        if (viewModel?.BeginEdit() == true)
        {
            ShowEditor();
        }
    }

    private void CommitEditor()
    {
        if (viewModel is null || cellEditor is null)
        {
            return;
        }

        var result = viewModel.CommitActiveCell(cellEditor.Text ?? string.Empty);
        if (!result.IsSuccess)
        {
            ToolTip.SetTip(cellEditor, result.ErrorMessage);
            AutomationProperties.SetHelpText(cellEditor, result.ErrorMessage ?? "The value was refused.");
            AutomationProperties.SetName(this, result.ErrorMessage ?? "The value was refused.");
            return;
        }

        cancelEditor = true;
        cellEditor.IsVisible = false;
        cancelEditor = false;
        ReturnFocusToMatrix();
        UpdateActiveName();
    }

    private void ReturnFocusToMatrix()
    {
        Dispatcher.UIThread.Post(() =>
        {
            Focus();
            activeBorder?.BringIntoView();
        });
    }

    private void OnEditorKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key == Key.Escape)
        {
            cancelEditor = true;
            viewModel?.CancelEdit();
            if (cellEditor is not null)
            {
                cellEditor.IsVisible = false;
            }

            cancelEditor = false;
            ReturnFocusToMatrix();
            args.Handled = true;
            return;
        }

        if (args.Key == Key.Enter)
        {
            if (viewModel is null || cellEditor is null)
            {
                return;
            }

            var result = viewModel.CommitActiveCell(cellEditor.Text ?? string.Empty);
            if (!result.IsSuccess)
            {
                ToolTip.SetTip(cellEditor, result.ErrorMessage);
                AutomationProperties.SetHelpText(cellEditor, result.ErrorMessage ?? "The value was refused.");
                args.Handled = true;
                return;
            }

            cancelEditor = true;
            cellEditor.IsVisible = false;
            cancelEditor = false;
            MoveSelection(args.KeyModifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1, 0, extend: false);
            ReturnFocusToMatrix();
            args.Handled = true;
        }
    }

    private async void OnKeyDown(object? sender, KeyEventArgs args)
    {
        if (viewModel is null || cellEditor?.IsVisible == true)
        {
            return;
        }

        var modifiers = args.KeyModifiers;
        var key = args.Key;
        if (key is Key.Enter or Key.F2)
        {
            BeginEdit();
            args.Handled = true;
            return;
        }

        if (key == Key.Escape)
        {
            viewModel.Select(viewModel.ActiveCell, extend: false);
            args.Handled = true;
            return;
        }

        if (key is Key.Delete or Key.Back)
        {
            viewModel.ClearSelection();
            args.Handled = true;
            return;
        }

        if (key == Key.A && modifiers.HasFlag(KeyModifiers.Control))
        {
            if (viewModel.Rows.Count > 0 && viewModel.ColumnCount > 0)
            {
                viewModel.Select(new MatrixCellAddress(0, 0), extend: false);
                viewModel.Select(
                    new MatrixCellAddress(viewModel.Rows.Count - 1, viewModel.ColumnCount - 1),
                    extend: true);
            }

            args.Handled = true;
            return;
        }

        if (key == Key.C && modifiers.HasFlag(KeyModifiers.Control))
        {
            await viewModel.CopySelectionAsync();
            args.Handled = true;
            return;
        }

        if (key == Key.V && modifiers.HasFlag(KeyModifiers.Control))
        {
            await viewModel.PasteAtActiveCellAsync();
            args.Handled = true;
            return;
        }

        if (key == Key.X && modifiers.HasFlag(KeyModifiers.Control))
        {
            await viewModel.CopySelectionAsync();
            viewModel.ClearSelection();
            args.Handled = true;
            return;
        }

        var extend = modifiers.HasFlag(KeyModifiers.Shift);
        var rowDelta = key switch
        {
            Key.Up => -1,
            Key.Down => 1,
            Key.PageUp => -10,
            Key.PageDown => 10,
            _ => 0,
        };
        var columnDelta = key switch
        {
            Key.Left => -1,
            Key.Right => 1,
            _ => 0,
        };
        if (rowDelta != 0 || columnDelta != 0)
        {
            MoveSelection(rowDelta, columnDelta, extend);
            args.Handled = true;
            return;
        }

        var target = key switch
        {
            Key.Home => modifiers.HasFlag(KeyModifiers.Control)
                ? new MatrixCellAddress(0, 0)
                : new MatrixCellAddress(viewModel.ActiveCell.Row, 0),
            Key.End => modifiers.HasFlag(KeyModifiers.Control)
                ? new MatrixCellAddress(viewModel.Rows.Count - 1, viewModel.ColumnCount - 1)
                : new MatrixCellAddress(viewModel.ActiveCell.Row, viewModel.ColumnCount - 1),
            _ => viewModel.ActiveCell,
        };
        if (target != viewModel.ActiveCell)
        {
            viewModel.Select(target, extend);
            args.Handled = true;
        }
    }

    private void OnPointerMoved(object? sender, PointerEventArgs args)
    {
        if (!isDragging || viewModel is null)
        {
            return;
        }

        var hit = this.InputHitTest(args.GetPosition(this)) as Control;
        while (hit is not null && hit.Tag is not MatrixCellAddress)
        {
            hit = hit.Parent as Control;
        }

        if (hit?.Tag is MatrixCellAddress address && address != viewModel.ActiveCell)
        {
            viewModel.Select(address, extend: true);
        }
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs args)
    {
        if (!isDragging)
        {
            return;
        }

        isDragging = false;
        args.Pointer.Capture(null);
    }

    private void MoveSelection(int rowDelta, int columnDelta, bool extend)
    {
        if (viewModel is null || viewModel.Rows.Count == 0 || viewModel.ColumnCount == 0)
        {
            return;
        }

        var target = new MatrixCellAddress(
            Math.Clamp(viewModel.ActiveCell.Row + rowDelta, 0, viewModel.Rows.Count - 1),
            Math.Clamp(viewModel.ActiveCell.Column + columnDelta, 0, viewModel.ColumnCount - 1));
        viewModel.Select(target, extend);
    }

    private void UpdateSelectionVisuals()
    {
        if (viewModel is null)
        {
            return;
        }

        foreach (var (address, border) in cellBorders)
        {
            var cell = viewModel.GetCell(address);
            if (cell is not null)
            {
                ApplyCell(border, cell);
            }

            if (viewModel.Selection.Contains(address))
            {
                border.Background = FindBrush("Mocassin.SelectedBackground", Brushes.Transparent);
                if (border.Child is TextBlock selectedBlock && cell is not null)
                {
                    selectedBlock.Foreground = FindBrush("Mocassin.SelectedForeground", Brushes.White);
                    AutomationProperties.SetName(selectedBlock, CellAccessibleName(cell, "selected"));
                }
            }
        }

        activeBorder = cellBorders.GetValueOrDefault(viewModel.ActiveCell);
        if (activeBorder is not null)
        {
            activeBorder.BorderBrush = FindBrush("Mocassin.FocusBrush", Brushes.White);
            activeBorder.BorderThickness = new Thickness(2);
        }
    }

    private void UpdateActiveName()
    {
        if (viewModel is null)
        {
            return;
        }

        if (!viewModel.IsEditable)
        {
            AutomationProperties.SetName(this, viewModel.AccessibleName);
            return;
        }

        var cell = viewModel.GetCell(viewModel.ActiveCell);
        AutomationProperties.SetName(this, viewModel.AccessibleName);
        AutomationProperties.SetHelpText(
            this,
            cell is null ? string.Empty : $"Active cell: {CellAccessibleName(cell)}");
    }

    private static string CellAccessibleName(MatrixCellViewModel cell, string? suffix = null)
    {
        const string explicitSuffix = ", template-edited";
        var baseName = cell.AccessibleName;
        if (baseName.EndsWith(explicitSuffix, StringComparison.Ordinal))
        {
            baseName = baseName[..^explicitSuffix.Length];
        }

        var name = string.IsNullOrEmpty(suffix) ? baseName : $"{baseName}, {suffix}";
        return cell.IsExplicit ? $"{name}{explicitSuffix}" : name;
    }

    private void ApplyCell(Border border, MatrixCellViewModel cell)
    {
        border.Background = Brushes.Transparent;
        border.BorderBrush = FindBrush("Mocassin.BorderBrush", Brushes.Gray);
        border.BorderThickness = FindThickness("Mocassin.BorderThickness", new Thickness(1));
        if (border.Child is not TextBlock block)
        {
            return;
        }

        block.Text = cell.IsExplicit ? $"• {cell.Text}" : cell.Text;
        block.Background = Brushes.Transparent;
        block.Foreground = FindBrush("Mocassin.ForegroundBrush", Brushes.White);
        AutomationProperties.SetName(block, CellAccessibleName(cell));
        ToolTip.SetTip(block, cell.Tooltip);
        switch (cell.State)
        {
            case MatrixCellState.Highlighted:
                block.Background = FindBrush("Mocassin.SelectedBackground", Brushes.Transparent);
                block.Foreground = FindBrush("Mocassin.SelectedForeground", Brushes.White);
                break;
            case MatrixCellState.Barrier:
                block.Background = FindBrush("Mocassin.WarningBackground", Brushes.Transparent);
                block.Foreground = FindBrush("Mocassin.WarningForeground", Brushes.White);
                border.BorderBrush = FindBrush("Mocassin.WarningForeground", Brushes.Orange);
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

    private IBrush FindBrush(string key, IBrush fallback) => ThemeResource.Brush(this, key, fallback);

    private Thickness FindThickness(string key, Thickness fallback) => ThemeResource.Thickness(this, key, fallback);
}
