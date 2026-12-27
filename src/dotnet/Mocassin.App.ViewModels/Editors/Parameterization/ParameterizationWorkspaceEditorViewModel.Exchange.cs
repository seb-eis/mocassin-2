// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using Mocassin.App.ViewModels.Dialogs.Requests;
using Mocassin.App.ViewModels.Editing;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Editing;
using Mocassin.Packages.Parameterization;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Parameterization;

internal sealed partial class ParameterizationWorkspaceEditorViewModel
{
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "File-picker and text-file failures become an inline workspace message rather than a crash.")]
    private async Task ExportJsonAsync()
    {
        var selected = SelectedTemplates;
        if (selected.Count == 0)
        {
            SetWorkspaceMessage("Select one or more parameterization templates before exporting.");
            return;
        }

        try
        {
            var exported = source.Export(Project, selected.Select(static template => template.Id).ToImmutableArray());
            if (!exported.IsSuccess)
            {
                SetWorkspaceMessage(exported.Diagnostics.IsDefaultOrEmpty
                    ? "The selected parameterization templates cannot be exported."
                    : FormatDiagnostics(exported.Diagnostics));
                return;
            }

            var safeName = selected.Count == 1 ? SafeName(selected[0].Name) : "parameterizations";
            var path = await storage.PickSaveTextAsync(
                "Export parameterization templates",
                $"{safeName}.mocprj",
                "mocprj");
            if (path is null)
            {
                return;
            }

            await storage.WriteTextAsync(path, exported.Text!);
            SetWorkspaceMessage($"Exported {selected.Count} parameterization template(s) to {FileName(path)}.");
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not OutOfMemoryException)
        {
            SetWorkspaceMessage($"The project fragment could not be written: {exception.Message}");
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "File-picker and text-file failures become an inline workspace message rather than a crash.")]
    private async Task ImportJsonAsync()
    {
        if (!CanImportJson)
        {
            SetWorkspaceMessage(WorkspaceGateMessage.Length == 0
                ? "Import is disabled while the project has structural validation errors or is read-only."
                : WorkspaceGateMessage);
            return;
        }

        try
        {
            var path = await storage.PickOpenTextAsync("Import parameterization templates", "mocprj");
            if (path is null)
            {
                return;
            }

            var text = await storage.ReadTextAsync(path);
            var snapshot = Project;
            var (version, token) = BeginOperation("Importing parameterization templates…");
            try
            {
                ParameterizationFragmentImportResult imported;
                try
                {
                    imported = await Task.Run(() => source.Import(text, snapshot), token);
                }
                catch (OperationCanceledException)
                {
                    SetWorkspaceMessage("The operation was cancelled.");
                    return;
                }

                if (!IsCurrentOperation(version))
                {
                    return;
                }

                if (!imported.IsSuccess)
                {
                    SetWorkspaceMessage(FormatDiagnostics(imported.Diagnostics));
                    return;
                }

                var candidate = AppendTemplates(snapshot, imported.Templates);
                ImmutableArray<Diagnostic> sizeDiagnostics;
                try
                {
                    sizeDiagnostics = await RunExactSizePreflightAsync(candidate, imported.Templates[0].Id, token);
                }
                catch (OperationCanceledException)
                {
                    SetWorkspaceMessage("The operation was cancelled.");
                    return;
                }

                if (!IsCurrentOperation(version))
                {
                    return;
                }

                if (HasErrors(sizeDiagnostics, out var sizeMessage))
                {
                    SetWorkspaceMessage(sizeMessage);
                    return;
                }

                if (!ReferenceEquals(Project, snapshot))
                {
                    SetWorkspaceMessage("The project changed while validating the imported templates; retry the import.");
                    return;
                }

                var steps = imported.Templates.Select(template =>
                    (Func<ProjectEditor, ProjectModel, ProjectEditResult>)((editor, project) =>
                        editor.AddParameterizationTemplate(project, template)));
                EditApplyResult result;
                isOwnEditCommit = true;
                try
                {
                    result = Coordinator.Apply(
                        "Import parameterization templates",
                        BulkEditComposer.Compose(steps));
                }
                finally
                {
                    isOwnEditCommit = false;
                }

                if (result.Outcome != EditApplyOutcome.Applied)
                {
                    SetWorkspaceMessage(result.Message ?? "The imported parameterization templates were refused.");
                    return;
                }

                if (result.Edit?.Diagnostics is { IsDefaultOrEmpty: false } acceptedDiagnostics &&
                    acceptedDiagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Warning))
                {
                    SetWorkspaceMessage(FormatDiagnostics(
                        acceptedDiagnostics.Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Warning)));
                }
                else
                {
                    SetWorkspaceMessage($"Imported {imported.Templates.Length} parameterization template(s).");
                }

                if (result.HasChange)
                {
                    RequestSelection(imported.Templates[0].Id.Value);
                }
            }
            finally
            {
                CompleteOperation(version);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not OutOfMemoryException)
        {
            SetWorkspaceMessage($"The project fragment could not be read: {exception.Message}");
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "The dialog boundary failure becomes an inline workspace message rather than a crash.")]
    private async Task RebaseAsync()
    {
        if (!CanRebaseSelected || SelectedTemplate is not { } template || compilation is not { IsSuccess: true } active)
        {
            SetWorkspaceMessage("Rebase requires a compiled model, a structurally valid and signature-valid Stale template, and an editable project without structural errors.");
            return;
        }

        var projectSnapshot = Project;
        var originalSignature = template.ModelSignature;
        var targetSignature = active.ModelSignature!;
        ParameterizationDiff diff;
        try
        {
            diff = source.Diff(projectSnapshot, active, template);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            SetWorkspaceMessage(exception.Message);
            return;
        }

        var request = new RebaseDialogRequest(
            template.Name,
            originalSignature,
            targetSignature,
            diff,
            options => source.Rebase(projectSnapshot, active, template, options),
            CanConfirm: CanEdit && !HasStructuralProjectErrors && !IsIncompatible(template));
        RebaseDialogResult? confirmed;
        try
        {
            confirmed = await dialogs.ShowRebaseAsync(request);
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not OutOfMemoryException)
        {
            SetWorkspaceMessage($"The rebase dialog failed: {exception.Message}");
            return;
        }

        if (confirmed is null)
        {
            return;
        }

        if (!CanEdit ||
            !ReferenceEquals(Project, projectSnapshot) ||
            !ReferenceEquals(compilation, active) ||
            FindTemplate(template.Id) is not { } current ||
            !ReferenceEquals(current, template))
        {
            SetWorkspaceMessage("The project or model changed while the rebase dialog was open. Reopen rebase to continue.");
            return;
        }

        var candidate = ReplaceTemplate(projectSnapshot, confirmed.Preview.Template);
        var (version, token) = BeginOperation("Rebasing parameterization template…");
        try
        {
            ImmutableArray<Diagnostic> sizeDiagnostics;
            try
            {
                sizeDiagnostics = await RunExactSizePreflightAsync(candidate, confirmed.Preview.Template.Id, token);
            }
            catch (OperationCanceledException)
            {
                SetWorkspaceMessage("The operation was cancelled.");
                return;
            }

            if (!IsCurrentOperation(version))
            {
                return;
            }

            if (HasErrors(sizeDiagnostics, out var sizeMessage))
            {
                SetWorkspaceMessage(sizeMessage);
                return;
            }

            if (!CanEdit ||
                !ReferenceEquals(Project, projectSnapshot) ||
                !ReferenceEquals(compilation, active) ||
                FindTemplate(template.Id) is not { } currentAfterPreflight ||
                !ReferenceEquals(currentAfterPreflight, template))
            {
                SetWorkspaceMessage("The project or model changed while the rebase dialog was open. Reopen rebase to continue.");
                return;
            }

            var applied = CommitTemplateCore(confirmed.Preview.Template, "Rebase parameterization template");
            if (applied.Outcome != EditApplyOutcome.Applied)
            {
                return;
            }

            if (!confirmed.Preview.Diagnostics.IsDefaultOrEmpty)
            {
                retainedRebaseDiagnostics[template.Id] = confirmed.Preview.Diagnostics;
            }

            if (Detail is ParameterizationTemplateDetailViewModel detail && detail.ObjectId == template.Id.Value)
            {
                detail.RefreshFromWorkspace();
            }

            var report = confirmed.Preview.Diagnostics.FirstOrDefault(static diagnostic =>
                diagnostic.Severity != DiagnosticSeverity.Error);
            SetWorkspaceMessage(report is null
                ? "The parameterization template was rebased."
                : $"{report.Code}: {report.Message}");
            OnPropertyChanged(nameof(SelectedTemplate));
            OnPropertyChanged(nameof(CanRebaseSelected));
            RebaseCommand.NotifyCanExecuteChanged();
        }
        finally
        {
            CompleteOperation(version);
        }
    }

    private static string SafeName(string name)
    {
        var builder = new StringBuilder();
        foreach (var character in name)
        {
            if (char.IsLetterOrDigit(character) || character is '-' or '_')
            {
                builder.Append(character);
            }
            else if (builder.Length > 0 && builder[^1] != '-')
            {
                builder.Append('-');
            }
        }

        var result = builder.ToString().Trim('-');
        return string.IsNullOrEmpty(result) ? "parameterization" : result;
    }

    private static string FileName(string path)
    {
        var normalized = path.Replace('\\', '/');
        var index = normalized.LastIndexOf('/');
        return index >= 0 ? normalized[(index + 1)..] : normalized;
    }
}
