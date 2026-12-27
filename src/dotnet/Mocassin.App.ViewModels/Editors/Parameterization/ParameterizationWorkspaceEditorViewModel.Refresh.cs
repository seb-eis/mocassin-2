// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.App.ViewModels.Editing;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Parameterization;

/// <summary>
/// Project-change, compiled-session invalidation, session metadata, and document-size cache half of the workspace.
/// </summary>
internal sealed partial class ParameterizationWorkspaceEditorViewModel
{
    private readonly object sizeCacheLock = new();

    /// <inheritdoc />
    protected override void BeforeProjectChanged(ProjectChangedEventArgs args)
    {
        if (args.Kind == ProjectChangeKind.Saved)
        {
            return;
        }

        if (args.Kind == ProjectChangeKind.Replaced)
        {
            compileCts?.Cancel();
            Interlocked.Increment(ref compileVersion);
            compilation = null;
            modelChanged = false;
            compileStatusText = "Not compiled.";
            compileDiagnosticsText = string.Empty;
            retainedRebaseDiagnostics.Clear();
            sessionModified.Clear();
            structuralDiagnostics.Clear();
            summaryCache.Clear();
            projectDiagnosticsSnapshot = null;
            projectDiagnosticsCache = [];
            structuralErrorSnapshot = null;
            modelSnapshotValiditySnapshot = null;
            SetWorkspaceMessage(null);
            ScheduleSizeCache(args.Current);
            NotifyCompileProperties();
            return;
        }

        UpdateSessionMetadata(args.Previous, args.Current);
        InvalidateIfModelChanged(args.Current);
        ScheduleSizeCache(args.Current);
    }

    private void UpdateSessionMetadata(ProjectModel previous, ProjectModel current)
    {
        var previousTemplates = (previous.Parameterizations.IsDefault
                ? ImmutableArray<ParameterizationTemplate>.Empty
                : previous.Parameterizations)
            .Where(static template => template is not null)
            .ToDictionary(static template => template.Id);
        var currentTemplates = (current.Parameterizations.IsDefault
                ? ImmutableArray<ParameterizationTemplate>.Empty
                : current.Parameterizations)
            .Where(static template => template is not null)
            .ToArray();
        var currentIds = currentTemplates.Select(static template => template.Id).ToHashSet();

        foreach (var id in sessionModified.Keys.Where(id => !currentIds.Contains(id)).ToArray())
        {
            sessionModified.Remove(id);
            retainedRebaseDiagnostics.Remove(id);
        }

        var now = clock.GetUtcNow().ToUniversalTime();
        foreach (var template in currentTemplates)
        {
            if (previousTemplates.TryGetValue(template.Id, out var previousTemplate) &&
                ReferenceEquals(previousTemplate, template))
            {
                continue;
            }

            sessionModified[template.Id] = now;
            retainedRebaseDiagnostics.Remove(template.Id);
        }
    }

    private void InvalidateIfModelChanged(ProjectModel project)
    {
        if (compilation is not { IsSuccess: true } active || modelChanged)
        {
            return;
        }

        var hash = hasher.ComputeModel(project);
        if (string.Equals(active.ProjectModelHash, hash, StringComparison.Ordinal))
        {
            return;
        }

        compilation = null;
        modelChanged = true;
        summaryCache.Clear();
        compileStatusText = "The model changed; compile the model to compare templates.";
        compileDiagnosticsText = string.Empty;
        NotifyCompileProperties();
    }

    private void InvalidateCompiledSession(bool showModelChanged)
    {
        compilation = null;
        modelChanged = showModelChanged;
        summaryCache.Clear();
        compileStatusText = showModelChanged
            ? "The model changed; compile the model to compare templates."
            : "Not compiled.";
        compileDiagnosticsText = string.Empty;
        NotifyCompileProperties();
    }

    private void NotifyCompileProperties()
    {
        OnPropertyChanged(nameof(Compilation));
        OnPropertyChanged(nameof(IsCompiled));
        OnPropertyChanged(nameof(IsCompileNeeded));
        OnPropertyChanged(nameof(CompiledModelSignature));
        OnPropertyChanged(nameof(CompileDiagnostics));
        OnPropertyChanged(nameof(CompileStatusText));
        OnPropertyChanged(nameof(CompileDiagnosticsText));
        OnPropertyChanged(nameof(HasCompileDiagnostics));
        OnPropertyChanged(nameof(ModelChangedBannerVisible));
        OnPropertyChanged(nameof(ModelChangedBannerText));
        OnPropertyChanged(nameof(CanRebaseSelected));
        OnPropertyChanged(nameof(WorkspaceGateMessage));
        CompileCommand.NotifyCanExecuteChanged();
        CancelCompileCommand.NotifyCanExecuteChanged();
        RebaseCommand.NotifyCanExecuteChanged();
    }

    private void NotifyBusyState()
    {
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(IsOperationBusy));
        OnPropertyChanged(nameof(OperationStatusText));
        OnPropertyChanged(nameof(WorkspaceGateMessage));
        OnPropertyChanged(nameof(GateMessage));
        OnPropertyChanged(nameof(CanRebaseSelected));
        OnPropertyChanged(nameof(CanExecuteExportJson));
        OnPropertyChanged(nameof(CanImportJson));
        CompileCommand.NotifyCanExecuteChanged();
        CancelCompileCommand.NotifyCanExecuteChanged();
        CancelOperationCommand.NotifyCanExecuteChanged();
        AddCommand.NotifyCanExecuteChanged();
        DuplicateCommand.NotifyCanExecuteChanged();
        ImportJsonCommand.NotifyCanExecuteChanged();
        RebaseCommand.NotifyCanExecuteChanged();
        ExportJsonCommand.NotifyCanExecuteChanged();
        RemoveCommand.NotifyCanExecuteChanged();
    }

    private (long Version, CancellationToken Token) BeginOperation(string statusText)
    {
        operationCts?.Cancel();
        operationCts?.Dispose();
        operationCts = new CancellationTokenSource();
        var version = Interlocked.Increment(ref operationVersion);
        isOperationBusy = true;
        operationStatusText = statusText;
        NotifyBusyState();
        return (version, operationCts.Token);
    }

    private bool IsCurrentOperation(long version) =>
        !disposed && version == Interlocked.Read(ref operationVersion);

    private void CompleteOperation(long version)
    {
        if (version != Interlocked.Read(ref operationVersion))
        {
            return;
        }

        operationCts?.Dispose();
        operationCts = null;
        isOperationBusy = false;
        operationStatusText = string.Empty;
        NotifyBusyState();
    }

    private void CancelOperation()
    {
        if (!isOperationBusy)
        {
            return;
        }

        operationCts?.Cancel();
        operationStatusText = "Cancelling…";
        OnPropertyChanged(nameof(OperationStatusText));
    }

    private async Task SetCanceledOperationMessageAsync()
    {
        try
        {
            await dispatcher.InvokeAsync(() => SetWorkspaceMessage("The operation was cancelled."));
        }
        catch (OperationCanceledException)
        {
            SetWorkspaceMessage("The operation was cancelled.");
        }
    }

    private void ScheduleSizeCache(ProjectModel project)
    {
        if (disposed)
        {
            return;
        }

        sizeCacheCts?.Cancel();
        sizeCacheCts?.Dispose();
        var cts = new CancellationTokenSource();
        sizeCacheCts = cts;
        var token = cts.Token;
        var snapshot = project;
        sizeCacheTask = Task.Run(
            () =>
            {
                try
                {
                    var bytes = source.MeasureDocumentBytes(snapshot);
                    if (token.IsCancellationRequested)
                    {
                        return;
                    }

                    lock (sizeCacheLock)
                    {
                        if (!disposed)
                        {
                            cachedDocumentBytesSnapshot = snapshot;
                            cachedDocumentBytes = bytes;
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
                {
                    lock (sizeCacheLock)
                    {
                        if (ReferenceEquals(cachedDocumentBytesSnapshot, snapshot))
                        {
                            cachedDocumentBytesSnapshot = null;
                            cachedDocumentBytes = null;
                        }
                    }
                }
            },
            token);
    }

    /// <summary>Waits for the current background size-cache task, swallowing cancellation.</summary>
    internal async Task WaitForSizeCacheAsync()
    {
        try
        {
            await sizeCacheTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private bool TryCachedBoundFastPath(long upperBoundDelta, out bool usedFastPath)
    {
        long? bytes;
        lock (sizeCacheLock)
        {
            bytes = ReferenceEquals(cachedDocumentBytesSnapshot, Project) ? cachedDocumentBytes : null;
        }

        if (bytes is { } cached && cached >= 0 && cached + upperBoundDelta <= MaxDocumentBytes)
        {
            Interlocked.Increment(ref documentSizeFastPathCount);
            usedFastPath = true;
            return true;
        }

        usedFastPath = false;
        return false;
    }

    private ImmutableArray<Diagnostic> RunExactSizePreflight(
        ProjectModel candidate,
        ParameterizationId? templateId = null)
    {
        Interlocked.Increment(ref documentSizeExactPreflightCount);
        return source.ValidateDocumentSize(candidate, templateId);
    }

    private Task<ImmutableArray<Diagnostic>> RunExactSizePreflightAsync(
        ProjectModel candidate,
        ParameterizationId? templateId,
        CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref documentSizeExactPreflightCount);
        return Task.Run(
            () =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                return source.ValidateDocumentSize(candidate, templateId, cancellationToken);
            },
            cancellationToken);
    }

    private void RefreshAfterCompiledStateChange()
    {
        RebuildRows();
        if (Detail is ParameterizationTemplateDetailViewModel detail)
        {
            detail.RefreshFromWorkspace();
        }

        NotifyCompileProperties();
        OnPropertyChanged(nameof(IsCompiled));
        OnPropertyChanged(nameof(IsCompileNeeded));
        OnPropertyChanged(nameof(CompiledModelSignature));
        OnPropertyChanged(nameof(CanRebaseSelected));
        UpdateEmptyStatePanel();
        RebaseCommand.NotifyCanExecuteChanged();
        ExportJsonCommand.NotifyCanExecuteChanged();
    }
}
