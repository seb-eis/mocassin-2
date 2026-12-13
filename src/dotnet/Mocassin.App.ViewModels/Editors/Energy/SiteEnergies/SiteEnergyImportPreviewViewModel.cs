// SPDX-License-Identifier: MIT

using System.Collections.Immutable;

namespace Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;

/// <summary>
/// The parsed CSV import preview. Applying it replaces the complete site-energy table.
/// </summary>
internal sealed class SiteEnergyImportPreviewViewModel
{
    /// <summary>
    /// Initializes a preview.
    /// </summary>
    /// <param name="fileName">The selected file name.</param>
    /// <param name="cells">The non-zero cells.</param>
    public SiteEnergyImportPreviewViewModel(string fileName, ImmutableArray<SiteEnergyCellValue> cells)
    {
        FileName = fileName ?? string.Empty;
        Cells = cells.IsDefault ? [] : cells;
    }

    /// <summary>Gets the selected file name.</summary>
    public string FileName { get; }

    /// <summary>Gets the non-zero cells.</summary>
    public ImmutableArray<SiteEnergyCellValue> Cells { get; }

    /// <summary>Gets the distinct site count.</summary>
    public int SiteCount => Cells.Select(static cell => cell.SiteId).Distinct().Count();

    /// <summary>Gets the non-zero entry count.</summary>
    public int EntryCount => Cells.Length;

    /// <summary>Gets the preview text.</summary>
    public string Summary => $"{FileName}: replace all site energies with {EntryCount} non-zero entry/entries on {SiteCount} site(s).";
}
