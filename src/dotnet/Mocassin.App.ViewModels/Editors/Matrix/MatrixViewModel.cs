// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Mocassin.App.ViewModels.Editors.Matrix;

/// <summary>
/// The shared matrix state: a title, both axes, a cell grid, an optional explanatory note, and an optional edit
/// handler. The 24B previews and the site-energy editor share the control; the previews install no handler.
/// </summary>
internal sealed class MatrixViewModel : ObservableObject
{
    private string title = string.Empty;
    private string accessibleName = "Matrix";
    private string cornerLabel = string.Empty;
    private ImmutableArray<string> columnLabels = [];
    private ImmutableArray<string> columnAccessibleNames = [];
    private string notes = string.Empty;
    private IMatrixEditHandler? editHandler;
    private MatrixSelection selection;
    private MatrixCellAddress activeCell;
    private bool isEditing;

    /// <summary>Gets the matrix title.</summary>
    public string Title
    {
        get => title;
        private set => SetProperty(ref title, value);
    }

    /// <summary>Gets the accessible name of the matrix surface.</summary>
    public string AccessibleName
    {
        get => accessibleName;
        private set => SetProperty(ref accessibleName, value);
    }

    /// <summary>Gets the label of the corner cell that names the two axes.</summary>
    public string CornerLabel
    {
        get => cornerLabel;
        private set => SetProperty(ref cornerLabel, value);
    }

    /// <summary>Gets the column-axis labels in source order.</summary>
    public ImmutableArray<string> ColumnLabels
    {
        get => columnLabels;
        private set
        {
            if (SetProperty(ref columnLabels, value))
            {
                OnPropertyChanged(nameof(ColumnCount));
            }
        }
    }

    /// <summary>Gets the optional accessible names for the column headers.</summary>
    public ImmutableArray<string> ColumnAccessibleNames
    {
        get => columnAccessibleNames;
        private set => SetProperty(ref columnAccessibleNames, value);
    }

    /// <summary>Gets the number of data columns.</summary>
    public int ColumnCount => ColumnLabels.IsDefault ? 0 : ColumnLabels.Length;

    /// <summary>Gets the rows in source order; each row carries its own axis label.</summary>
    public ObservableCollection<MatrixRowViewModel> Rows { get; } = [];

    /// <summary>Gets the optional edit handler; null means the read-only preview mode.</summary>
    public IMatrixEditHandler? EditHandler => editHandler;

    /// <summary>Gets a value indicating whether the matrix is read-only.</summary>
    public bool IsReadOnly => editHandler is null;

    /// <summary>Gets a value indicating whether the matrix is editable.</summary>
    public bool IsEditable => editHandler is not null;

    /// <summary>Gets the current rectangular selection.</summary>
    public MatrixSelection Selection
    {
        get => selection;
        private set => SetProperty(ref selection, value);
    }

    /// <summary>Gets the roving active cell.</summary>
    public MatrixCellAddress ActiveCell
    {
        get => activeCell;
        private set => SetProperty(ref activeCell, value);
    }

    /// <summary>Gets a value indicating whether the single cell editor is open.</summary>
    public bool IsEditing
    {
        get => isEditing;
        private set => SetProperty(ref isEditing, value);
    }

    /// <summary>Gets the explanatory note shown below the matrix.</summary>
    public string Notes
    {
        get => notes;
        private set
        {
            if (SetProperty(ref notes, value))
            {
                OnPropertyChanged(nameof(HasNotes));
            }
        }
    }

    /// <summary>Gets a value indicating whether an explanatory note is present.</summary>
    public bool HasNotes => !string.IsNullOrWhiteSpace(Notes);

    /// <summary>Gets a value indicating whether the matrix has data.</summary>
    public bool HasData => Rows.Count > 0;

    /// <summary>
    /// Raised once after <see cref="Set"/> replaces the whole matrix, so a view rebuilds the grid once rather than
    /// once per property.
    /// </summary>
    public event EventHandler? ContentChanged;

    /// <summary>Raised after one cell is updated in place; the view must not rebuild the page.</summary>
    public event EventHandler<MatrixCellAddress>? CellChanged;

    /// <summary>Raised when the selection or active cell moves.</summary>
    public event EventHandler? SelectionChanged;

    /// <summary>
    /// Enables editing with a domain handler.
    /// </summary>
    /// <param name="handler">The edit handler.</param>
    public void EnableEditing(IMatrixEditHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        editHandler = handler;
        OnPropertyChanged(nameof(EditHandler));
        OnPropertyChanged(nameof(IsReadOnly));
        OnPropertyChanged(nameof(IsEditable));
        ClampSelection();
    }

    /// <summary>
    /// Replaces the matrix content.
    /// </summary>
    /// <param name="title">The matrix title, for example the chain position.</param>
    /// <param name="accessibleName">The accessible name of the matrix surface.</param>
    /// <param name="cornerLabel">The corner cell that names the axes.</param>
    /// <param name="columnLabels">The column-axis labels in source order.</param>
    /// <param name="rows">The rows in source order.</param>
    /// <param name="notes">The optional explanatory note.</param>
    /// <param name="columnAccessibleNames">The optional domain accessible names for the column headers.</param>
    public void Set(
        string title,
        string accessibleName,
        string cornerLabel,
        IEnumerable<string> columnLabels,
        IEnumerable<MatrixRowViewModel> rows,
        string? notes = null,
        IEnumerable<string>? columnAccessibleNames = null)
    {
        ArgumentNullException.ThrowIfNull(columnLabels);
        ArgumentNullException.ThrowIfNull(rows);
        Title = title ?? string.Empty;
        AccessibleName = accessibleName ?? "Matrix";
        CornerLabel = cornerLabel ?? string.Empty;
        ColumnLabels = [.. columnLabels];
        ColumnAccessibleNames = columnAccessibleNames is null ? [] : [.. columnAccessibleNames];
        Rows.Clear();
        foreach (var row in rows)
        {
            Rows.Add(row);
        }

        Notes = notes ?? string.Empty;
        IsEditing = false;
        ClampSelection();
        OnPropertyChanged(nameof(HasData));
        ContentChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Updates one cell in place and raises <see cref="CellChanged"/> for that address only.
    /// </summary>
    /// <param name="address">The cell address.</param>
    /// <param name="cell">The new cell state.</param>
    public void UpdateCell(MatrixCellAddress address, MatrixCellViewModel cell)
    {
        ArgumentNullException.ThrowIfNull(cell);
        if (!IsInBounds(address))
        {
            throw new ArgumentOutOfRangeException(nameof(address));
        }

        var row = Rows[address.Row];
        if (address.Column >= row.Cells.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(address));
        }

        Rows[address.Row] = row with { Cells = row.Cells.SetItem(address.Column, cell) };
        CellChanged?.Invoke(this, address);
    }

    /// <summary>
    /// Gets one cell, or null when the address is outside the page.
    /// </summary>
    /// <param name="address">The cell address.</param>
    /// <returns>The cell, or <see langword="null"/>.</returns>
    public MatrixCellViewModel? GetCell(MatrixCellAddress address) =>
        IsInBounds(address) && address.Column < Rows[address.Row].Cells.Length
            ? Rows[address.Row].Cells[address.Column]
            : null;

    /// <summary>
    /// Moves or extends the selection.
    /// </summary>
    /// <param name="address">The new focus cell.</param>
    /// <param name="extend">Whether to keep the anchor and extend.</param>
    public void Select(MatrixCellAddress address, bool extend)
    {
        var clamped = Clamp(address);
        IsEditing = false;
        Selection = extend ? Selection.ExtendTo(clamped) : MatrixSelection.Single(clamped);
        ActiveCell = clamped;
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Opens the single cell editor on the active cell.</summary>
    /// <returns><see langword="true"/> when the cell is editable.</returns>
    public bool BeginEdit()
    {
        if (editHandler is null || !editHandler.IsCellEditable(ActiveCell))
        {
            return false;
        }

        IsEditing = true;
        return true;
    }

    /// <summary>Closes the cell editor without committing.</summary>
    public void CancelEdit() => IsEditing = false;

    /// <summary>
    /// Commits the active cell text through the edit handler.
    /// </summary>
    /// <param name="text">The entered invariant text.</param>
    /// <returns>The edit result.</returns>
    public MatrixEditResult CommitActiveCell(string text)
    {
        if (editHandler is null)
        {
            return MatrixEditResult.Rejected("The matrix is read-only.");
        }

        var result = editHandler.Commit(ActiveCell, text);
        if (result.IsSuccess)
        {
            IsEditing = false;
        }

        return result;
    }

    /// <summary>Copies the selected rectangle through the edit handler.</summary>
    /// <returns>A task that completes when the clipboard is written.</returns>
    public Task CopySelectionAsync() =>
        editHandler?.CopyAsync(Selection) ?? Task.CompletedTask;

    /// <summary>Pastes the clipboard block at the active cell through the edit handler.</summary>
    /// <returns>A task that completes when the paste is applied or refused.</returns>
    public Task PasteAtActiveCellAsync() =>
        editHandler?.PasteAsync(ActiveCell) ?? Task.CompletedTask;

    /// <summary>Clears the selected rectangle through the edit handler.</summary>
    public void ClearSelection() => editHandler?.Clear(Selection);

    private void ClampSelection()
    {
        if (Rows.Count == 0 || ColumnCount == 0)
        {
            Selection = default;
            ActiveCell = default;
            return;
        }

        var clamped = Clamp(ActiveCell);
        ActiveCell = clamped;
        Selection = MatrixSelection.Single(clamped);
    }

    private bool IsInBounds(MatrixCellAddress address) =>
        address.Row >= 0
        && address.Row < Rows.Count
        && address.Column >= 0
        && address.Column < ColumnCount;

    private MatrixCellAddress Clamp(MatrixCellAddress address)
    {
        if (Rows.Count == 0 || ColumnCount == 0)
        {
            return default;
        }

        return new MatrixCellAddress(
            Math.Clamp(address.Row, 0, Rows.Count - 1),
            Math.Clamp(address.Column, 0, ColumnCount - 1));
    }
}
