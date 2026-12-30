// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Dialogs;
using Mocassin.App.ViewModels.Dialogs.Requests;
using Mocassin.App.ViewModels.Documents;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Settings;
using Mocassin.Core.Diagnostics;

namespace Mocassin.App.ViewModels.Shell;

/// <summary>
/// Owns open/close/reload result handling, recovery prompts, external-change decisions, and document navigation.
/// </summary>
internal sealed class ShellProjectOperations
{
    private readonly IProjectSessionService sessions;
    private readonly ISettingsService settings;
    private readonly IStorageService storage;
    private readonly IProjectFileProbe probe;
    private readonly IDialogService dialogs;
    private readonly ShellFailureReporter failures;
    private readonly INavigationService navigation;
    private readonly DocumentCollectionViewModel documents;
    private readonly ShellLifecycleCoordinator lifecycle;
    private readonly object externalChangeLock = new();
    private Task externalChangeTail = Task.CompletedTask;

    /// <summary>
    /// Initializes the project operations.
    /// </summary>
    /// <param name="sessions">The project sessions.</param>
    /// <param name="settings">The application settings.</param>
    /// <param name="storage">The project file picker service.</param>
    /// <param name="probe">The project file path probe.</param>
    /// <param name="dialogs">The dialog service.</param>
    /// <param name="failures">The shared failure reporter.</param>
    /// <param name="navigation">The navigation service.</param>
    /// <param name="documents">The open documents.</param>
    /// <param name="lifecycle">The lifecycle coordinator.</param>
    public ShellProjectOperations(
        IProjectSessionService sessions,
        ISettingsService settings,
        IStorageService storage,
        IProjectFileProbe probe,
        IDialogService dialogs,
        ShellFailureReporter failures,
        INavigationService navigation,
        DocumentCollectionViewModel documents,
        ShellLifecycleCoordinator lifecycle)
    {
        this.sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
        this.storage = storage ?? throw new ArgumentNullException(nameof(storage));
        this.probe = probe ?? throw new ArgumentNullException(nameof(probe));
        this.dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        this.failures = failures ?? throw new ArgumentNullException(nameof(failures));
        this.navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        this.documents = documents ?? throw new ArgumentNullException(nameof(documents));
        this.lifecycle = lifecycle ?? throw new ArgumentNullException(nameof(lifecycle));
    }

    /// <summary>
    /// Opens a project path and applies the result.
    /// </summary>
    /// <param name="path">The project path.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The applied result.</returns>
    public async Task<ProjectSessionResult> OpenAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        var result = await sessions.OpenAsync(path, cancellationToken).ConfigureAwait(true);
        await ApplyResultAsync(result, cancellationToken).ConfigureAwait(true);
        return result;
    }

    /// <summary>
    /// Applies one session result: reports failure, offers recovery, and navigates to the overview.
    /// </summary>
    /// <param name="result">The result.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes after the result is applied.</returns>
    public async Task ApplyResultAsync(
        ProjectSessionResult result,
        CancellationToken cancellationToken = default)
    {
        if (!result.IsSuccess)
        {
            ReportFailure(result);
            return;
        }

        if (result.Outcome == ProjectSessionOutcome.Closed)
        {
            return;
        }

        if (result.Session is { } session)
        {
            if (session.AvailableRecovery is { } candidate
                && result.Outcome is ProjectSessionOutcome.Opened
                    or ProjectSessionOutcome.OpenedReadOnly
                    or ProjectSessionOutcome.Reloaded)
            {
                await PromptRecoveryAsync(session, candidate, cancellationToken).ConfigureAwait(true);
            }

            if (ShouldNavigateToOverview(result.Outcome))
            {
                await navigation.NavigateToAsync(
                    new ModelPath("project", session.Id, "overview"),
                    NavigationIntent.Activate,
                    cancellationToken).ConfigureAwait(true);
            }
        }
    }

    /// <summary>
    /// Re-checks the active project's file when it becomes active and offers the external-change decision.
    /// </summary>
    /// <param name="session">The activated session, if any.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes after the check and any decision are handled.</returns>
    public async Task HandleActivationExternalChangeAsync(
        ProjectSession? session,
        CancellationToken cancellationToken = default)
    {
        if (session is null)
        {
            return;
        }

        await ResolveExternalChangeAsync(session, cancellationToken).ConfigureAwait(true);
    }

    /// <summary>
    /// Re-checks the project's file before Save and resolves any external change without overwriting it.
    /// </summary>
    /// <param name="session">The session being saved.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><see langword="true"/> when the file is unchanged and Save may proceed.</returns>
    public async Task<bool> ConfirmBeforeSaveAsync(
        ProjectSession session,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        return await ResolveExternalChangeAsync(session, cancellationToken).ConfigureAwait(true)
            == ProjectExternalChange.Unchanged;
    }

    /// <summary>
    /// Closes the active project after the unsaved-changes prompt.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes after the operation.</returns>
    public async Task CloseActiveAsync(CancellationToken cancellationToken = default)
    {
        if (sessions.ActiveSession is { } session)
        {
            await CloseSessionAsync(session, cancellationToken).ConfigureAwait(true);
        }
    }

    private async Task CloseSessionAsync(ProjectSession session, CancellationToken cancellationToken)
    {
        var discard = false;
        if (session.IsDirty && !session.IsReadOnly)
        {
            var decision = await lifecycle.PromptUnsavedChangesAsync(session, cancellationToken)
                .ConfigureAwait(true);
            if (decision == ShellUnsavedDecision.Cancel)
            {
                return;
            }

            if (decision == ShellUnsavedDecision.Save)
            {
                var saved = await sessions.SaveAsync(session, cancellationToken).ConfigureAwait(true);
                if (!saved.IsSuccess)
                {
                    await ApplyResultAsync(saved, cancellationToken).ConfigureAwait(true);
                    return;
                }
            }
            else
            {
                discard = true;
            }
        }

        foreach (var document in documents.Documents
                     .Where(document => document.Key.ScopeId == session.Id)
                     .ToArray())
        {
            await documents.CloseAsync(document, cancellationToken).ConfigureAwait(true);
        }

        await ApplyResultAsync(
            await sessions.CloseAsync(session, discard, cancellationToken).ConfigureAwait(true),
            cancellationToken).ConfigureAwait(true);
    }

    private Task<ProjectExternalChange> ResolveExternalChangeAsync(
        ProjectSession session,
        CancellationToken cancellationToken)
    {
        Task<ProjectExternalChange> operation;
        lock (externalChangeLock)
        {
            var previous = externalChangeTail;
            operation = RunAfterExternalChangeAsync(previous, session, cancellationToken);
            externalChangeTail = operation.ContinueWith(
                static completed => _ = completed.Exception,
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }

        return operation;
    }

    private async Task<ProjectExternalChange> RunAfterExternalChangeAsync(
        Task previous,
        ProjectSession session,
        CancellationToken cancellationToken)
    {
        await previous.ConfigureAwait(true);
        var change = sessions.CheckExternalChange(session);
        if (change == ProjectExternalChange.Unchanged)
        {
            return change;
        }

        if (change == ProjectExternalChange.Modified)
        {
            await ResolveModifiedAsync(session, cancellationToken).ConfigureAwait(true);
            return change;
        }

        await ResolveDeletedAsync(session, cancellationToken).ConfigureAwait(true);
        return change;
    }

    private async Task ResolveModifiedAsync(ProjectSession session, CancellationToken cancellationToken)
    {
        if (!settings.Current.Ui.ConfirmOnExternalChange)
        {
            await ReloadSessionAsync(session, cancellationToken).ConfigureAwait(true);
            return;
        }

        var choice = await dialogs.ChooseAsync(
            new ChoiceDialogRequest(
                "Project changed on disk",
                $"'{session.Name}' was modified by another program. Reload it from disk and discard the in-memory view, or keep the in-memory view?",
                [
                    new DialogChoice("reload", "Reload", IsDefault: true),
                    new DialogChoice("keep", "Keep"),
                ]),
            cancellationToken).ConfigureAwait(true);
        if (string.Equals(choice.ChoiceId, "reload", StringComparison.Ordinal))
        {
            await ReloadSessionAsync(session, cancellationToken).ConfigureAwait(true);
        }
    }

    private async Task ResolveDeletedAsync(ProjectSession session, CancellationToken cancellationToken)
    {
        var choice = await dialogs.ChooseAsync(
            new ChoiceDialogRequest(
                "Project file deleted",
                $"'{session.Name}' was deleted from disk. Save it to a new path or close the project?",
                [
                    new DialogChoice("saveAs", "Save As…", IsDefault: true),
                    new DialogChoice("close", "Close", IsCancel: true),
                ]),
            cancellationToken).ConfigureAwait(true);
        if (string.Equals(choice.ChoiceId, "saveAs", StringComparison.Ordinal))
        {
            await SaveAsInteractiveAsync(session, cancellationToken).ConfigureAwait(true);
        }
        else if (string.Equals(choice.ChoiceId, "close", StringComparison.Ordinal))
        {
            await CloseSessionAsync(session, cancellationToken).ConfigureAwait(true);
        }
    }

    private async Task ReloadSessionAsync(ProjectSession session, CancellationToken cancellationToken)
    {
        await ApplyResultAsync(
            await sessions.ReloadAsync(session, discardChanges: true, cancellationToken).ConfigureAwait(true),
            cancellationToken).ConfigureAwait(true);
    }

    private async Task SaveAsInteractiveAsync(ProjectSession session, CancellationToken cancellationToken)
    {
        var path = await storage.PickSaveProjectAsync(session.Name + ".mocprj", cancellationToken)
            .ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        await SaveAsCoreAsync(session, path, cancellationToken).ConfigureAwait(true);
    }

    private async Task SaveAsCoreAsync(
        ProjectSession session,
        string path,
        CancellationToken cancellationToken)
    {
        await ApplyResultAsync(
            await sessions.SaveAsAsync(session, path, cancellationToken).ConfigureAwait(true),
            cancellationToken).ConfigureAwait(true);
    }

    /// <summary>
    /// Saves the session to the chosen path. A target equal to the session's current path behaves as a normal
    /// Save and runs the external-change check/prompt before delegating.
    /// </summary>
    /// <param name="session">The session to save.</param>
    /// <param name="path">The chosen target path.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes after the operation.</returns>
    public async Task SaveAsAsync(
        ProjectSession session,
        string path,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (IsCurrentPath(session, path)
            && !await ConfirmBeforeSaveAsync(session, cancellationToken).ConfigureAwait(true))
        {
            return;
        }

        await SaveAsCoreAsync(session, path, cancellationToken).ConfigureAwait(true);
    }

    private bool IsCurrentPath(ProjectSession session, string path) =>
        string.Equals(
            probe.GetFullPath(path),
            probe.GetFullPath(session.Path),
            probe.PathComparison);

    /// <summary>
    /// Reloads the active project after the discard confirmation.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes after the operation.</returns>
    public async Task ReloadActiveAsync(CancellationToken cancellationToken = default)
    {
        if (sessions.ActiveSession is not { } session)
        {
            return;
        }

        if (session.IsDirty)
        {
            var confirmed = await dialogs.ConfirmAsync(
                new ConfirmDialogRequest(
                    "Reload and discard changes?",
                    $"'{session.Name}' has unsaved changes. Reloading discards them.",
                    "Reload",
                    "Keep",
                    IsDestructive: true),
                cancellationToken).ConfigureAwait(true);
            if (!confirmed)
            {
                return;
            }
        }

        await ApplyResultAsync(
            await sessions.ReloadAsync(session, discardChanges: true, cancellationToken).ConfigureAwait(true),
            cancellationToken).ConfigureAwait(true);
    }

    private async Task PromptRecoveryAsync(
        ProjectSession session,
        Mocassin.App.ViewModels.Recovery.RecoveryCandidate candidate,
        CancellationToken cancellationToken)
    {
        var choice = await dialogs.ChooseAsync(
            new ChoiceDialogRequest(
                "Recovery available",
                $"A recovery snapshot for '{session.Name}' is available. Recover it, discard it, or decide later?",
                [
                    new DialogChoice("recover", "Recover", IsDefault: true),
                    new DialogChoice("discard", "Discard"),
                    new DialogChoice("later", "Decide later", IsCancel: true),
                ]),
            cancellationToken).ConfigureAwait(true);
        switch (choice.ChoiceId)
        {
            case "recover":
                await ApplyResultAsync(
                    await sessions.RecoverAsync(session, candidate, cancellationToken).ConfigureAwait(true),
                    cancellationToken).ConfigureAwait(true);
                break;
            case "discard":
                await ApplyResultAsync(
                    await sessions.DiscardRecoveryAsync(session, candidate, cancellationToken)
                        .ConfigureAwait(true),
                    cancellationToken).ConfigureAwait(true);
                break;
            default:
                session.PendingRecovery = candidate;
                break;
        }
    }

    /// <summary>
    /// Reports a failed project result through the shared console and notification path.
    /// </summary>
    /// <param name="result">The failed result.</param>
    internal void ReportFailure(ProjectSessionResult result) => failures.Report(result);

    private static bool ShouldNavigateToOverview(ProjectSessionOutcome outcome) =>
        outcome is ProjectSessionOutcome.Created
            or ProjectSessionOutcome.Opened
            or ProjectSessionOutcome.OpenedReadOnly
            or ProjectSessionOutcome.Reloaded
            or ProjectSessionOutcome.Recovered;
}
