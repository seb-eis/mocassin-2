// SPDX-License-Identifier: MIT

namespace Mocassin.App.ViewModels.Editors.Matrix;

/// <summary>
/// The edit seam between the generic matrix control and one domain. The 24B previews install no handler; the
/// site-energy matrix implements it.
/// </summary>
internal interface IMatrixEditHandler
{
    /// <summary>
    /// Determines whether a cell can be edited.
    /// </summary>
    /// <param name="address">The visible cell address.</param>
    /// <returns><see langword="true"/> when the cell accepts a value.</returns>
    public bool IsCellEditable(MatrixCellAddress address);

    /// <summary>
    /// Gets the inline cell error, if any.
    /// </summary>
    /// <param name="address">The visible cell address.</param>
    /// <returns>The error text, or <see langword="null"/>.</returns>
    public string? GetError(MatrixCellAddress address);

    /// <summary>
    /// Commits one cell text.
    /// </summary>
    /// <param name="address">The visible cell address.</param>
    /// <param name="text">The entered invariant text.</param>
    /// <returns>The edit result.</returns>
    public MatrixEditResult Commit(MatrixCellAddress address, string text);

    /// <summary>
    /// Copies the selected rectangle as TSV.
    /// </summary>
    /// <param name="selection">The selection.</param>
    /// <returns>A task that completes when the clipboard is written.</returns>
    public Task CopyAsync(MatrixSelection selection);

    /// <summary>
    /// Pastes the clipboard block at the target cell.
    /// </summary>
    /// <param name="target">The top-left target cell.</param>
    /// <returns>A task that completes when the paste is applied or refused.</returns>
    public Task PasteAsync(MatrixCellAddress target);

    /// <summary>
    /// Clears the selected rectangle to zero.
    /// </summary>
    /// <param name="selection">The selection.</param>
    public void Clear(MatrixSelection selection);
}
