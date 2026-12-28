// SPDX-License-Identifier: MIT

using System.Globalization;
using Mocassin.App.ViewModels.Editing;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Project;
using ProjectModel = Mocassin.Core.Project.Project;
using System.Collections.Immutable;

namespace Mocassin.App.ViewModels.Editors.Build;

internal sealed partial class BuildWorkspaceEditorViewModel
{
    private BuildRecoverySession? recoverySession;
    private string recoveryMessage = string.Empty;
    private string recoveryError = string.Empty;

    /// <summary>Gets a value indicating whether the workspace is in recovery or identity-blocked mode.</summary>
    public bool IsRecoveryMode => recoverySession is not null || HasRecoveryIdentityBlocker;

    /// <summary>Gets a value indicating whether duplicate identifiers or null elements block all staging.</summary>
    public bool HasRecoveryIdentityBlocker => HasIdentityBlocker(Project);

    /// <summary>Gets a value indicating whether existing templates may be edited/staged.</summary>
    public bool CanEditBuildTemplates => CanEdit && !HasRecoveryIdentityBlocker;

    /// <summary>Gets a value indicating whether any structural project error exists.</summary>
    public bool HasStructuralProjectErrors =>
        ProjectValidator.Validate(Project).Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

    /// <summary>Gets a value indicating whether the current project view has invalid build templates.</summary>
    public bool HasInvalidBuildTemplates => InvalidTemplates(CurrentProject).Length > 0;

    /// <summary>Gets a value indicating whether the overlay has staged updates/removals.</summary>
    public bool RecoverySessionHasChanges => recoverySession?.HasStagedChanges == true;

    public string RecoveryMessage
    {
        get => recoveryMessage;
        private set
        {
            if (SetProperty(ref recoveryMessage, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(HasRecoveryMessage));
            }
        }
    }

    public bool HasRecoveryMessage => !string.IsNullOrWhiteSpace(RecoveryMessage);

    public string RecoveryError
    {
        get => recoveryError;
        private set
        {
            if (SetProperty(ref recoveryError, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(HasRecoveryError));
            }
        }
    }

    public bool HasRecoveryError => !string.IsNullOrWhiteSpace(RecoveryError);

    /// <summary>Gets the recovery banner text.</summary>
    public string RecoveryBannerText
    {
        get
        {
            if (!IsRecoveryMode)
            {
                return string.Empty;
            }

            if (HasRecoveryIdentityBlocker)
            {
                return "The project contains duplicate build-template identifiers or null build-template entries. "
                    + "These project-level identity errors are not build-template repair targets (no identifier is rewritten); "
                    + "repair the project JSON. Staging and Apply recovery are disabled.";
            }

            var invalid = InvalidTemplates(CurrentProject);
            var unrelated = UnrelatedErrors(Project);
            var suffix = unrelated.Length == 0
                ? string.Empty
                : " Unrelated errors in " + string.Join(
                    ", ",
                    unrelated.Select(static item => string.Create(
                        CultureInfo.InvariantCulture,
                        $"{item.Domain} ({string.Join("/", item.Codes)})")))
                    + " must be resolved in their owning editor or the project JSON (no cross-domain recovery).";
            return $"The project contains invalid build templates: {string.Join(", ", invalid.Select(static template => template.Name))}. "
                + "Edit templates or remove templates in the recovery overlay; Apply recovery validates the final candidate in one undo entry. "
                + "Core validates the whole project, so while these errors remain no edit commits in any editor." + suffix;
        }
    }

    public bool RecoveryBannerVisible => IsRecoveryMode;

    protected override bool CanAdd => CanEditBuildTemplates && !IsRecoveryMode;

    public override bool CanMutateSelection =>
        CanEditBuildTemplates && Table.SelectedRow is not null && !IsSelectedObjectReadOnly;

    protected override bool CanDuplicateSelection =>
        base.CanDuplicateSelection && CanEditBuildTemplates && !IsRecoveryMode;

    /// <summary>Recomputes the recovery session from the committed project and notifies.</summary>
    private void RefreshRecoveryState(ProjectModel project, bool preserveExistingSession = false)
    {
        if (HasIdentityBlocker(project))
        {
            recoverySession = null;
        }
        else if (HasBuildTemplateStructuralErrors(project))
        {
            if (!preserveExistingSession || recoverySession is null || !ReferenceEquals(recoverySession.BaseProject, project))
            {
                recoverySession = new BuildRecoverySession(project);
            }
        }
        else
        {
            recoverySession = null;
        }

        NotifyRecoveryChanged();
    }

    private void NotifyRecoveryChanged()
    {
        OnPropertyChanged(nameof(IsRecoveryMode));
        OnPropertyChanged(nameof(HasRecoveryIdentityBlocker));
        OnPropertyChanged(nameof(CanEditBuildTemplates));
        OnPropertyChanged(nameof(HasStructuralProjectErrors));
        OnPropertyChanged(nameof(HasInvalidBuildTemplates));
        OnPropertyChanged(nameof(RecoverySessionHasChanges));
        OnPropertyChanged(nameof(RecoveryBannerText));
        OnPropertyChanged(nameof(RecoveryBannerVisible));
        OnPropertyChanged(nameof(RecoveryMessage));
        OnPropertyChanged(nameof(HasRecoveryMessage));
        OnPropertyChanged(nameof(RecoveryError));
        OnPropertyChanged(nameof(HasRecoveryError));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyStateMessage));
        OnPropertyChanged(nameof(NoSelectionText));
        ApplyRecoveryCommand.NotifyCanExecuteChanged();
        DiscardRecoveryCommand.NotifyCanExecuteChanged();
        StageRemoveInvalidCommand.NotifyCanExecuteChanged();
        NewTemplateCommand.NotifyCanExecuteChanged();
        AddCommand.NotifyCanExecuteChanged();
        DuplicateCommand.NotifyCanExecuteChanged();
        RemoveCommand.NotifyCanExecuteChanged();
        CompileCommand.NotifyCanExecuteChanged();
        NotifyBuildCommands();
    }

    /// <summary>Stages an existing-template edit in the recovery overlay without a coordinator write.</summary>
    public void StageTemplateUpdate(BuildTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);
        if (recoverySession is null)
        {
            return;
        }

        if (!CanEditBuildTemplates)
        {
            RecoveryError = HasRecoveryIdentityBlocker
                ? "Project-level duplicate build-template identifiers or null entries are not repair targets; repair the project JSON."
                : ProjectEditCoordinator.ReadOnlyMessage;
            return;
        }

        recoverySession.StageUpdate(template);
    }

    /// <summary>Discards the uncommitted new-template form.</summary>
    public void DiscardNewTemplateForm()
    {
        ShowDetail(null);
        OnPropertyChanged(nameof(IsNoSelectionVisible));
        OnPropertyChanged(nameof(IsNewTemplateForm));
        OnPropertyChanged(nameof(NoSelectionText));
        OnPropertyChanged(nameof(SelectedTemplate));
        OnPropertyChanged(nameof(SelectedTemplateId));
        NotifyBuildCommands();
    }

    private void RefreshRecoveryDiagnostics()
    {
        OnPropertyChanged(nameof(HasStructuralProjectErrors));
        OnPropertyChanged(nameof(HasInvalidBuildTemplates));
        OnPropertyChanged(nameof(RecoveryBannerText));
        OnPropertyChanged(nameof(RecoveryBannerVisible));
        ApplyRecoveryCommand.NotifyCanExecuteChanged();
        StageRemoveInvalidCommand.NotifyCanExecuteChanged();
        NewTemplateCommand.NotifyCanExecuteChanged();
        AddCommand.NotifyCanExecuteChanged();
        DuplicateCommand.NotifyCanExecuteChanged();
        RemoveCommand.NotifyCanExecuteChanged();
        NotifyBuildCommands();
    }

    private async Task ApplyRecoveryAsync()
    {
        if (recoverySession is null || !recoverySession.HasStagedChanges)
        {
            return;
        }

        if (!CanEditBuildTemplates)
        {
            RecoveryError = HasRecoveryIdentityBlocker
                ? "Project-level duplicate build-template identifiers or null entries are not repair targets; repair the project JSON."
                : ProjectEditCoordinator.ReadOnlyMessage;
            return;
        }

        RecoveryError = string.Empty;
        var session = recoverySession;
        var updates = session.GetUpdates();
        var removals = session.GetRemovals();
        recoverySession = null;
        applyingRecovery = true;
        EditApplyResult result;
        try
        {
            result = Coordinator.Apply(
                "Recover build templates",
                (editor, project) => editor.RecoverBuildTemplates(project, updates, removals));
        }
        finally
        {
            applyingRecovery = false;
        }

        if (result.Outcome != EditApplyOutcome.Applied)
        {
            recoverySession = session;
            RecoveryError = FormatRecoveryFailure(result);
            NotifyRecoveryChanged();
            return;
        }

        RecoveryMessage = string.Empty;
        RecoveryError = string.Empty;
        RefreshRecoveryState(Project);
        NotifyRecoveryChanged();
        RefreshWorkspaceAfterRecoveryCommit();
        await Task.CompletedTask;
    }

    private void DiscardRecovery()
    {
        recoverySession?.Discard();
        RecoveryMessage = "Staged recovery changes were discarded.";
        RecoveryError = string.Empty;
        var selected = Table.SelectedRow?.ObjectId;
        RefreshRowsPreserving(selected);
        if (selected is { } id)
        {
            RequestSelection(id);
        }

        BuildDetail?.RefreshFromWorkspace();
        NotifyRecoveryChanged();
    }

    private void StageRemoveAllInvalid()
    {
        if (recoverySession is null || !CanEditBuildTemplates)
        {
            return;
        }

        var invalid = InvalidTemplates(CurrentProject);
        foreach (var template in invalid)
        {
            recoverySession.StageRemoval(template.Id);
        }

        RecoveryMessage = invalid.Length == 0
            ? "No invalid build templates to remove."
            : string.Create(CultureInfo.InvariantCulture, $"Staged removal of {invalid.Length} invalid build template(s).");
        AfterRecoveryOverlayChanged(null);
    }

    private void AfterRecoveryOverlayChanged(Guid? selectId)
    {
        RefreshRowsPreserving(selectId);
        if (selectId is { } id)
        {
            RequestSelection(id);
        }
        else
        {
            Table.UpdateSelection([]);
            ShowDetail(null);
        }

        Preflight.SetBlocked("Apply recovery to build.");
        BuildDetail?.RefreshFromWorkspace();
        OnPropertyChanged(nameof(CurrentProject));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyStateMessage));
        OnPropertyChanged(nameof(NoSelectionText));
        OnPropertyChanged(nameof(HasInvalidBuildTemplates));
        OnPropertyChanged(nameof(RecoveryBannerText));
        NotifyRecoveryChanged();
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

    private static bool HasIdentityBlocker(ProjectModel project)
    {
        var templates = project.BuildTemplates;
        if (templates.IsDefault)
        {
            return false;
        }

        var seen = new HashSet<Guid>();
        foreach (var template in templates)
        {
            if (template is null || !seen.Add(template.Id.Value))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasBuildTemplateStructuralErrors(ProjectModel project) =>
        ProjectValidator.Validate(project).Any(static diagnostic =>
            diagnostic.Severity == DiagnosticSeverity.Error &&
            diagnostic.Path is not null &&
            string.Equals(diagnostic.Path.Domain, ModelEditorDomains.BuildTemplate, StringComparison.Ordinal));

    private static ImmutableArray<BuildTemplate> InvalidTemplates(ProjectModel project)
    {
        var diagnostics = ProjectValidator.Validate(project);
        var ids = new HashSet<Guid>();
        foreach (var diagnostic in diagnostics)
        {
            if (diagnostic.Severity != DiagnosticSeverity.Error
                || diagnostic.Path is null
                || !string.Equals(diagnostic.Path.Domain, ModelEditorDomains.BuildTemplate, StringComparison.Ordinal)
                || diagnostic.Path.ObjectId == Guid.Empty)
            {
                continue;
            }

            ids.Add(diagnostic.Path.ObjectId);
        }

        return [.. BuildEditBuilder.Templates(project).Where(template => ids.Contains(template.Id.Value))];
    }

    private static ImmutableArray<(string Domain, string[] Codes)> UnrelatedErrors(ProjectModel project)
    {
        var list = new List<(string Domain, string[] Codes)>();
        var diagnostics = ProjectValidator.Validate(project)
            .Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .ToArray();
        var groups = diagnostics
            .Where(static diagnostic => diagnostic.Path is null
                || !string.Equals(diagnostic.Path.Domain, ModelEditorDomains.BuildTemplate, StringComparison.Ordinal))
            .GroupBy(static diagnostic => diagnostic.Path?.Domain ?? "project", StringComparer.Ordinal);
        foreach (var group in groups)
        {
            list.Add((group.Key, [.. group.Select(static diagnostic => diagnostic.Code).Distinct(StringComparer.Ordinal)]));
        }

        return [.. list];
    }

    private void RefreshWorkspaceAfterRecoveryCommit()
    {
        effectiveSelectionKey = string.Empty;
        RefreshEffectiveSelectionAfterProjectRefresh();
        RefreshDefaultMarkerState(Project);
        Preflight.ScheduleAutoRun();
        UpdateTargetPathState();
    }
}
