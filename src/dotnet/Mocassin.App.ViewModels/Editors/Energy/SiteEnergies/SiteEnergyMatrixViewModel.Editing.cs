// SPDX-License-Identifier: MIT

using System.Globalization;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.Matrix;
using Mocassin.Core.Model.Energy;

namespace Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;

/// <summary>Editing half of the site-energy matrix state.</summary>
internal sealed partial class SiteEnergyMatrixViewModel
{
    /// <inheritdoc />
    public bool IsCellEditable(MatrixCellAddress address) =>
        TryMap(address, out var site, out var particle)
        && CanBulkEdit
        && SiteEnergyTable.IsValidCombination(project, site.Id, particle);

    /// <inheritdoc />
    public string? GetError(MatrixCellAddress address)
    {
        if (!TryMap(address, out var site, out var particle))
        {
            return "The cell is outside the visible matrix.";
        }

        return invalidPairs.TryGetValue((site.Id.Value, particle.Value), out var entry)
            ? $"{entry.Code}: {entry.Message}"
            : null;
    }

    /// <inheritdoc />
    public MatrixEditResult Commit(MatrixCellAddress address, string text)
    {
        if (!TryMap(address, out var site, out var particle))
        {
            return MatrixEditResult.Rejected("The cell is outside the visible matrix.");
        }

        if (!IsCellEditable(address))
        {
            return MatrixEditResult.Rejected(GetError(address) ?? "The cell is not editable.");
        }

        var value = 0d;
        if (!string.IsNullOrWhiteSpace(text)
            && !double.TryParse(
                text.Trim(),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out value))
        {
            return MatrixEditResult.Rejected("Enter a finite invariant number or leave the cell blank for 0 eV.");
        }

        if (!double.IsFinite(value)
            || value < EnergyLimits.MinEnergy.Value
            || value > EnergyLimits.MaxEnergy.Value)
        {
            return MatrixEditResult.Rejected("Site energy must be finite and within -100..100 eV.");
        }

        var selectedTemplate = template!;
        var table = SiteEnergyTable.SetCell(project, selectedTemplate, site.Id, particle, value);
        if (!table.IsSuccess)
        {
            return MatrixEditResult.Rejected(table.Error ?? "The site energy was refused.");
        }

        var replacement = selectedTemplate with { SiteEnergies = table.Entries };
        pendingLocalSiteId = site.Id.Value;
        pendingLocalParticleId = particle;
        EditApplyResult result;
        try
        {
            result = host is not null
                ? host.CommitTemplate(replacement, "Set site energy", 4096)
                : coordinator.Apply(
                    "Set site energy",
                    (editor, candidate) => editor.UpdateParameterizationTemplate(candidate, replacement));
        }
        finally
        {
            pendingLocalSiteId = null;
            pendingLocalParticleId = null;
        }

        if (result.Outcome == EditApplyOutcome.Applied)
        {
            StatusMessage = result.HasChange ? null : "No changes.";
            return MatrixEditResult.Applied(result.HasChange);
        }

        StatusMessage = result.Message ?? "The site energy was refused.";
        return MatrixEditResult.Rejected(StatusMessage);
    }

    /// <inheritdoc />
    public async Task CopyAsync(MatrixSelection selection)
    {
        if (!CanEdit || template is null)
        {
            return;
        }

        var rows = new List<IReadOnlyList<string>>();
        for (var row = selection.MinRow; row <= selection.MaxRow; row++)
        {
            var values = new List<string>();
            for (var column = selection.MinColumn; column <= selection.MaxColumn; column++)
            {
                var cell = Matrix.GetCell(new MatrixCellAddress(row, column));
                values.Add(cell is null || cell.State == MatrixCellState.Disabled ? string.Empty : cell.Text);
            }

            rows.Add(values);
        }

        await clipboard.SetTextAsync(MatrixClipboard.Format(rows));
        StatusMessage = $"Copied {rows.Count} × {selection.ColumnCount} cell(s).";
    }

    /// <inheritdoc />
    public async Task PasteAsync(MatrixCellAddress target)
    {
        if (!CanBulkEdit)
        {
            StatusMessage = GateMessage;
            return;
        }

        var text = await clipboard.GetTextAsync();
        var block = MatrixClipboard.Parse(text ?? string.Empty);
        if (!block.IsSuccess)
        {
            StatusMessage = block.Error;
            return;
        }

        if (target.Row + block.RowCount > Matrix.Rows.Count
            || target.Column + block.ColumnCount > Matrix.ColumnCount)
        {
            StatusMessage = "The pasted block is larger than the visible matrix; page or filter to a smaller area.";
            return;
        }

        var values = new List<SiteEnergyCellValue>();
        for (var row = 0; row < block.RowCount; row++)
        {
            for (var column = 0; column < block.ColumnCount; column++)
            {
                var address = new MatrixCellAddress(target.Row + row, target.Column + column);
                if (!TryMap(address, out var site, out var particle))
                {
                    StatusMessage = "The pasted block is outside the visible matrix.";
                    return;
                }

                var field = block.Rows[row][column];
                var value = 0d;
                if (!string.IsNullOrWhiteSpace(field)
                    && !double.TryParse(
                        field.Trim(),
                        NumberStyles.Float,
                        CultureInfo.InvariantCulture,
                        out value))
                {
                    StatusMessage = $"Cell {row + 1},{column + 1}: '{field}' is not a finite invariant number.";
                    return;
                }

                if (!double.IsFinite(value)
                    || value < EnergyLimits.MinEnergy.Value
                    || value > EnergyLimits.MaxEnergy.Value)
                {
                    StatusMessage = $"Cell {row + 1},{column + 1}: values must be within -100..100 eV.";
                    return;
                }

                var valid = SiteEnergyTable.IsValidCombination(project, site.Id, particle);
                if (!valid && value != 0d)
                {
                    StatusMessage = $"Cell {row + 1},{column + 1}: the particle cannot occupy the site.";
                    return;
                }

                if (valid)
                {
                    values.Add(new SiteEnergyCellValue(site.Id, particle, value));
                }
            }
        }

        await ApplyTableAsync(SiteEnergyTable.ApplyBlock(project, template!, values), "Paste site energies");
    }

    /// <inheritdoc />
    public void Clear(MatrixSelection selection)
    {
        if (!CanBulkEdit || Matrix.Rows.Count == 0 || Matrix.ColumnCount == 0)
        {
            StatusMessage = CanBulkEdit
                ? "Select a visible matrix cell before clearing."
                : GateMessage;
            return;
        }

        var values = new List<SiteEnergyCellValue>();
        for (var row = selection.MinRow; row <= selection.MaxRow; row++)
        {
            for (var column = selection.MinColumn; column <= selection.MaxColumn; column++)
            {
                if (TryMap(new MatrixCellAddress(row, column), out var site, out var particle)
                    && SiteEnergyTable.IsValidCombination(project, site.Id, particle))
                {
                    values.Add(new SiteEnergyCellValue(site.Id, particle, 0d));
                }
            }
        }

        ApplyTableExact(SiteEnergyTable.ApplyBlock(project, template!, values), "Clear site energies");
    }

}
