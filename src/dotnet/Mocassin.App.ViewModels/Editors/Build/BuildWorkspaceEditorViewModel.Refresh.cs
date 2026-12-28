// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editing;
using Mocassin.Core.Project;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Build;

internal sealed partial class BuildWorkspaceEditorViewModel
{
    private bool wasInRecoveryMode;
    private bool replacedProjectPending;
    private bool applyingRecovery;

    private void InitializeBuildWorkspace()
    {
        initializingWorkspace = true;
        try
        {
            ValidateParallelism();
            defaultBuildTemplateId = buildSettings.GetProject(Session.Id).DefaultBuildTemplateId;
            RefreshDefaultMarkerState(Project, persist: true);
            RefreshRecoveryState(Project);
            wasInRecoveryMode = IsRecoveryMode;
            History.LoadForProject(Session.Id, Session.Path);
            RefreshRowsPreserving(null);
            var templates = BuildEditBuilder.Templates(Project);
            Guid? initialSelection = null;
            if (defaultBuildTemplateId is { } defaultId && BuildEditBuilder.FindTemplate(Project, defaultId) is not null)
            {
                initialSelection = defaultId;
            }
            else if (templates.Length == 1)
            {
                initialSelection = templates[0].Id.Value;
            }

            if (initialSelection is { } select && !HasRecoveryIdentityBlocker)
            {
                programmaticSelectionChange = true;
                try
                {
                    RequestSelection(select);
                }
                finally
                {
                    programmaticSelectionChange = false;
                }
            }
        }
        finally
        {
            initializingWorkspace = false;
        }

        if (IsRecoveryMode)
        {
            Preflight.SetBlocked("Apply recovery to build.");
        }

        RefreshEffectiveSelectionCore(allowPreflightSchedule: false);
        if (!IsRecoveryMode)
        {
            Preflight.ScheduleAutoRun();
        }

        UpdateTargetPathState();
        NotifyDefaultChanged();
        NotifyRecoveryChanged();
        NotifyCompileChanged();
        NotifyRunDerived();
    }

    private bool RefreshDefaultMarkerState(ProjectModel project, bool persist = true)
    {
        if (defaultBuildTemplateId is { } id && BuildEditBuilder.FindTemplate(project, id) is null)
        {
            defaultBuildTemplateId = null;
            if (persist)
            {
                PersistDefaultMarkerSync(null);
            }

            return true;
        }

        return false;
    }

    private void HandleProjectChangeBeforeReload(ProjectChangedEventArgs args)
    {
        if (args.Kind == ProjectChangeKind.Saved)
        {
            Preflight.MarkSaved();
            return;
        }

        if (args.Kind == ProjectChangeKind.Replaced)
        {
            replacedProjectPending = true;
            Interlocked.Increment(ref buildGeneration);
            BuildCoordinator.Cancel();
            ResetCompilation();
            Preflight.Reset();
            Result.Clear();
            JobTable.Clear();
            Deploy.SetSourcePackage(null);
            Run.Clear();
            buildDiagnostics.Clear(Session.Id);
            recoverySession = null;
            RecoveryMessage = string.Empty;
            RecoveryError = string.Empty;
            wasInRecoveryMode = false;
            modelChangedDuringBuild = false;
            runCapturedModelHash = null;
            activeTargetPath = null;
            activeBuildTemplateName = null;
            activeBuildTemplateId = null;
            effectiveSelectionKey = string.Empty;
            OnPropertyChanged(nameof(ModelChangedDuringBuildVisible));
            OnPropertyChanged(nameof(ModelChangedDuringBuildText));
            NotifyRunDerived();
            return;
        }

        if (!applyingRecovery && recoverySession is not null)
        {
            recoverySession.Discard();
            recoverySession = null;
            RecoveryMessage = "The project changed elsewhere; staged recovery changes were discarded.";
            RecoveryError = string.Empty;
        }

        InvalidateCompilationForModelChange(args.Current);
        Preflight.MarkStale();
        EditorMessage = string.Empty;
        if (BuildCoordinator.IsRunning
            && runCapturedModelHash is { Length: > 0 } captured
            && !string.Equals(captured, modelHasher.ComputeModel(args.Current), StringComparison.Ordinal))
        {
            modelChangedDuringBuild = true;
            OnPropertyChanged(nameof(ModelChangedDuringBuildVisible));
            OnPropertyChanged(nameof(ModelChangedDuringBuildText));
            Run.AddLog(
                clock.GetUtcNow(),
                "warning",
                "The project model changed while the build was running; the result reflects the captured snapshot.");
        }
    }

    private void RefreshWorkspaceAfterProjectChange(ProjectModel project)
    {
        var previousRecovery = wasInRecoveryMode;
        var defaultChanged = RefreshDefaultMarkerState(project, persist: true);
        RefreshRecoveryState(project, preserveExistingSession: applyingRecovery);
        if (IsRecoveryMode)
        {
            Preflight.SetBlocked("Apply recovery to build.");
        }

        RefreshEffectiveSelectionCore(allowPreflightSchedule: false);
        if (!IsRecoveryMode && (replacedProjectPending || previousRecovery))
        {
            Preflight.ScheduleAutoRun();
        }

        replacedProjectPending = false;
        wasInRecoveryMode = IsRecoveryMode;
        if (defaultChanged)
        {
            programmaticSelectionChange = true;
            try
            {
                RefreshRowsPreserving(Table.SelectedRow?.ObjectId);
            }
            finally
            {
                programmaticSelectionChange = false;
            }
        }

        BuildDetail?.RefreshFromWorkspace();
        OnPropertyChanged(nameof(CurrentProject));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyStateMessage));
        OnPropertyChanged(nameof(NoSelectionText));
        OnPropertyChanged(nameof(IsNoSelectionVisible));
        OnPropertyChanged(nameof(SelectedTemplate));
        OnPropertyChanged(nameof(IsNewTemplateForm));
        NotifyDefaultChanged();
        NotifyRecoveryChanged();
        NotifyCompileChanged();
        NotifyRunDerived();
    }
}
