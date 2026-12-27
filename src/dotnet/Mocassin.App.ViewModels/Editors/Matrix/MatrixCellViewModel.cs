// SPDX-License-Identifier: MIT

using System.Collections.Immutable;

namespace Mocassin.App.ViewModels.Editors.Matrix;

/// <summary>
/// The presentation state of one read-only matrix cell.
/// </summary>
internal enum MatrixCellState
{
    /// <summary>The cell is a normal value.</summary>
    Normal,

    /// <summary>The cell is a non-zero value that is emphasised.</summary>
    Highlighted,

    /// <summary>The cell is a non-zero site-energy barrier value on an unstable site.</summary>
    Barrier,

    /// <summary>The cell is invalid or unavailable.</summary>
    Invalid,

    /// <summary>The cell is disabled.</summary>
    Disabled,
}

/// <summary>
/// One read-only matrix cell with its text, tooltip, presentation state, and accessible name.
/// </summary>
internal sealed record MatrixCellViewModel(
    string Text,
    string? Tooltip,
    MatrixCellState State,
    string AccessibleName)
{
    /// <summary>Gets a value indicating whether the cell accepts a value in editable mode.</summary>
    public bool IsEditable { get; init; }

    /// <summary>Gets a value indicating whether the cell is an unstable-site barrier value.</summary>
    public bool IsUnstableBarrier { get; init; }

    /// <summary>Gets the optional diagnostic code shown for an invalid cell.</summary>
    public string? ErrorCode { get; init; }

    /// <summary>Gets a value indicating whether the cell stores an explicit template value.</summary>
    public bool IsExplicit { get; init; }
}

/// <summary>
/// One matrix row. The label is the row-axis value; <see cref="AccessibleName"/> overrides the preview fallback.
/// </summary>
internal sealed record MatrixRowViewModel(string Label, ImmutableArray<MatrixCellViewModel> Cells)
{
    /// <summary>Gets the optional accessible name for the row header.</summary>
    public string? AccessibleName { get; init; }
}
