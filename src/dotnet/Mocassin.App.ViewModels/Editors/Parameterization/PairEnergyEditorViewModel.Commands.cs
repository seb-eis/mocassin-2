// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text;
using Mocassin.App.ViewModels.Editors.Matrix;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Energy;
using Mocassin.Core.Units;

namespace Mocassin.App.ViewModels.Editors.Parameterization;

internal sealed partial class PairEnergyEditorViewModel
{
    /// <inheritdoc />
    public async Task CopyAsync(MatrixSelection selection)
    {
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

        await detail.Workspace.Clipboard.SetTextAsync(MatrixClipboard.Format(rows));
        StatusMessage = $"Copied {rows.Count} × {selection.ColumnCount} cell(s).";
    }

    /// <inheritdoc />
    public async Task PasteAsync(MatrixCellAddress target)
    {
        if (!CanEditCurrent || detail.Template is not { } template || selectedEntry is null)
        {
            StatusMessage = detail.Workspace.GateMessage;
            return;
        }

        var text = await detail.Workspace.Clipboard.GetTextAsync();
        var block = MatrixClipboard.Parse(text ?? string.Empty);
        if (!block.IsSuccess)
        {
            StatusMessage = block.Error;
            return;
        }

        if (target.Row + block.RowCount > Matrix.Rows.Count || target.Column + block.ColumnCount > Matrix.ColumnCount)
        {
            StatusMessage = "The pasted block is larger than the visible pair matrix.";
            return;
        }

        var candidate = template;
        for (var row = 0; row < block.RowCount; row++)
        {
            for (var column = 0; column < block.ColumnCount; column++)
            {
                var address = new MatrixCellAddress(target.Row + row, target.Column + column);
                var field = block.Rows[row][column];
                var mapped = TryMap(address, out var slot);
                if (!mapped)
                {
                    var numeric = 0.0;
                    if (!string.IsNullOrWhiteSpace(field) &&
                        (!double.TryParse(field.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out numeric) ||
                         numeric != 0.0))
                    {
                        StatusMessage = $"Cell {row + 1},{column + 1}: the cell is not a required pair slot.";
                        return;
                    }

                    continue;
                }

                if (!TryParseEnergy(field, out var value, out var error))
                {
                    StatusMessage = $"Cell {row + 1},{column + 1}: {error}";
                    return;
                }

                if (!string.IsNullOrWhiteSpace(field) && field.Trim() == "0")
                {
                    value = 0.0;
                }

                var edited = string.IsNullOrWhiteSpace(field)
                    ? ParameterizationTemplateEditor.ClearPairEnergy(
                        candidate,
                        selectedEntry.EnergyId,
                        slot.CenterParticleId,
                        slot.PartnerParticleId)
                    : ParameterizationTemplateEditor.SetPairEnergy(
                        candidate,
                        selectedEntry.EnergyId,
                        slot.CenterParticleId,
                        slot.PartnerParticleId,
                        new EnergyEv(value));
                if (!edited.IsSuccess)
                {
                    StatusMessage = $"Cell {row + 1},{column + 1}: {edited.Diagnostics.FirstOrDefault()?.Message}";
                    return;
                }

                candidate = edited.Template;
            }
        }

        var result = await detail.Workspace.CommitTemplateAsync(candidate, "Paste pair energies", exactPreflight: true);
        StatusMessage = result.Outcome == ViewModels.Editing.EditApplyOutcome.Applied
            ? result.HasChange ? null : "No changes."
            : result.Message;
    }

    /// <inheritdoc />
    public void Clear(MatrixSelection selection)
    {
        if (!CanEditCurrent || detail.Template is not { } template || selectedEntry is null)
        {
            StatusMessage = detail.Workspace.GateMessage;
            return;
        }

        var candidate = template;
        for (var row = selection.MinRow; row <= selection.MaxRow; row++)
        {
            for (var column = selection.MinColumn; column <= selection.MaxColumn; column++)
            {
                if (!TryMap(new MatrixCellAddress(row, column), out var slot))
                {
                    continue;
                }

                var edited = ParameterizationTemplateEditor.ClearPairEnergy(
                    candidate,
                    selectedEntry.EnergyId,
                    slot.CenterParticleId,
                    slot.PartnerParticleId);
                if (edited.IsSuccess)
                {
                    candidate = edited.Template;
                }
            }
        }

        var result = detail.Workspace.CommitTemplate(candidate, "Clear pair energies", 4096);
        StatusMessage = result.Outcome == ViewModels.Editing.EditApplyOutcome.Applied ? null : result.Message;
    }

    private async Task SetAllZeroAsync()
    {
        if (!CanEditCurrent || detail.Template is not { } template || selectedEntry is null)
        {
            StatusMessage = detail.Workspace.GateMessage;
            return;
        }

        IsBusy = true;
        try
        {
            var candidate = template;
            foreach (var slot in slotsByKey.Values)
            {
                var edited = ParameterizationTemplateEditor.SetPairEnergy(
                    candidate,
                    selectedEntry.EnergyId,
                    slot.CenterParticleId,
                    slot.PartnerParticleId,
                    new EnergyEv(0.0));
                if (!edited.IsSuccess)
                {
                    StatusMessage = edited.Diagnostics.FirstOrDefault()?.Message;
                    return;
                }

                candidate = edited.Template;
            }

            var result = await detail.Workspace.CommitTemplateAsync(candidate, "Set pair set to 0 eV", exactPreflight: true);
            StatusMessage = result.Outcome == ViewModels.Editing.EditApplyOutcome.Applied ? null : result.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ClearEntriesAsync()
    {
        if (!CanEditCurrent || detail.Template is not { } template || selectedEntry is null)
        {
            StatusMessage = detail.Workspace.GateMessage;
            return;
        }

        var candidate = template;
        foreach (var slot in slotsByKey.Values)
        {
            var edited = ParameterizationTemplateEditor.ClearPairEnergy(
                candidate,
                selectedEntry.EnergyId,
                slot.CenterParticleId,
                slot.PartnerParticleId);
            if (edited.IsSuccess)
            {
                candidate = edited.Template;
            }
        }

        var result = await detail.Workspace.CommitTemplateAsync(candidate, "Clear pair entries", exactPreflight: true);
        StatusMessage = result.Outcome == ViewModels.Editing.EditApplyOutcome.Applied ? null : result.Message;
    }

    private void ClearSelectedRow() => ClearRowOrColumn(true);

    private void ClearSelectedColumn() => ClearRowOrColumn(false);

    private void ClearRowOrColumn(bool row)
    {
        if (selectedEntry is null)
        {
            return;
        }

        if (row)
        {
            Clear(new MatrixSelection(
                new MatrixCellAddress(Matrix.Selection.MinRow, 0),
                new MatrixCellAddress(Matrix.Selection.MaxRow, Math.Max(0, Matrix.ColumnCount - 1))));
        }
        else
        {
            Clear(new MatrixSelection(
                new MatrixCellAddress(0, Matrix.Selection.MinColumn),
                new MatrixCellAddress(Math.Max(0, Matrix.Rows.Count - 1), Matrix.Selection.MaxColumn)));
        }
    }

    private async Task CopySelectionAsync() => await CopyAsync(Matrix.Selection);

    private async Task PasteAtActiveCellAsync() => await PasteAsync(Matrix.ActiveCell);

    private async Task ExportCsvAsync()
    {
        if (detail.Template is not { } template || detail.Workspace.Compilation is not { IsSuccess: true } compilation)
        {
            StatusMessage = "Compile the model to export pair energies.";
            return;
        }

        try
        {
            var text = ParameterizationValueCsv.FormatPairs(
                detail.Workspace.Session.Project,
                compilation,
                template,
                detail.Workspace.Source);
            var path = await detail.Workspace.Storage.PickSaveTextAsync(
                "Export pair energies",
                "pair-energies.csv",
                "csv");
            if (path is null)
            {
                return;
            }

            await detail.Workspace.Storage.WriteTextAsync(path, text);
            StatusMessage = $"Exported {FileName(path)}.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            StatusMessage = $"The CSV could not be written: {exception.Message}";
        }
    }

    private async Task ImportCsvAsync()
    {
        if (!CanEditCurrent || detail.Template is not { } template ||
            detail.Workspace.Compilation is not { IsSuccess: true } compilation ||
            detail.Workspace.Session.Project is not { } project)
        {
            StatusMessage = "Compile the model and select a Current template before importing pair energies.";
            return;
        }

        try
        {
            var path = await detail.Workspace.Storage.PickOpenTextAsync("Import pair energies", "csv");
            if (path is null)
            {
                return;
            }

            var text = await detail.Workspace.Storage.ReadTextAsync(path);
            var parsed = ParameterizationValueCsv.ParsePairs(
                text,
                project,
                compilation,
                template,
                detail.Workspace.Source);
            if (!parsed.IsSuccess)
            {
                StatusMessage = parsed.Error;
                return;
            }

            var candidate = parsed.Apply(template);
            var result = await detail.Workspace.CommitTemplateAsync(candidate, "Import pair energies", exactPreflight: true);
            StatusMessage = result.Outcome == ViewModels.Editing.EditApplyOutcome.Applied
                ? result.HasChange ? $"Imported {parsed.RowCount} pair entries." : "No changes."
                : result.Message;
        }
        catch (DecoderFallbackException exception)
        {
            StatusMessage = $"The CSV is not valid UTF-8: {exception.Message}";
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not OutOfMemoryException)
        {
            StatusMessage = $"The CSV could not be read: {exception.Message}";
        }
    }

    private static bool TryParseEnergy(string text, out double value, out string? error)
    {
        value = 0.0;
        error = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        if (!double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) ||
            !double.IsFinite(value))
        {
            error = "Enter a finite invariant number or leave the cell blank.";
            return false;
        }

        if (value < EnergyLimits.MinEnergy.Value || value > EnergyLimits.MaxEnergy.Value)
        {
            error = "Pair energy must be within -100..100 eV.";
            return false;
        }

        return true;
    }

    private static string FileName(string path)
    {
        var normalized = path.Replace('\\', '/');
        var index = normalized.LastIndexOf('/');
        return index >= 0 ? normalized[(index + 1)..] : normalized;
    }

    private string SiteName(CellSiteId id) =>
        detail.Workspace.Session.Project.Structure.Sites.FirstOrDefault(site => site.Id == id)?.Name
        ?? id.Value.ToString("D", CultureInfo.InvariantCulture);

    private string ParticleName(ParticleId id) =>
        id == ParticleId.Void
            ? "∅"
            : detail.Workspace.Session.Project.Particles.FirstOrDefault(particle => particle.Id == id)?.Name
                ?? id.Value.ToString("D", CultureInfo.InvariantCulture);

    private void NotifyCommands()
    {
        SetAllZeroCommand.NotifyCanExecuteChanged();
        ClearEntriesCommand.NotifyCanExecuteChanged();
        ClearRowCommand.NotifyCanExecuteChanged();
        ClearColumnCommand.NotifyCanExecuteChanged();
        PasteCommand.NotifyCanExecuteChanged();
        CopyCommand.NotifyCanExecuteChanged();
        ImportCsvCommand.NotifyCanExecuteChanged();
        ExportCsvCommand.NotifyCanExecuteChanged();
    }
}
