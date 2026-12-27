// SPDX-License-Identifier: MIT

using CommunityToolkit.Mvvm.Input;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Dialogs.Requests;
using Mocassin.Core.Units;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Project;
using Mocassin.Packages.Parameterization;
using Mocassin.Packages.Projects;

namespace Mocassin.App.Tests.Editors.Parameterization;

/// <summary>
/// Pins the candidate document-size preflight: injected effective cap threading, bulk/cell refusals with no
/// undo, cached-bound fast path with near-cap exact fallback, off-thread cancellation, and the separation from
/// the applied-value byte limit.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ParameterizationWorkspaceLimitsTests
{
    [Fact]
    public async Task FillDefaultsRefusesOverCapCandidateWithPrm013AndNoUndo()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var source = new ParameterizationTestSupport.ConfigurableWorkspaceSource(
            ParameterizationTestSupport.RealSource(ParameterizationTestSupport.Options(1024)));
        using var workspace = ParameterizationTestSupport.Create(entry, source);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var template = Assert.Single(entry.Project.Parameterizations);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        Assert.True(detail.Completeness.FillUnsetDefaultsCommand.CanExecute(null));
        await detail.Completeness.FillUnsetDefaultsCommand.ExecuteAsync(null);

        Assert.Equal(undoDepth, entry.Session.Document.UndoStack.Length);
        Assert.Equal(template.SiteEnergies.ToArray(), Assert.Single(entry.Project.Parameterizations).SiteEnergies.ToArray());
        Assert.Contains(ParameterizationDiagnosticCodes.LimitExceeded,
            detail.Completeness.StatusMessage ?? workspace.WorkspaceMessage ?? string.Empty,
            StringComparison.Ordinal);
        Assert.True(workspace.DocumentSizeExactPreflightCount > 0);
    }

    [Fact]
    public async Task FillUnsetDefaultsMaterializationRunsUnderBusyCancelAndLeavesProjectUnchanged()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new ParameterizationTestSupport.ConfigurableWorkspaceSource
        {
            FillUnsetDefaultsHandler = (_, _, _, token) =>
            {
                started.TrySetResult(token);
                token.WaitHandle.WaitOne();
                token.ThrowIfCancellationRequested();
                throw new InvalidOperationException("unreachable");
            },
        };
        using var workspace = ParameterizationTestSupport.Create(entry, source);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var template = Assert.Single(entry.Project.Parameterizations);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
        var panel = detail.Completeness;
        var projectBefore = entry.Project;
        var undo = entry.Session.Document.UndoStack.Length;

        var task = panel.FillUnsetDefaultsCommand.ExecuteAsync(null);
        var token = await started.Task;

        Assert.True(workspace.IsBusy);
        Assert.True(workspace.IsOperationBusy);
        Assert.False(task.IsCompleted);
        Assert.False(panel.FillUnsetDefaultsCommand.CanExecute(null));
        Assert.True(workspace.CancelOperationCommand.CanExecute(null));
        workspace.CancelOperationCommand.Execute(null);
        await task;

        Assert.True(token.IsCancellationRequested);
        Assert.False(workspace.IsBusy);
        Assert.False(workspace.IsOperationBusy);
        Assert.Same(projectBefore, entry.Project);
        Assert.Equal(undo, entry.Session.Document.UndoStack.Length);
        Assert.Contains(
            "cancelled",
            panel.StatusMessage ?? workspace.WorkspaceMessage ?? string.Empty,
            StringComparison.OrdinalIgnoreCase);
        Assert.True(panel.FillUnsetDefaultsCommand.CanExecute(null));
    }

    [Fact]
    public async Task FillUnsetDefaultsPreflightRunsUnderBusyCancelAndLeavesProjectUnchanged()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new ParameterizationTestSupport.ConfigurableWorkspaceSource
        {
            ValidateDocumentSizeHandler = (_, _, token) =>
            {
                started.TrySetResult(token);
                token.WaitHandle.WaitOne();
                token.ThrowIfCancellationRequested();
                return [];
            },
        };
        using var workspace = ParameterizationTestSupport.Create(entry, source);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var template = Assert.Single(entry.Project.Parameterizations);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
        var panel = detail.Completeness;
        var projectBefore = entry.Project;
        var undo = entry.Session.Document.UndoStack.Length;

        var task = panel.FillUnsetDefaultsCommand.ExecuteAsync(null);
        var token = await started.Task;

        Assert.True(workspace.IsBusy);
        Assert.True(workspace.IsOperationBusy);
        Assert.False(task.IsCompleted);
        Assert.False(panel.FillUnsetDefaultsCommand.CanExecute(null));
        Assert.True(workspace.CancelOperationCommand.CanExecute(null));
        workspace.CancelOperationCommand.Execute(null);
        await task;

        Assert.True(token.IsCancellationRequested);
        Assert.False(workspace.IsBusy);
        Assert.False(workspace.IsOperationBusy);
        Assert.Same(projectBefore, entry.Project);
        Assert.Equal(undo, entry.Session.Document.UndoStack.Length);
        Assert.Contains(
            "cancelled",
            panel.StatusMessage ?? workspace.WorkspaceMessage ?? string.Empty,
            StringComparison.OrdinalIgnoreCase);
        Assert.True(panel.FillUnsetDefaultsCommand.CanExecute(null));
    }

    [Fact]
    public async Task DuplicateImportBulkPasteAndCsvRefuseOverCapCandidatesWithNoUndo()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var source = new ParameterizationTestSupport.ConfigurableWorkspaceSource(
            ParameterizationTestSupport.RealSource(ParameterizationTestSupport.Options(1024)));
        var storage = new FakeStorageService();
        var clipboard = new RecordingClipboardService { Text = "0.5" };
        using var workspace = ParameterizationTestSupport.Create(entry, source, clipboard, storage);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var template = Assert.Single(entry.Project.Parameterizations);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        await ParameterizationTestSupport.DuplicateAsync(workspace);
        Assert.Equal(undoDepth, entry.Session.Document.UndoStack.Length);
        Assert.Contains(ParameterizationDiagnosticCodes.LimitExceeded, workspace.WorkspaceMessage ?? string.Empty, StringComparison.Ordinal);

        var fragment = new ParameterizationTemplateExchange().Export(entry.Project, [template.Id]);
        Assert.True(fragment.IsSuccess);
        storage.OpenPath = "/virtual/import.mocprj";
        storage.Files[storage.OpenPath] = fragment.Text!;
        await workspace.ImportJsonCommand.ExecuteAsync(null);
        Assert.Equal(undoDepth, entry.Session.Document.UndoStack.Length);
        Assert.False(string.IsNullOrWhiteSpace(workspace.WorkspaceMessage));

        var site = entry.Project.Structure.Sites.Single(candidate => candidate.Name == "O");
        var oxygen = entry.Project.Particles.Single(candidate => candidate.Name == "O2-").Id;
        detail.SiteEnergies.SelectSite(site.Id.Value, oxygen, focus: false);
        await detail.SiteEnergies.PasteCommand.ExecuteAsync(null);
        Assert.Equal(undoDepth, entry.Session.Document.UndoStack.Length);
        Assert.Contains(ParameterizationDiagnosticCodes.LimitExceeded,
            detail.SiteEnergies.StatusMessage ?? string.Empty,
            StringComparison.Ordinal);

        storage.OpenPath = "/virtual/site-energies.csv";
        storage.Files[storage.OpenPath] = SiteEnergyCsv.Format(entry.Project, template);
        await detail.SiteEnergies.ImportCommand.ExecuteAsync(null);
        Assert.NotNull(detail.SiteEnergies.PendingImport);
        await detail.SiteEnergies.ApplyImportCommand.ExecuteAsync(null);
        Assert.Equal(undoDepth, entry.Session.Document.UndoStack.Length);
        Assert.Contains(ParameterizationDiagnosticCodes.LimitExceeded,
            detail.SiteEnergies.StatusMessage ?? string.Empty,
            StringComparison.Ordinal);

        await detail.StablePairs.SetAllZeroCommand.ExecuteAsync(null);
        Assert.Equal(undoDepth, entry.Session.Document.UndoStack.Length);
        Assert.Contains(ParameterizationDiagnosticCodes.LimitExceeded,
            detail.StablePairs.StatusMessage ?? string.Empty,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConfiguredSmallDocumentCapReachesWorkspaceExchangeAndStoreConsistently()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var options = ParameterizationTestSupport.Options(64);
        var source = ParameterizationTestSupport.RealSource(options);
        var exchange = new ParameterizationTemplateExchange(options);
        var store = new ProjectStore(new ManualTimeProvider(), options);
        using var workspace = ParameterizationTestSupport.Create(entry, source);
        using var temp = new TempWorkspace();
        var path = System.IO.Path.Combine(temp.Path, "ceria.mocprj");

        Assert.Equal(64, workspace.MaxDocumentBytes);
        Assert.Equal(64, source.MaxDocumentBytes);
        Assert.Equal(64, exchange.MaxDocumentBytes);
        Assert.Equal(64, store.Options.MaxDocumentBytes);
        Assert.Same(options, store.Options);
        var template = Assert.Single(entry.Project.Parameterizations);
        Assert.Contains(
            source.ValidateDocumentSize(entry.Project, template.Id),
            diagnostic => diagnostic.Code == ParameterizationDiagnosticCodes.LimitExceeded);
        var exported = exchange.Export(entry.Project, [template.Id]);
        Assert.False(exported.IsSuccess);
        var saved = await store.SaveAsync(entry.Project, path);
        Assert.False(saved.IsSuccess);
        Assert.Contains(saved.Diagnostics, diagnostic =>
            diagnostic.Code == ProjectDiagnosticCodes.InvalidDocument &&
            diagnostic.Message.Contains("exceeds the configured 64 byte limit", StringComparison.Ordinal));
        Assert.False(System.IO.File.Exists(path));
    }

    [Fact]
    public async Task SingleCellEditUsesCachedBoundFastPathAndExactNearCapFallback()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var fastSource = new ParameterizationTestSupport.ConfigurableWorkspaceSource(
            ParameterizationTestSupport.RealSource(ParameterizationTestSupport.Options(1_000_000)));
        using var fast = ParameterizationTestSupport.Create(entry, fastSource);
        await fast.WaitForSizeCacheAsync();
        Assert.NotNull(fast.CachedDocumentBytes);
        var template = Assert.Single(entry.Project.Parameterizations);
        var detail = ParameterizationTestSupport.RequireDetail(fast, template.Id.Value);
        var site = entry.Project.Structure.Sites.Single(candidate => candidate.Name == "O");
        var oxygen = entry.Project.Particles.Single(candidate => candidate.Name == "O2-").Id;
        detail.SiteEnergies.SelectSite(site.Id.Value, oxygen, focus: false);
        var undo = entry.Session.Document.UndoStack.Length;
        var fastResult = detail.SiteEnergies.Matrix.Commit(
            detail.SiteEnergies.Matrix.Matrix.ActiveCell,
            "0.3");
        Assert.True(fastResult.IsSuccess);
        Assert.Equal(undo + 1, entry.Session.Document.UndoStack.Length);
        Assert.Equal(0, fastSource.ValidateSizeCalls);
        Assert.True(fast.DocumentSizeFastPathCount > 0);

        var nearEntry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var measured = new ParameterizationWorkspaceService().MeasureDocumentBytes(nearEntry.Project);
        var nearSource = new ParameterizationTestSupport.ConfigurableWorkspaceSource(
            ParameterizationTestSupport.RealSource(ParameterizationTestSupport.Options(measured - 1)));
        using var near = ParameterizationTestSupport.Create(nearEntry, nearSource);
        await near.WaitForSizeCacheAsync();
        Assert.Equal(measured, near.CachedDocumentBytes);
        var nearTemplate = Assert.Single(nearEntry.Project.Parameterizations);
        var nearDetail = ParameterizationTestSupport.RequireDetail(near, nearTemplate.Id.Value);
        nearDetail.SiteEnergies.SelectSite(site.Id.Value, oxygen, focus: false);
        var nearUndo = nearEntry.Session.Document.UndoStack.Length;
        var nearResult = nearDetail.SiteEnergies.Matrix.Commit(
            nearDetail.SiteEnergies.Matrix.Matrix.ActiveCell,
            "0.3");
        Assert.False(nearResult.IsSuccess);
        Assert.True(nearSource.ValidateSizeCalls > 0);
        Assert.Equal(nearUndo, nearEntry.Session.Document.UndoStack.Length);
        Assert.Contains(ParameterizationDiagnosticCodes.LimitExceeded,
            nearDetail.SiteEnergies.StatusMessage ?? string.Empty,
            StringComparison.Ordinal);
        Assert.True(near.DocumentSizeExactPreflightCount > 0);
        Assert.Equal(0, near.DocumentSizeFastPathCount);
    }

    [Fact]
    public async Task BulkPreflightRunsOffUiThreadAndHonoursCancellation()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new ParameterizationTestSupport.ConfigurableWorkspaceSource
        {
            ValidateDocumentSizeHandler = (_, _, token) =>
            {
                started.TrySetResult(token);
                token.WaitHandle.WaitOne();
                token.ThrowIfCancellationRequested();
                return [];
            },
        };
        using var workspace = ParameterizationTestSupport.Create(entry, source);
        var template = Assert.Single(entry.Project.Parameterizations);
        Assert.True(workspace.RequestSelection(template.Id.Value));
        var undo = entry.Session.Document.UndoStack.Length;
        using var cancellation = new CancellationTokenSource();

        var task = workspace.CommitTemplateAsync(
            template with { Name = "Bulk preflight" },
            "Bulk preflight edit",
            exactPreflight: true,
            cancellation.Token);
        var token = await started.Task;
        Assert.False(task.IsCompleted);
        cancellation.Cancel();
        var result = await task;

        Assert.True(token.IsCancellationRequested);
        Assert.Equal(EditApplyOutcome.Rejected, result.Outcome);
        Assert.Contains("cancelled", result.Message ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(undo, entry.Session.Document.UndoStack.Length);
    }

    [Fact]
    public async Task AddCompileAndDuplicateRunOffThreadCancellableWithBusyState()
    {
        var addEntry = await ParameterizationTestSupport.LoadCeriaAsync();
        var addStarted = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var addSource = new ParameterizationTestSupport.ConfigurableWorkspaceSource
        {
            CreateTemplateHandler = (_, _, token) =>
            {
                addStarted.TrySetResult(token);
                token.WaitHandle.WaitOne();
                token.ThrowIfCancellationRequested();
                throw new InvalidOperationException("unreachable");
            },
        };
        using (var workspace = ParameterizationTestSupport.Create(addEntry, addSource))
        {
            var undo = addEntry.Session.Document.UndoStack.Length;
            var task = ((IAsyncRelayCommand)workspace.AddCommand).ExecuteAsync(null);
            var token = await addStarted.Task;
            Assert.True(workspace.IsBusy);
            Assert.True(workspace.IsOperationBusy);
            Assert.False(task.IsCompleted);
            Assert.False(workspace.AddCommand.CanExecute(null));
            Assert.True(workspace.CancelOperationCommand.CanExecute(null));
            workspace.CancelOperationCommand.Execute(null);
            await task;

            Assert.True(token.IsCancellationRequested);
            Assert.False(workspace.IsBusy);
            Assert.False(workspace.IsOperationBusy);
            Assert.Equal(undo, addEntry.Session.Document.UndoStack.Length);
            Assert.Contains("cancelled", workspace.WorkspaceMessage ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        }

        var duplicateEntry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var duplicateStarted = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var duplicateSource = new ParameterizationTestSupport.ConfigurableWorkspaceSource
        {
            ValidateDocumentSizeHandler = (_, _, token) =>
            {
                duplicateStarted.TrySetResult(token);
                token.WaitHandle.WaitOne();
                token.ThrowIfCancellationRequested();
                return [];
            },
        };
        using var duplicateWorkspace = ParameterizationTestSupport.Create(duplicateEntry, duplicateSource);
        await ParameterizationTestSupport.CompileAsync(duplicateWorkspace);
        var original = Assert.Single(duplicateEntry.Project.Parameterizations);
        Assert.True(duplicateWorkspace.RequestSelection(original.Id.Value));
        var duplicateUndo = duplicateEntry.Session.Document.UndoStack.Length;
        var duplicateTask = ((IAsyncRelayCommand)duplicateWorkspace.DuplicateCommand).ExecuteAsync(null);
        var duplicateToken = await duplicateStarted.Task;
        Assert.True(duplicateWorkspace.IsBusy);
        Assert.False(duplicateTask.IsCompleted);
        Assert.False(duplicateWorkspace.DuplicateCommand.CanExecute(null));
        duplicateWorkspace.CancelOperationCommand.Execute(null);
        await duplicateTask;

        Assert.True(duplicateToken.IsCancellationRequested);
        Assert.False(duplicateWorkspace.IsBusy);
        Assert.Equal(duplicateUndo, duplicateEntry.Session.Document.UndoStack.Length);
        Assert.Single(duplicateEntry.Project.Parameterizations);
        Assert.Contains("cancelled", duplicateWorkspace.WorkspaceMessage ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ImportJsonPreflightRunsOffThreadCancellableWithBusyState()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var template = Assert.Single(entry.Project.Parameterizations);
        var imported = template with { Id = Mocassin.Core.Ids.ParameterizationId.New(), Name = "Imported parameters" };
        var fragment = new ParameterizationTemplateExchange().Export(
            entry.Project with { Parameterizations = [imported] },
            [imported.Id]);
        Assert.True(fragment.IsSuccess);
        var storage = new FakeStorageService
        {
            OpenPath = "/virtual/import.mocprj",
            Files = { ["/virtual/import.mocprj"] = fragment.Text! },
        };
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new ParameterizationTestSupport.ConfigurableWorkspaceSource
        {
            ValidateDocumentSizeHandler = (_, _, token) =>
            {
                started.TrySetResult(token);
                token.WaitHandle.WaitOne();
                token.ThrowIfCancellationRequested();
                return [];
            },
        };
        using var workspace = ParameterizationTestSupport.Create(entry, source, storage: storage);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var undo = entry.Session.Document.UndoStack.Length;
        var task = workspace.ImportJsonCommand.ExecuteAsync(null);
        var token = await started.Task;
        Assert.True(workspace.IsBusy);
        Assert.True(workspace.IsOperationBusy);
        Assert.False(task.IsCompleted);
        Assert.False(workspace.ImportJsonCommand.CanExecute(null));
        workspace.CancelOperationCommand.Execute(null);
        await task;

        Assert.True(token.IsCancellationRequested);
        Assert.False(workspace.IsBusy);
        Assert.Equal(undo, entry.Session.Document.UndoStack.Length);
        Assert.Single(entry.Project.Parameterizations);
        Assert.Contains("cancelled", workspace.WorkspaceMessage ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RebaseConfirmAndSiteCsvApplyPreflightRunOffThreadCancellableWithBusyState()
    {
        var dialogs = new RecordingDialogService
        {
            RebaseHandler = request =>
            {
                var options = new ParameterizationRebaseOptions();
                return new RebaseDialogResult(options, request.Preview(options));
            },
        };
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new ParameterizationTestSupport.ConfigurableWorkspaceSource
        {
            ValidateDocumentSizeHandler = (_, _, token) =>
            {
                started.TrySetResult(token);
                token.WaitHandle.WaitOne();
                token.ThrowIfCancellationRequested();
                return [];
            },
        };
        using var workspace = ParameterizationTestSupport.Create(entry, source, dialogs: dialogs);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var cell = entry.Project.Model.Structure.Cell;
        entry.Session.EditCoordinator.Apply(
            "Change model",
            (editor, project) => editor.SetCellParameters(
                project,
                cell with
                {
                    A = new LengthAngstrom(cell.A.Value + 0.05),
                    B = new LengthAngstrom(cell.B.Value + 0.05),
                    C = new LengthAngstrom(cell.C.Value + 0.05),
                }));
        await ParameterizationTestSupport.CompileAsync(workspace);
        var template = Assert.Single(entry.Project.Parameterizations);
        Assert.True(workspace.RequestSelection(template.Id.Value));
        var undo = entry.Session.Document.UndoStack.Length;
        var rebaseTask = workspace.RebaseCommand.ExecuteAsync(null);
        var rebaseToken = await started.Task;
        Assert.True(workspace.IsBusy);
        Assert.True(workspace.IsOperationBusy);
        Assert.False(rebaseTask.IsCompleted);
        workspace.CancelOperationCommand.Execute(null);
        await rebaseTask;
        Assert.True(rebaseToken.IsCancellationRequested);
        Assert.False(workspace.IsBusy);
        Assert.Equal(undo, entry.Session.Document.UndoStack.Length);
        Assert.Contains("cancelled", workspace.WorkspaceMessage ?? string.Empty, StringComparison.OrdinalIgnoreCase);

        var storage = new FakeStorageService();
        var csvEntry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var csvStarted = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var csvSource = new ParameterizationTestSupport.ConfigurableWorkspaceSource
        {
            ValidateDocumentSizeHandler = (_, _, token) =>
            {
                csvStarted.TrySetResult(token);
                token.WaitHandle.WaitOne();
                token.ThrowIfCancellationRequested();
                return [];
            },
        };
        using var csvWorkspace = ParameterizationTestSupport.Create(csvEntry, csvSource, storage: storage);
        await ParameterizationTestSupport.CompileAsync(csvWorkspace);
        var csvTemplate = Assert.Single(csvEntry.Project.Parameterizations);
        var detail = ParameterizationTestSupport.RequireDetail(csvWorkspace, csvTemplate.Id.Value);
        storage.OpenPath = "/virtual/site.csv";
        storage.Files[storage.OpenPath] = SiteEnergyCsv.Format(csvEntry.Project, csvTemplate);
        await detail.SiteEnergies.ImportCommand.ExecuteAsync(null);
        Assert.NotNull(detail.SiteEnergies.PendingImport);
        var csvUndo = csvEntry.Session.Document.UndoStack.Length;
        var applyTask = detail.SiteEnergies.ApplyImportCommand.ExecuteAsync(null);
        var csvToken = await csvStarted.Task;
        Assert.True(csvWorkspace.IsBusy);
        Assert.True(csvWorkspace.IsOperationBusy);
        Assert.False(applyTask.IsCompleted);
        csvWorkspace.CancelOperationCommand.Execute(null);
        await applyTask;
        Assert.True(csvToken.IsCancellationRequested);
        Assert.False(csvWorkspace.IsBusy);
        Assert.Equal(csvUndo, csvEntry.Session.Document.UndoStack.Length);
        Assert.Contains("cancelled", detail.SiteEnergies.StatusMessage ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AppliedValueByteLimitRemainsSeparateFromDocumentByteCap()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var template = Assert.Single(entry.Project.Parameterizations);
        var service = new ParameterizationWorkspaceService(
            ParameterizationTestSupport.Options(10_000_000));
        var compiled = service.Compile(entry.Project);
        Assert.True(compiled.IsSuccess);

        var appliedLimit = service.ValidateTemplate(
            entry.Project,
            compiled,
            template,
            new ParameterizationOptions { MaxAppliedValueBytes = 1 });
        Assert.Contains(appliedLimit, diagnostic =>
            diagnostic.Code == ParameterizationDiagnosticCodes.LimitExceeded &&
            diagnostic.Message.Contains("applied values", StringComparison.OrdinalIgnoreCase));
        Assert.Empty(service.ValidateDocumentSize(entry.Project, template.Id));

        var smallDocument = new ParameterizationWorkspaceService(
            ParameterizationTestSupport.Options(64));
        var documentLimit = smallDocument.ValidateDocumentSize(entry.Project, template.Id);
        Assert.Contains(documentLimit, diagnostic =>
            diagnostic.Code == ParameterizationDiagnosticCodes.LimitExceeded &&
            diagnostic.Message.Contains("byte limit", StringComparison.OrdinalIgnoreCase));
        var validated = smallDocument.ValidateTemplate(entry.Project, compiled, template);
        Assert.DoesNotContain(validated, diagnostic =>
            diagnostic.Message.Contains("applied values", StringComparison.OrdinalIgnoreCase));
    }
}
