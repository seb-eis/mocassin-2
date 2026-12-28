// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors.Build.Deploy;
using Mocassin.App.ViewModels.Editors.Build.Execution;
using Mocassin.App.ViewModels.Notifications;
using Mocassin.App.ViewModels.Settings.Build;
using Mocassin.Packages.Build;

namespace Mocassin.App.ViewModels.Editors.Build;

internal sealed partial class BuildWorkspaceEditorViewModel
{
    private string? runCapturedModelHash;
    private Guid? activeBuildTemplateId;
    private string? activeBuildTemplateName;
    private string? activeTargetPath;
    private bool modelChangedDuringBuild;
    private long buildGeneration;

    public bool IsBuilding => BuildCoordinator.IsRunning || Run.IsRunning;
    public bool IsBuildActive => IsBuilding;
    public bool HasRetainedLog => Run.LogEntries.Count > 0;

    public bool CanStartBuild =>
        !IsRecoveryMode
        && !IsBuilding
        && !HasSelectionMessage
        && !HasTargetError
        && !HasJobRangeError
        && !HasParallelismError;

    public bool ModelChangedDuringBuildVisible => modelChangedDuringBuild;
    public string ModelChangedDuringBuildText => modelChangedDuringBuild
        ? "The project model changed during this build; the result reflects the captured project snapshot."
        : string.Empty;

    public string BuildStatusText => Run.StatusText;

    /// <summary>Starts one build with the current panel options; concurrent starts are rejected.</summary>
    public async Task BuildAsync()
    {
        if (IsBuilding)
        {
            return;
        }

        SelectSection(BuildWorkspaceSection.Build);
        if (IsRecoveryMode)
        {
            EditorMessage = "Apply recovery to build.";
            return;
        }

        if (HasSelectionMessage)
        {
            EditorMessage = SelectionMessage;
            return;
        }

        if (HasJobRangeError)
        {
            EditorMessage = JobRangeError;
            return;
        }

        if (HasParallelismError)
        {
            EditorMessage = ParallelismError;
            return;
        }

        UpdateTargetPathState();
        if (HasTargetError)
        {
            EditorMessage = TargetErrorText;
            return;
        }

        var snapshot = Project;
        var template = EffectiveBuildTemplate;
        if (!BuildPathResolver.TryResolve(Session.Path, OutputPath, template, out var resolvedTarget, out var resolverError)
            || resolvedTarget is null)
        {
            EditorMessage = resolverError ?? "The output path is not valid.";
            UpdateTargetPathState();
            return;
        }

        var candidateRequest = BuildRequestFor(snapshot, preview: false, targetPath: resolvedTarget, template);
        var check = source.CheckTarget(snapshot, candidateRequest, template, Overwrite);
        if (!check.IsReady)
        {
            EditorMessage = check.Message ?? "The output path is not available.";
            UpdateTargetPathState();
            return;
        }

        var targetPath = check.Path ?? resolvedTarget;
        var request = BuildRequestFor(snapshot, preview: false, targetPath: targetPath, template);
        if (request.MaxDegreeOfParallelism is < 1 or > 256 || string.IsNullOrWhiteSpace(request.TargetPath))
        {
            EditorMessage = "The build options are not valid.";
            return;
        }

        if (Preflight.IsRunning)
        {
            Preflight.Cancel();
        }

        var projectId = Session.Id;
        var projectName = snapshot.Metadata.Name;
        var projectPath = Session.Path;
        var templateId = template?.Id;
        var templateName = template?.Name;
        var capturedHash = modelHasher.ComputeModel(snapshot);
        runCapturedModelHash = capturedHash;
        activeBuildTemplateId = templateId?.Value;
        activeBuildTemplateName = templateName;
        activeTargetPath = targetPath;
        modelChangedDuringBuild = false;
        EditorMessage = string.Empty;
        OnPropertyChanged(nameof(ModelChangedDuringBuildVisible));
        OnPropertyChanged(nameof(ModelChangedDuringBuildText));
        var generation = Interlocked.Increment(ref buildGeneration);
        Result.Clear();
        JobTable.Clear();
        Deploy.SetSourcePackage(null);
        NotifyBuildCommands();

        var completion = await BuildCoordinator.RunAsync(
            snapshot,
            request,
            projectName,
            projectPath,
            templateName,
            targetPath,
            capturedHash);
        if (completion is null)
        {
            return;
        }

        var isCurrent = !disposed && generation == Volatile.Read(ref buildGeneration);
        if (!isCurrent)
        {
            // Close/replace still records the terminal attempt (for example a cancellation history entry), but
            // leaves the cleared/replaced view state untouched and sends no notification for the closed document.
            var staleEntry = CreateHistoryEntry(completion, targetPath, templateId?.Value, templateName);
            await History.AppendAsync(
                projectId,
                projectPath,
                staleEntry,
                reload: !disposed).ConfigureAwait(true);
            return;
        }

        await ApplyBuildCompletionAsync(
            completion,
            projectId,
            projectName,
            projectPath,
            templateId?.Value,
            templateName,
            targetPath).ConfigureAwait(true);
    }

    /// <summary>Cancels the active build if any.</summary>
    public void CancelBuild()
    {
        if (IsBuilding)
        {
            BuildCoordinator.Cancel();
        }
    }

    private BuildHistoryEntry CreateHistoryEntry(
        BuildCoordinatorResult completion,
        string? targetPath,
        Guid? templateId,
        string? templateName)
    {
        var result = completion.Build;
        var historyOutcome = completion.Outcome switch
        {
            BuildCoordinatorOutcome.Succeeded => BuildHistoryOutcome.Succeeded,
            BuildCoordinatorOutcome.VerificationFailed => BuildHistoryOutcome.VerificationFailed,
            BuildCoordinatorOutcome.Cancelled => BuildHistoryOutcome.Cancelled,
            _ => BuildHistoryOutcome.Failed,
        };
        var verification = completion.VerificationOutcome switch
        {
            BuildCoordinatorVerification.Passed => BuildHistoryVerification.Passed,
            BuildCoordinatorVerification.Failed => BuildHistoryVerification.Failed,
            _ => BuildHistoryVerification.Skipped,
        };
        return new BuildHistoryEntry
        {
            CompletedUtc = clock.GetUtcNow(),
            Outcome = historyOutcome,
            PackagePath = result.Package?.Path ?? targetPath,
            BuildTemplateId = templateId,
            BuildTemplateName = templateName,
            JobCount = result.Package?.JobCount ?? result.JobSelection?.SelectedCount,
            SizeBytes = result.Package?.SizeBytes,
            DurationMs = (long)result.Elapsed.TotalMilliseconds,
            Verification = verification,
        };
    }

    private async Task ApplyBuildCompletionAsync(
        BuildCoordinatorResult completion,
        Guid projectId,
        string projectName,
        string projectPath,
        Guid? templateId,
        string? templateName,
        string? targetPath)
    {
        var result = completion.Build;
        Result.Apply(result, completion);
        var combined = BuildSummaryFormatter.CombinedDiagnostics(result, completion.Verification);
        buildDiagnostics.SetDiagnostics(projectId, combined);

        if (result.Package is { } package)
        {
            await JobTable.LoadPackageAsync(package.Path).ConfigureAwait(true);
            Deploy.SetSourcePackage(package.Path, result.JobSelection?.JobIds);
        }
        else
        {
            JobTable.Clear();
            Deploy.SetSourcePackage(null);
        }

        var historyEntry = CreateHistoryEntry(completion, targetPath, templateId, templateName);
        await History.AppendAsync(projectId, projectPath, historyEntry, reload: true).ConfigureAwait(true);

        var packagePath = historyEntry.PackagePath;
        var packageName = packagePath is { Length: > 0 } ? BuildEditBuilder.FileName(packagePath) : "no package";
        var (message, severity) = completion.Outcome switch
        {
            BuildCoordinatorOutcome.Succeeded => (
                $"Build succeeded for project '{projectName}': {packageName}.",
                NotificationSeverity.Information),
            BuildCoordinatorOutcome.Cancelled => (
                $"Build cancelled for project '{projectName}': {packageName}.",
                NotificationSeverity.Warning),
            BuildCoordinatorOutcome.VerificationFailed => (
                $"Verification failed for project '{projectName}': {packageName}.",
                NotificationSeverity.Error),
            _ => (
                $"Build failed for project '{projectName}': {packageName}.",
                NotificationSeverity.Error),
        };
        notifications.Show(new NotificationRequest(message, severity));

        runCapturedModelHash = null;
        activeTargetPath = targetPath;
        UpdateTargetPathState();
        NotifyRunDerived();
    }

    private async Task ExportLogAsync()
    {
        if (!HasRetainedLog)
        {
            return;
        }

        var suggested = BuildEditBuilder.FileStem(Session.Path) + "-build.log";
        var path = await storage.PickSaveTextAsync("Export build log", suggested, "log").ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            var text = BuildLogFormatter.Format(
                Session.Name,
                Session.Path,
                activeBuildTemplateName,
                activeTargetPath,
                Run.StartedUtc,
                Run.LogEntries,
                Run.LogTrimmed);
            await storage.WriteTextAsync(path, text).ConfigureAwait(true);
            EditorMessage = $"Exported build log to {path}.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            EditorMessage = $"The build log could not be exported: {exception.Message}";
        }
    }

    private async Task OnHistorySelectionChangedAsync(BuildHistoryEntryViewModel? entry)
    {
        if (entry is null)
        {
            if (Result.BuildResult?.Package is { } currentPackage)
            {
                Deploy.SetSourcePackage(currentPackage.Path, Result.BuildResult.JobSelection?.JobIds);
                await JobTable.LoadPackageAsync(currentPackage.Path).ConfigureAwait(true);
            }
            else
            {
                Deploy.SetSourcePackage(null);
                JobTable.Clear();
            }

            return;
        }

        var packagePath = entry.CanUsePackage ? entry.Entry.PackagePath : null;
        Deploy.SetSourcePackage(packagePath, null);
        Result.ApplyHistoryPackage(
            packagePath,
            entry.OutcomeText,
            entry.VerificationText,
            entry.SummaryText);
        await JobTable.LoadPackageAsync(packagePath).ConfigureAwait(true);
    }

    private void OnHistorySelectionChanged(BuildHistoryEntryViewModel? entry)
    {
        _ = OnHistorySelectionChangedAsync(entry);
    }

    private void NotifyRunDerived()
    {
        OnPropertyChanged(nameof(IsBuilding));
        OnPropertyChanged(nameof(IsBuildActive));
        OnPropertyChanged(nameof(HasRetainedLog));
        OnPropertyChanged(nameof(CanStartBuild));
        OnPropertyChanged(nameof(BuildStatusText));
        OnPropertyChanged(nameof(ModelChangedDuringBuildVisible));
        OnPropertyChanged(nameof(ModelChangedDuringBuildText));
        NotifyBuildCommands();
    }

    private void NotifyBuildCommands()
    {
        BuildCommand.NotifyCanExecuteChanged();
        CancelBuildCommand.NotifyCanExecuteChanged();
        ExportLogCommand.NotifyCanExecuteChanged();
        if (Preflight is not null)
        {
            OnPropertyChanged(nameof(CanStartBuild));
        }
    }
}
