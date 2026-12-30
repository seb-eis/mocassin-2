// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Recovery;
using Mocassin.App.ViewModels.Settings;
using Mocassin.App.ViewModels.Settings.Blocks;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Editing;
using Mocassin.Packages.Projects;
using Mocassin.Packages.Projects.Templates;
using Mocassin.Packages.Projects.Validation;

namespace Mocassin.App.ViewModels.Projects;

/// <summary>
/// Project lifecycle state machine over the shared store and validation pipeline.
/// </summary>
internal sealed class ProjectSessionService : IProjectSessionService
{
    private readonly ProjectStore store;
    private readonly ProjectValidationPipeline pipeline;
    private readonly IProjectFileProbe probe;
    private readonly IProjectWorkspace workspace;
    private readonly ISettingsService settings;
    private readonly TimeProvider timeProvider;
    private readonly IRecoveryStore recovery;
    private readonly ProjectRecoveryDetector recoveryDetector;
    private readonly Dictionary<ProjectSession, EventHandler<ProjectChangedEventArgs>> changeHandlers = [];
    private Task maintenance = Task.CompletedTask;

    /// <summary>
    /// Initializes the session service.
    /// </summary>
    /// <param name="store">The store configured with <see cref="ProjectStoreOptions.ValidateOnLoad"/> disabled.</param>
    /// <param name="pipeline">The in-memory validation pipeline.</param>
    /// <param name="probe">The app-local file probe.</param>
    /// <param name="workspace">The project workspace.</param>
    /// <param name="settings">The application settings.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="recovery">The application-local recovery store.</param>
    public ProjectSessionService(
        ProjectStore store,
        ProjectValidationPipeline pipeline,
        IProjectFileProbe probe,
        IProjectWorkspace workspace,
        ISettingsService settings,
        TimeProvider timeProvider,
        IRecoveryStore recovery)
    {
        if (store.Options.ValidateOnLoad)
        {
            throw new ArgumentException(
                "The project session service requires ProjectStoreOptions.ValidateOnLoad = false to avoid double validation.",
                nameof(store));
        }

        this.store = store;
        this.pipeline = pipeline;
        this.probe = probe;
        this.workspace = workspace;
        this.settings = settings;
        this.timeProvider = timeProvider;
        this.recovery = recovery ?? throw new ArgumentNullException(nameof(recovery));
        recoveryDetector = new ProjectRecoveryDetector(store, recovery, probe, timeProvider);
    }

    /// <inheritdoc />
    public IReadOnlyList<ProjectSession> Sessions =>
        workspace.Projects.Select(entry => entry.Session).ToList();

    /// <inheritdoc />
    public ProjectSession? ActiveSession => workspace.ActiveProject?.Session;

    /// <inheritdoc />
    public async Task<ProjectSessionResult> CreateAsync(
        ProjectTemplateKind kind,
        string name,
        string directory,
        CancellationToken cancellationToken = default)
    {
        var nameResult = ProjectPathRules.NormalizeName(name);
        if (!nameResult.IsSuccess)
        {
            return Failure(ProjectSessionOutcome.InvalidContent, nameResult.Message);
        }

        string fullDirectory;
        try
        {
            fullDirectory = probe.GetFullPath(directory);
        }
        catch (Exception exception) when (exception is ArgumentException
                                              or NotSupportedException
                                              or PathTooLongException)
        {
            return Failure(
                ProjectSessionOutcome.InvalidContent,
                $"The selected target directory is not valid: {exception.Message}");
        }

        var targetPath = probe.Combine(fullDirectory, nameResult.Name + ".mocprj");
        var target = ProjectPathRules.ValidateTarget(
            fullDirectory,
            nameResult,
            probe.GetTargetState(targetPath));
        if (!target.IsSuccess)
        {
            return target.Failure switch
            {
                ProjectPathFailure.ExistingTarget => Failure(ProjectSessionOutcome.ExistingTarget, target.Message),
                ProjectPathFailure.InvalidTargetPath => Failure(ProjectSessionOutcome.Io, target.Message),
                ProjectPathFailure.IoFailure => Failure(ProjectSessionOutcome.Io, target.Message),
                _ => Failure(ProjectSessionOutcome.InvalidContent, target.Message),
            };
        }

        if (!probe.TryCreateDirectory(fullDirectory, out var directoryError))
        {
            return Failure(ProjectSessionOutcome.Io, directoryError);
        }

        var project = ProjectTemplateFactory.CreateProject(kind, nameResult.Name, timeProvider.GetUtcNow());
        var save = await store.SaveAsync(project, target.FullPath, cancellationToken);
        if (!save.IsSuccess)
        {
            return Failure(ProjectSessionOutcome.SaveFailed, save.Diagnostics);
        }

        var load = new ProjectLoadResult(save.SavedProject, ImmutableArray<Diagnostic>.Empty);
        var session = ProjectSession.CreateFromLoad(
            load,
            target.FullPath,
            probe.GetStamp(target.FullPath).LastWriteUtc,
            isReadOnly: false,
            lockPath: null,
            pipeline,
            timeProvider);
        session.Stamp = probe.GetStamp(target.FullPath);
        session.LastWrittenUtc = session.Stamp.LastWriteUtc;
        await AcquireLockAsync(session, cancellationToken);
        AddSession(session);
        await RecordOpenAsync(session, cancellationToken);
        return new ProjectSessionResult(ProjectSessionOutcome.Created, session);
    }

    /// <inheritdoc />
    public async Task<ProjectSessionResult> OpenAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        var fullPath = probe.GetFullPath(path);
        if (FindByPath(fullPath) is { } existing)
        {
            return await ActivateSessionAsync(existing, cancellationToken);
        }

        var load = await store.LoadAsync(fullPath, cancellationToken);
        if (load.Project is null)
        {
            return Failure(MapFailure(load.FailureKind), load.Diagnostics, load.Diagnostics.FirstOrDefault()?.Message);
        }

        var stamp = probe.GetStamp(fullPath);
        var session = ProjectSession.CreateFromLoad(
            load,
            fullPath,
            stamp.LastWriteUtc,
            isReadOnly: false,
            lockPath: null,
            pipeline,
            timeProvider);
        session.Stamp = stamp;
        var lockResult = await store.AcquireLockAsync(fullPath, cancellationToken);
        if (lockResult.IsSuccess)
        {
            session.FileLock = lockResult.Lock;
            session.LockPath = lockResult.Lock!.Path;
        }
        else
        {
            session.IsReadOnly = true;
            session.LockPath = ProjectStore.GetLockPath(fullPath);
        }

        AddSession(session);
        session.AvailableRecovery = await recoveryDetector.DetectAsync(session, load.Project, cancellationToken).ConfigureAwait(true);
        await RecordOpenAsync(session, cancellationToken);
        return new ProjectSessionResult(
            session.IsReadOnly ? ProjectSessionOutcome.OpenedReadOnly : ProjectSessionOutcome.Opened,
            session,
            lockResult.Diagnostics);
    }

    /// <inheritdoc />
    public async Task<ProjectSessionResult> ActivateAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        var fullPath = probe.GetFullPath(path);
        var session = FindByPath(fullPath);
        return session is null
            ? Failure(ProjectSessionOutcome.NotFound, "The project is not open.")
            : await ActivateSessionAsync(session, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<ProjectSessionResult> SaveAsync(
        ProjectSession session,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session.IsReadOnly || session.FileLock is null)
        {
            return Failure(ProjectSessionOutcome.Locked, "The project is read-only.");
        }

        var change = CheckExternalChange(session);
        if (change != ProjectExternalChange.Unchanged)
        {
            return Failure(
                ProjectSessionOutcome.SaveFailed,
                change == ProjectExternalChange.Deleted
                    ? "The project file was deleted; use Save As."
                    : "The project file changed externally; reload it before saving.");
        }

        await session.Gate.WaitAsync(cancellationToken);
        try
        {
            session.EditCoordinator.RaiseBeforeSave();
            var result = await store.SaveAsync(session.Project, session.Path, cancellationToken);
            if (!result.IsSuccess)
            {
                return Failure(ProjectSessionOutcome.SaveFailed, result.Diagnostics);
            }

            session.Stamp = probe.GetStamp(session.Path);
            session.LastWrittenUtc = session.Stamp.LastWriteUtc;
            session.Document.MarkSaved();
            session.EditCoordinator.NotifySaved();
            if (session.PendingRecovery is null)
            {
                await DeleteSnapshotsAsync(session, includePending: false, cancellationToken);
            }

            await RecordSavedAsync(session, cancellationToken);
            return new ProjectSessionResult(ProjectSessionOutcome.Saved, session);
        }
        finally
        {
            session.Gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<ProjectSessionResult> SaveAsAsync(
        ProjectSession session,
        string path,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        var fullPath = probe.GetFullPath(path);
        var other = FindByPath(fullPath);
        if (other is not null && !ReferenceEquals(other, session))
        {
            return Failure(ProjectSessionOutcome.Locked, "Another open session already owns that project path.");
        }

        if (string.Equals(fullPath, probe.GetFullPath(session.Path), probe.PathComparison))
        {
            // Saving over the currently open path is a normal save of the session that already owns that lock.
            return await SaveAsync(session, cancellationToken);
        }

        var directory = probe.GetDirectoryName(fullPath);
        if (string.IsNullOrWhiteSpace(directory))
        {
            return Failure(ProjectSessionOutcome.Io, "The target path has no directory.");
        }

        if (!probe.TryCreateDirectory(directory, out var directoryError))
        {
            return Failure(ProjectSessionOutcome.Io, directoryError);
        }

        await session.Gate.WaitAsync(cancellationToken);
        var previousPath = session.Path;
        try
        {
            var newLock = await store.AcquireLockAsync(fullPath, cancellationToken);
            if (!newLock.IsSuccess)
            {
                return Failure(ProjectSessionOutcome.Locked, newLock.Diagnostics);
            }

            var result = await store.SaveAsync(session.Project, fullPath, cancellationToken);
            if (!result.IsSuccess)
            {
                newLock.Lock?.Dispose();
                return Failure(ProjectSessionOutcome.SaveFailed, result.Diagnostics);
            }

            session.FileLock?.Dispose();
            session.FileLock = newLock.Lock;
            session.LockPath = newLock.Lock!.Path;
            session.Path = fullPath;
            session.IsReadOnly = false;
            session.Stamp = probe.GetStamp(fullPath);
            session.LastWrittenUtc = session.Stamp.LastWriteUtc;
            session.Document.MarkSaved();
            session.EditCoordinator.NotifySaved();
            if (session.PendingRecovery is null)
            {
                ProjectStore.DeleteAutosave(previousPath);
                await DeleteSnapshotsAsync(session, includePending: false, cancellationToken);
            }

            await RecordSavedAsync(session, cancellationToken);
            return new ProjectSessionResult(ProjectSessionOutcome.Saved, session);
        }
        finally
        {
            session.Gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<ProjectSessionResult> ReloadAsync(
        ProjectSession session,
        bool discardChanges = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session.Document.IsDirty && !discardChanges)
        {
            return Failure(
                ProjectSessionOutcome.UnsavedChanges,
                "Reload and discard changes?");
        }

        session.IsClosing = true;
        var acquired = false;
        var completed = false;
        try
        {
            await session.Gate.WaitAsync(cancellationToken);
            acquired = true;
            var load = await store.LoadAsync(session.Path, cancellationToken);
            if (load.Project is null)
            {
                return Failure(MapFailure(load.FailureKind), load.Diagnostics, load.Diagnostics.FirstOrDefault()?.Message);
            }

            await DeleteSnapshotsAsync(session, includePending: true, cancellationToken);
            session.PendingRecovery = null;
            session.AvailableRecovery = null;
            session.LoadDiagnostics = load.Diagnostics;
            session.Validation = pipeline.Validate(
                load.Project,
                load.Diagnostics,
                cancellationToken: cancellationToken);
            session.ValidationCoordinator.Reseed(session.Validation, load.Diagnostics);
            var document = new ProjectDocument(load.Project) { MaxUndoDepth = 200 };
            session.Document = document;
            session.EditCoordinator.ReplaceDocument(document, canEdit: !session.IsReadOnly);
            session.Stamp = probe.GetStamp(session.Path);
            session.LastWrittenUtc = session.Stamp.LastWriteUtc;
            session.AvailableRecovery = await recoveryDetector.DetectAsync(session, load.Project, cancellationToken).ConfigureAwait(true);
            await RecordSessionStateAsync(cleanExit: false, cancellationToken);
            session.IsClosing = false;
            completed = true;
            return new ProjectSessionResult(ProjectSessionOutcome.Reloaded, session, load.Diagnostics);
        }
        finally
        {
            if (!completed)
            {
                session.IsClosing = false;
            }

            if (acquired)
            {
                session.Gate.Release();
            }
        }
    }

    /// <inheritdoc />
    public async Task<ProjectSessionResult> CloseAsync(
        ProjectSession session,
        bool discardChanges = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session.Document.IsDirty && !session.IsReadOnly && !discardChanges)
        {
            return Failure(ProjectSessionOutcome.UnsavedChanges, "The project has unsaved changes.");
        }

        session.IsClosing = true;
        var acquired = false;
        var closed = false;
        try
        {
            await session.Gate.WaitAsync(cancellationToken);
            acquired = true;
            if (discardChanges)
            {
                await DeleteSnapshotsAsync(session, includePending: true, cancellationToken);
                session.PendingRecovery = null;
            }
            else if (session.PendingRecovery is null)
            {
                await DeleteSnapshotsAsync(session, includePending: false, cancellationToken);
            }

            if (changeHandlers.Remove(session, out var handler))
            {
                session.EditCoordinator.ProjectChanged -= handler;
            }

            session.AvailableRecovery = null;
            session.FileLock?.Dispose();
            session.FileLock = null;
            workspace.Remove(session.Id);
            closed = true;
            await RecordSessionStateAsync(cleanExit: false, cancellationToken);
            return new ProjectSessionResult(ProjectSessionOutcome.Closed, session);
        }
        finally
        {
            if (!closed)
            {
                session.IsClosing = false;
            }

            if (acquired)
            {
                session.Gate.Release();
            }
        }
    }

    /// <inheritdoc />
    public async Task<ProjectSessionResult> RecoverAsync(
        ProjectSession session,
        RecoveryCandidate candidate,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(candidate);
        if (candidate.ProjectId != session.Id)
        {
            return Failure(ProjectSessionOutcome.InvalidContent, "The recovery snapshot belongs to a different project.");
        }

        await session.Gate.WaitAsync(cancellationToken);
        try
        {
            var load = await store.LoadAsync(candidate.SnapshotPath, cancellationToken);
            if (load.Project is null || load.Project.Metadata.ProjectId != session.Id)
            {
                return Failure(
                    ProjectSessionOutcome.InvalidContent,
                    load.Diagnostics,
                    "The recovery snapshot could not be loaded for this project.");
            }

            var saved = session.Document.LastSavedProject;
            session.LoadDiagnostics = load.Diagnostics;
            session.Validation = pipeline.Validate(
                load.Project,
                load.Diagnostics,
                cancellationToken: cancellationToken);
            session.ValidationCoordinator.Reseed(session.Validation, load.Diagnostics);
            var document = ProjectDocument.CreateRecovered(load.Project, saved, maxUndoDepth: 200);
            session.Document = document;
            session.EditCoordinator.ReplaceDocument(document, canEdit: !session.IsReadOnly);
            session.PendingRecovery = null;
            session.AvailableRecovery = null;
            session.Stamp = probe.GetStamp(session.Path);
            session.LastWrittenUtc = session.Stamp.LastWriteUtc;
            await RecordSessionStateAsync(cleanExit: false, cancellationToken);
            return new ProjectSessionResult(ProjectSessionOutcome.Recovered, session, load.Diagnostics);
        }
        finally
        {
            session.Gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<ProjectSessionResult> DiscardRecoveryAsync(
        ProjectSession session,
        RecoveryCandidate candidate,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(candidate);
        if (candidate.ProjectId != session.Id)
        {
            return Failure(ProjectSessionOutcome.InvalidContent, "The recovery snapshot belongs to a different project.");
        }

        await session.Gate.WaitAsync(cancellationToken);
        try
        {
            if (candidate.Source == RecoverySource.Sidecar)
            {
                // A Save As with a deferred candidate leaves the sidecar at the candidate's old snapshot path,
                // so delete exactly that file rather than deriving one from the new session path.
                ProjectStore.DeleteAutosaveFile(candidate.SnapshotPath);
            }
            else
            {
                await recovery.DeleteAsync(candidate, cancellationToken);
            }

            session.PendingRecovery = null;
            session.AvailableRecovery = null;
            await RecordSessionStateAsync(cleanExit: false, cancellationToken);
            return new ProjectSessionResult(ProjectSessionOutcome.Discarded, session);
        }
        finally
        {
            session.Gate.Release();
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<RecoveryCandidate>> ListRecoveryAsync(CancellationToken cancellationToken = default) =>
        recovery.ListAsync(cancellationToken);

    /// <inheritdoc />
    public Task<int> SweepRecoveryAsync(CancellationToken cancellationToken = default) =>
        recovery.SweepAsync(
            timeProvider.GetUtcNow(),
            RecoveryRetentionPolicy.Retention,
            cancellationToken);

    /// <inheritdoc />
    public Task MarkCleanExitAsync(CancellationToken cancellationToken = default) =>
        RecordSessionStateAsync(cleanExit: true, cancellationToken);

    /// <summary>
    /// Gets the latest queued snapshot-cleanup task, for deterministic tests.
    /// </summary>
    internal Task WhenMaintenanceIdleAsync() => maintenance;

    private void OnSessionProjectChanged(ProjectSession session, ProjectChangedEventArgs args)
    {
        if (args.Kind is not (ProjectChangeKind.Edited or ProjectChangeKind.Undo or ProjectChangeKind.Redo))
        {
            return;
        }

        if (!ReferenceEquals(args.Previous, args.Current))
        {
            session.PendingRecovery = null;
        }

        if (session.PendingRecovery is not null || session.Document.IsDirty)
        {
            return;
        }

        maintenance = CleanupAsync(session);
    }

    private async Task CleanupAsync(ProjectSession session)
    {
        if (!Sessions.Contains(session))
        {
            return;
        }

        // The trigger runs on the UI thread. Keep the continuation there so the workspace/document reads in
        // this method stay UI-thread-confined; the snapshot deletes below are asynchronous file I/O.
        await session.Gate.WaitAsync().ConfigureAwait(true);
        try
        {
            if (!session.Document.IsDirty
                && session.PendingRecovery is null
                && Sessions.Contains(session))
            {
                await DeleteSnapshotsAsync(session, includePending: false, CancellationToken.None)
                    .ConfigureAwait(false);
            }
        }
        finally
        {
            session.Gate.Release();
        }
    }

    private async Task DeleteSnapshotsAsync(
        ProjectSession session,
        bool includePending,
        CancellationToken cancellationToken)
    {
        var pending = session.PendingRecovery;
        if (pending is null || includePending)
        {
            ProjectStore.DeleteAutosave(session.Path);
            await DeleteRecoveryCandidatesAsync(session, exceptSnapshotPath: null, cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        if (pending.Source != RecoverySource.Sidecar)
        {
            ProjectStore.DeleteAutosave(session.Path);
        }

        await DeleteRecoveryCandidatesAsync(session, pending.SnapshotPath, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task DeleteRecoveryCandidatesAsync(
        ProjectSession session,
        string? exceptSnapshotPath,
        CancellationToken cancellationToken)
    {
        var candidates = await recovery.ListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var candidate in candidates)
        {
            if (candidate.ProjectId != session.Id)
            {
                continue;
            }

            if (exceptSnapshotPath is not null
                && string.Equals(candidate.SnapshotPath, exceptSnapshotPath, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            await recovery.DeleteAsync(candidate, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task RecordSessionStateAsync(bool cleanExit, CancellationToken cancellationToken)
    {
        var open = Sessions.Select(session => session.Path).ToArray();
        var active = ActiveSession?.Path;
        await settings.MutateAsync(
            current => current with
            {
                Session = new SessionSettings
                {
                    OpenProjects = [.. open],
                    ActiveProject = active,
                    CleanExit = cleanExit,
                    SavedUtc = timeProvider.GetUtcNow(),
                },
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public ProjectExternalChange CheckExternalChange(ProjectSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!session.Stamp.Exists)
        {
            return ProjectExternalChange.Unchanged;
        }

        var metadata = probe.GetMetadataStamp(session.Path);
        if (!metadata.Exists)
        {
            return ProjectExternalChange.Deleted;
        }

        if (metadata.Length != session.Stamp.Length || metadata.LastWriteUtc != session.Stamp.LastWriteUtc)
        {
            return ProjectExternalChange.Modified;
        }

        if (session.Stamp.DocumentHash is not { Length: > 0 } expected)
        {
            return ProjectExternalChange.Unchanged;
        }

        var actual = probe.GetContentHash(session.Path);
        return actual is { Length: > 0 }
            && string.Equals(actual, expected, StringComparison.Ordinal)
            ? ProjectExternalChange.Unchanged
            : ProjectExternalChange.Modified;
    }

    private async Task<ProjectSessionResult> ActivateSessionAsync(
        ProjectSession session,
        CancellationToken cancellationToken)
    {
        if (workspace.Find(session.Id) is { } entry)
        {
            workspace.Activate(entry);
        }

        await RecordOpenAsync(session, cancellationToken);
        return new ProjectSessionResult(ProjectSessionOutcome.Activated, session);
    }

    private void AddSession(ProjectSession session)
    {
        var entry = new ProjectWorkspaceEntry(session);
        workspace.Add(entry);
        workspace.Activate(entry);
        EventHandler<ProjectChangedEventArgs> handler = (_, args) => OnSessionProjectChanged(session, args);
        changeHandlers[session] = handler;
        session.EditCoordinator.ProjectChanged += handler;
    }

    private ProjectSession? FindByPath(string fullPath) =>
        Sessions.FirstOrDefault(
            session => string.Equals(
                probe.GetFullPath(session.Path),
                fullPath,
                probe.PathComparison));

    private async Task AcquireLockAsync(ProjectSession session, CancellationToken cancellationToken)
    {
        var lockResult = await store.AcquireLockAsync(session.Path, cancellationToken);
        if (lockResult.IsSuccess)
        {
            session.FileLock = lockResult.Lock;
            session.LockPath = lockResult.Lock!.Path;
            return;
        }

        session.IsReadOnly = true;
        session.LockPath = ProjectStore.GetLockPath(session.Path);
    }

    private async Task RecordOpenAsync(ProjectSession session, CancellationToken cancellationToken)
    {
        var directory = probe.GetDirectoryName(session.Path);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            await settings.MutateAsync(
                current => current with
                {
                    Paths = current.Paths with { LastOpenDirectory = directory },
                },
                cancellationToken);
        }

        await settings.AddRecentFileAsync(session.Path, timeProvider.GetUtcNow(), cancellationToken);
        await RecordSessionStateAsync(cleanExit: false, cancellationToken);
    }

    private async Task RecordSavedAsync(ProjectSession session, CancellationToken cancellationToken)
    {
        var directory = probe.GetDirectoryName(session.Path);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            await settings.MutateAsync(
                current => current with
                {
                    Paths = current.Paths with { LastSaveDirectory = directory },
                },
                cancellationToken);
        }

        await settings.AddRecentFileAsync(session.Path, timeProvider.GetUtcNow(), cancellationToken);
        await RecordSessionStateAsync(cleanExit: false, cancellationToken);
    }

    private static ProjectSessionOutcome MapFailure(ProjectLoadFailureKind failure) =>
        failure switch
        {
            ProjectLoadFailureKind.NotFound => ProjectSessionOutcome.NotFound,
            ProjectLoadFailureKind.TooLarge => ProjectSessionOutcome.TooLarge,
            ProjectLoadFailureKind.Io => ProjectSessionOutcome.Io,
            _ => ProjectSessionOutcome.InvalidContent,
        };

    private static ProjectSessionResult Failure(
        ProjectSessionOutcome outcome,
        string? message = null,
        ImmutableArray<Diagnostic> diagnostics = default) =>
        new(outcome, null, diagnostics, message);

    private static ProjectSessionResult Failure(
        ProjectSessionOutcome outcome,
        ImmutableArray<Diagnostic> diagnostics,
        string? message = null) =>
        new(outcome, null, diagnostics, message);
}
