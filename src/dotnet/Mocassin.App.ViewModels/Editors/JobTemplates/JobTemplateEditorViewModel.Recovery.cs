// SPDX-License-Identifier: MIT

using System.Globalization;
using Mocassin.App.ViewModels.Editing;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;

namespace Mocassin.App.ViewModels.Editors.JobTemplates;

internal sealed partial class JobTemplateEditorViewModel : ModelEditorViewModel
{
    public void StageTemplateUpdate(JobTemplate template, JobTemplateNodeRef? select = null)
    {
        if (recoverySession is null)
        {
            return;
        }

        if (!CanEditJobTemplates)
        {
            SetRecoveryBlocked();
            return;
        }

        recoverySession.StageUpdate(template);
        AfterOverlayChanged(select ?? SelectedNode);
    }

    public void StageNewCollection(JobTemplateId templateId, JobCollection collection)
    {
        if (recoverySession is null)
        {
            return;
        }

        if (!CanEditJobTemplates)
        {
            SetRecoveryBlocked();
            return;
        }

        var template = FindCurrentTemplate(templateId);
        if (template is null)
        {
            return;
        }

        var updated = JobTemplateEditBuilder.AddCollection(template, collection);
        if (updated is not null)
        {
            StageTemplateUpdate(updated, JobTemplateNodeRef.Collection(collection.Id));
        }
    }

    private void StageRemoveTemplate(JobTemplateId id)
    {
        if (recoverySession is null)
        {
            return;
        }

        if (!CanEditJobTemplates)
        {
            SetRecoveryBlocked();
            return;
        }

        recoverySession.StageRemoval(id);
        AfterOverlayChanged(null);
    }

    private void SetRecoveryBlocked()
    {
        RecoveryError = HasRecoveryIdentityBlocker
            ? "Project-level duplicate job-template identifiers or null entries are not job-template repair targets; repair the project JSON."
            : ProjectEditCoordinator.ReadOnlyMessage;
        OnPropertyChanged(nameof(RecoveryError));
        OnPropertyChanged(nameof(HasRecoveryError));
    }

    private void AfterOverlayChanged(JobTemplateNodeRef? select)
    {
        RebuildTree();
        Table.SetRows(BuildRowsFrom(CurrentProject), select?.Id);
        if (select is { } node)
        {
            SelectNode(node);
        }

        ExpansionPreview.SetStale("Recovery mode — Apply recovery to preview.");
        OnPropertyChanged(nameof(IsRecoveryMode));
        OnPropertyChanged(nameof(HasRecoveryIdentityBlocker));
        OnPropertyChanged(nameof(CanEditJobTemplates));
        OnPropertyChanged(nameof(RecoverySessionHasChanges));
        OnPropertyChanged(nameof(RecoveryBannerText));
        OnPropertyChanged(nameof(HasInvalidJobTemplates));
        OnPropertyChanged(nameof(HasRecoveryError));
        OnPropertyChanged(nameof(RecoveryError));
        ApplyRecoveryCommand.NotifyCanExecuteChanged();
        DiscardRecoveryCommand.NotifyCanExecuteChanged();
        StageRemoveInvalidCommand.NotifyCanExecuteChanged();
        CompileCommand.NotifyCanExecuteChanged();
        RefreshPreviewCommand.NotifyCanExecuteChanged();
        NewTemplateCommand.NotifyCanExecuteChanged();
        AddCommand.NotifyCanExecuteChanged();
        DuplicateCommand.NotifyCanExecuteChanged();
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
    }

    private async Task ApplyRecoveryAsync()
    {
        if (recoverySession is null || !recoverySession.HasStagedChanges)
        {
            return;
        }

        if (!CanEditJobTemplates)
        {
            SetRecoveryBlocked();
            return;
        }

        RecoveryError = string.Empty;
        var updates = recoverySession.GetUpdates();
        var removals = recoverySession.GetRemovals();
        var result = Coordinator.Apply(
            "Recover job templates",
            (editor, project) => editor.RecoverJobTemplates(project, updates, removals));
        if (result.Outcome != EditApplyOutcome.Applied)
        {
            RecoveryError = FormatRecoveryFailure(result);
            OnPropertyChanged(nameof(RecoveryError));
            OnPropertyChanged(nameof(HasRecoveryError));
            return;
        }

        recoverySession = null;
        RecoveryMessage = string.Empty;
        AfterCommitted(result);
        await RefreshPreviewNowAsync();
    }

    private void DiscardRecovery()
    {
        recoverySession?.Discard();
        RebuildTree();
        Table.SetRows(BuildRowsFrom(CurrentProject), SelectedNode?.Id);
        AfterOverlayChanged(SelectedNode);
    }

    private void StageRemoveAllInvalid()
    {
        if (recoverySession is null)
        {
            return;
        }

        if (!CanEditJobTemplates)
        {
            SetRecoveryBlocked();
            return;
        }

        var excluded = new List<string>();
        var staged = 0;
        foreach (var template in InvalidTemplates(CurrentProject))
        {
            var blocking = Usages.GetDependents(ModelObjectRef.JobTemplate(template.Id))
                .Where(static entry => entry.IsBlocking)
                .Select(static entry => entry.DisplayName)
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            if (blocking.Length > 0)
            {
                excluded.Add($"{template.Name} (referenced by {string.Join(", ", blocking)})");
                continue;
            }

            recoverySession.StageRemoval(template.Id);
            staged++;
        }

        RecoveryMessage = excluded.Count == 0
            ? $"Staged removal of {staged} invalid unreferenced template(s); build-template editing/deletion belongs to spec 26C."
            : $"Staged removal of {staged} invalid unreferenced template(s); kept {string.Join("; ", excluded)} because build-template editing/deletion belongs to spec 26C.";
        AfterOverlayChanged(null);
    }

    private static string FormatRecoveryFailure(EditApplyResult result)
    {
        var diagnostics = (result.Edit?.Diagnostics ?? [])
            .Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .ToArray();
        if (diagnostics.Length == 0)
        {
            return result.Message ?? "Recovery was rejected.";
        }

        return string.Join(
            " | ",
            diagnostics.Select(static diagnostic => string.Create(
                CultureInfo.InvariantCulture,
                $"{diagnostic.Code} [{diagnostic.Path?.Domain ?? "project"}]: {diagnostic.Message}")));
    }
}
