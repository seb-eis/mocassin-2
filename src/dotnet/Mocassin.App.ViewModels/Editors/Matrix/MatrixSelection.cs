// SPDX-License-Identifier: MIT

namespace Mocassin.App.ViewModels.Editors.Matrix;

/// <summary>
/// A rectangular matrix selection from an anchor cell to a focus cell.
/// </summary>
/// <param name="Anchor">The fixed corner of the selection.</param>
/// <param name="Focus">The moving corner of the selection.</param>
internal readonly record struct MatrixSelection(MatrixCellAddress Anchor, MatrixCellAddress Focus)
{
    /// <summary>
    /// Creates a one-cell selection.
    /// </summary>
    /// <param name="address">The selected cell.</param>
    /// <returns>The selection.</returns>
    public static MatrixSelection Single(MatrixCellAddress address) => new(address, address);

    /// <summary>Gets the smallest row index.</summary>
    public int MinRow => Math.Min(Anchor.Row, Focus.Row);

    /// <summary>Gets the largest row index.</summary>
    public int MaxRow => Math.Max(Anchor.Row, Focus.Row);

    /// <summary>Gets the smallest column index.</summary>
    public int MinColumn => Math.Min(Anchor.Column, Focus.Column);

    /// <summary>Gets the largest column index.</summary>
    public int MaxColumn => Math.Max(Anchor.Column, Focus.Column);

    /// <summary>Gets the selected row count.</summary>
    public int RowCount => MaxRow - MinRow + 1;

    /// <summary>Gets the selected column count.</summary>
    public int ColumnCount => MaxColumn - MinColumn + 1;

    /// <summary>
    /// Extends the selection to a new focus cell.
    /// </summary>
    /// <param name="address">The new focus cell.</param>
    /// <returns>The extended selection.</returns>
    public MatrixSelection ExtendTo(MatrixCellAddress address) => this with { Focus = address };

    /// <summary>
    /// Determines whether a cell is inside the selection.
    /// </summary>
    /// <param name="address">The cell.</param>
    /// <returns><see langword="true"/> when the cell is selected.</returns>
    public bool Contains(MatrixCellAddress address) =>
        address.Row >= MinRow
        && address.Row <= MaxRow
        && address.Column >= MinColumn
        && address.Column <= MaxColumn;
}
