// SPDX-License-Identifier: MIT

namespace Mocassin.App.ViewModels.Editors.ModelTable;

/// <summary>
/// One model-table column. Header and rows consume the same list, so a header cannot drift from its cells.
/// </summary>
/// <param name="Header">The visible header text.</param>
/// <param name="Width">The framework-neutral width.</param>
/// <param name="Minimum">The minimum pixel width the view enforces.</param>
/// <param name="SortKind">The typed comparer.</param>
/// <param name="IsSortable">Whether a header click may sort by this column.</param>
/// <param name="AccessibleHeader">
/// The full accessible header wording; defaults to <paramref name="Header"/> when null or blank.
/// </param>
/// <param name="AbsentSortsLast">
/// Whether absent (<c>—</c>) cells sort after present values in both directions.
/// </param>
internal sealed record ModelColumn(
    string Header,
    ModelColumnWidth Width,
    double Minimum = 48d,
    ModelSortKind SortKind = ModelSortKind.Text,
    bool IsSortable = true,
    string? AccessibleHeader = null,
    bool AbsentSortsLast = false)
{
    /// <summary>Gets the accessible header text, falling back to the visible header.</summary>
    public string AccessibleHeaderText =>
        string.IsNullOrWhiteSpace(AccessibleHeader) ? Header : AccessibleHeader;
}
