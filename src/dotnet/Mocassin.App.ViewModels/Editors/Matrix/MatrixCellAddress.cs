// SPDX-License-Identifier: MIT

namespace Mocassin.App.ViewModels.Editors.Matrix;

/// <summary>
/// One zero-based row/column address inside the visible matrix page.
/// </summary>
/// <param name="Row">The zero-based row index.</param>
/// <param name="Column">The zero-based column index.</param>
internal readonly record struct MatrixCellAddress(int Row, int Column);
