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
    string AccessibleName);

/// <summary>
/// One read-only matrix row. The label is the row-axis value.
/// </summary>
internal sealed record MatrixRowViewModel(string Label, ImmutableArray<MatrixCellViewModel> Cells);
