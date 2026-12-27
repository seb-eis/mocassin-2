// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editing;

namespace Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;

/// <summary>Bulk/CSV half of the site-energy matrix state.</summary>
internal sealed partial class SiteEnergyMatrixViewModel
{
    private void ClearRows()
    {
        if (!CanClearRows)
        {
            StatusMessage = CanBulkEdit
                ? "Select a visible site row before clearing."
                : GateMessage;
            return;
        }

        var siteIds = Enumerable.Range(Matrix.Selection.MinRow, Matrix.Selection.RowCount)
            .Select(row => pageIndex * PageSize + row)
            .Where(index => index < filteredSites.Count)
            .Select(index => filteredSites[index].Id)
            .ToArray();
        if (siteIds.Length == 0)
        {
            StatusMessage = "Select a visible site row before clearing.";
            return;
        }

        ApplyTableExact(SiteEnergyTable.ClearRows(template!, siteIds), "Clear site-energy rows");
    }

    private void ClearColumns()
    {
        if (!CanClearColumns)
        {
            StatusMessage = CanBulkEdit
                ? "Select a visible particle column before clearing."
                : GateMessage;
            return;
        }

        var particles = Enumerable.Range(Matrix.Selection.MinColumn, Matrix.Selection.ColumnCount)
            .Where(index => index >= 0 && index < usedParticles.Length)
            .Select(index => usedParticles[index])
            .ToArray();
        if (particles.Length == 0)
        {
            StatusMessage = "Select a visible particle column before clearing.";
            return;
        }

        ApplyTableExact(SiteEnergyTable.ClearColumns(template!, particles), "Clear site-energy columns");
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "The file-picker and text-file boundary failures must become an inline status, not a crash.")]
    private async Task ImportAsync()
    {
        if (!CanBulkEdit)
        {
            StatusMessage = GateMessage;
            return;
        }

        try
        {
            var path = await storage.PickOpenTextAsync("Import site energies", "csv");
            if (path is null)
            {
                return;
            }

            var text = await storage.ReadTextAsync(path);
            var result = SiteEnergyCsv.Parse(text, project);
            if (!result.IsSuccess)
            {
                ImportError = result.Line is { } line && result.Column is { } column
                    ? $"Line {line}, column {column}: {result.Error}"
                    : result.Error;
                PendingImport = null;
                return;
            }

            ImportError = null;
            PendingImport = new SiteEnergyImportPreviewViewModel(FileName(path), result.Cells);
            StatusMessage = PendingImport.Summary;
        }
        catch (System.Text.DecoderFallbackException error)
        {
            ImportError = $"The CSV is not valid UTF-8: {error.Message}";
            PendingImport = null;
        }
        catch (Exception error)
        {
            ImportError = $"The CSV could not be read: {error.Message}";
            PendingImport = null;
        }
    }

    private async Task ApplyImportAsync()
    {
        if (PendingImport is not { } pending || !CanBulkEdit)
        {
            return;
        }

        var table = SiteEnergyTable.ReplaceAll(project, template!, pending.Cells);
        PendingImport = null;
        await ApplyTableAsync(table, "Import site energies");
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "The file-picker and text-file boundary failures must become an inline status, not a crash.")]
    private async Task ExportAsync()
    {
        if (!CanExport || template is not { } selectedTemplate)
        {
            StatusMessage = template is null
                ? "Select a parameterization template before exporting."
                : "Repair invalid site-energy entries before exporting.";
            return;
        }

        try
        {
            var text = SiteEnergyCsv.Format(project, selectedTemplate);
            var path = await storage.PickSaveTextAsync("Export site energies", "site-energies.csv", "csv");
            if (path is null)
            {
                return;
            }

            await storage.WriteTextAsync(path, text);
            StatusMessage = $"Exported {FileName(path)}.";
        }
        catch (Exception error)
        {
            StatusMessage = $"The CSV could not be written: {error.Message}";
        }
    }

    private void RemoveAllInvalid()
    {
        if (!CanRemoveAllInvalid)
        {
            StatusMessage = CanEditTemplate
                ? "There are no invalid entries to remove."
                : GateMessage;
            return;
        }

        var repaired = SiteEnergyTable.BuildRepairedEntries(project, template!);
        var updated = template! with { SiteEnergies = repaired };
        var result = host is not null
            ? host.CommitRepair(updated, "Remove all invalid site energy entries")
            : coordinator.Apply(
                "Remove all invalid site energy entries",
                (editor, candidate) => editor.UpdateParameterizationTemplate(candidate, updated));
        StatusMessage = result.Outcome switch
        {
            EditApplyOutcome.Applied when result.HasChange => "Removed the listed invalid site-energy entries.",
            EditApplyOutcome.Applied => "No changes.",
            _ => result.Message ?? "The invalid entries could not be removed.",
        };
    }

    private void ApplyTableExact(SiteEnergyTableResult table, string description)
    {
        if (!table.IsSuccess)
        {
            StatusMessage = table.Error ?? "The site-energy table operation was refused.";
            return;
        }

        var updated = template! with { SiteEnergies = table.Entries };
        var result = host is not null
            ? host.CommitTemplateExact(updated, description)
            : coordinator.Apply(
                description,
                (editor, candidate) => editor.UpdateParameterizationTemplate(candidate, updated));
        StatusMessage = result.Outcome switch
        {
            EditApplyOutcome.Applied when result.HasChange => null,
            EditApplyOutcome.Applied => "No changes.",
            _ => result.Message ?? "The site-energy table operation was refused.",
        };
    }

    private async Task ApplyTableAsync(SiteEnergyTableResult table, string description)
    {
        if (!table.IsSuccess)
        {
            StatusMessage = table.Error ?? "The site-energy table operation was refused.";
            return;
        }

        var updated = template! with { SiteEnergies = table.Entries };
        EditApplyResult result;
        try
        {
            result = host is not null
                ? await host.CommitTemplateAsync(updated, description, exactPreflight: true)
                : coordinator.Apply(
                    description,
                    (editor, candidate) => editor.UpdateParameterizationTemplate(candidate, updated));
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "The operation was cancelled.";
            return;
        }

        StatusMessage = result.Outcome switch
        {
            EditApplyOutcome.Applied when result.HasChange => null,
            EditApplyOutcome.Applied => "No changes.",
            _ => result.Message ?? "The site-energy table operation was refused.",
        };
    }

}
