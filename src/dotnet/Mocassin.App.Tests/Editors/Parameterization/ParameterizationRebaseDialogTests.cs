// SPDX-License-Identifier: MIT

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Dialogs;
using Mocassin.App.ViewModels.Dialogs.Requests;
using Mocassin.App.ViewModels.Editors.Parameterization;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.Views.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Model;
using Mocassin.Core.Units;
using Mocassin.Packages.Parameterization;
using Microsoft.Extensions.DependencyInjection;

namespace Mocassin.App.Tests.Editors.Parameterization;

/// <summary>
/// Pins the rebase dialog behavior: diff categories/report, strategies, tolerance and per-item nearest selection,
/// cancel-safe closing, snapshot guard, and read-only confirmation safety.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ParameterizationRebaseDialogTests
{
    [Fact]
    public Task DialogShowsDiffCategoriesReportAndInitialCancelFocus() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var stale = await CreateStaleAsync();
                using var workspace = stale.Workspace;
                using var temp = new TempWorkspace();
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = temp.Path });
                var window = host.Services.GetRequiredService<ShellWindow>();
                window.Show();
                try
                {
                    var dialogs = host.Services.GetRequiredService<IDialogService>();
                    var request = stale.Request(
                        options => workspace.Source.Rebase(
                            workspace.Session.Project,
                            workspace.Compilation!,
                            stale.Template,
                            options),
                        canConfirm: true);
                    var pending = dialogs.ShowRebaseAsync(request);
                    HeadlessSession.Pump(window);

                    var content = window.GetVisualDescendants()
                        .OfType<ContentControl>()
                        .Single(control => control.Name == "DialogContent");
                    Assert.Equal("Rebase parameterization template", AutomationProperties.GetName(content));
                    var cancel = window.GetVisualDescendants().OfType<Button>().Single(button => button.IsCancel);
                    Assert.Same(cancel, window.FocusManager?.GetFocusedElement());
                    var dialogViewModel = Assert.IsType<RebaseDialogViewModel>(content.Content);
                    Assert.Equal(stale.Template.Name, dialogViewModel.TemplateName);
                    Assert.Equal(stale.Template.ModelSignature, dialogViewModel.OriginalSignature);
                    Assert.Equal(workspace.CompiledModelSignature, dialogViewModel.TargetSignature);
                    Assert.Equal(request.Diff.Matched.Length, dialogViewModel.UnchangedRows.Count);
                    Assert.Equal(request.Diff.Added.Length, dialogViewModel.AddedRows.Count);
                    Assert.Equal(request.Diff.Removed.Length, dialogViewModel.RemovedRows.Count);
                    Assert.Equal(request.Diff.GeometryChanges.Length, dialogViewModel.GeometryRows.Count);
                    Assert.StartsWith(
                        $"{request.Diff.Matched.Length} unchanged",
                        dialogViewModel.DiffSummary,
                        StringComparison.Ordinal);
                    Assert.Contains("Copied", dialogViewModel.ReportSummary, StringComparison.Ordinal);
                    Assert.Contains(ParameterizationDiagnosticCodes.RebaseReport, dialogViewModel.ReportSummary, StringComparison.Ordinal);
                    Assert.Equal(ParameterizationRebaseStrategy.KeepMatching, dialogViewModel.SelectedStrategy);
                    Assert.False(dialogViewModel.IsNearestStrategy);

                    window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                    Assert.Null(await pending);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public async Task EachStrategyProducesTheExpectedReportAndConfirmIsOneUndo()
    {
        var stale = await CreateStaleAsync();
        using (stale.Workspace)
        {
            foreach (var strategy in new[]
                     {
                         ParameterizationRebaseStrategy.KeepMatching,
                         ParameterizationRebaseStrategy.NearestGeometry,
                         ParameterizationRebaseStrategy.Reset,
                     })
            {
                var request = stale.Request(
                    options => stale.Workspace.Source.Rebase(
                        stale.Workspace.Session.Project,
                        stale.Workspace.Compilation!,
                        stale.Template,
                        options),
                    canConfirm: true);
                var dialog = new RebaseDialogViewModel(request);
                dialog.SelectedStrategy = strategy;
                Assert.Equal(strategy, dialog.PreviewResult!.Report.Strategy);
                if (strategy == ParameterizationRebaseStrategy.Reset)
                {
                    Assert.Equal(0, dialog.PreviewResult.Report.CopiedValues);
                    Assert.Equal(0, dialog.PreviewResult.Report.DescriptorMatches);
                    Assert.Empty(dialog.PreviewResult.Template.StablePairSets.SelectMany(static set => set.Entries));
                }
                else
                {
                    Assert.Equal(stale.Diff.Matched.Length, dialog.PreviewResult.Report.CopiedValues);
                }

                Assert.True(dialog.ApplyCommand.CanExecute(null));
            }
        }

        var confirming = await CreateStaleAsync(
            handler: request =>
            {
                var dialog = new RebaseDialogViewModel(request)
                {
                    SelectedStrategy = ParameterizationRebaseStrategy.KeepMatching,
                };
                dialog.ApplyCommand.Execute(null);
                return dialog.SelectedResult;
            });
        using var workspace = confirming.Workspace;
        var undo = confirming.Entry.Session.Document.UndoStack.Length;
        await workspace.RebaseCommand.ExecuteAsync(null);
        Assert.Equal(undo + 1, confirming.Entry.Session.Document.UndoStack.Length);
        Assert.True(workspace.IsCompiled);
        Assert.Equal(
            ParameterizationSignatureStatus.Current,
            workspace.GetSignatureStatus(workspace.FindTemplate(confirming.Template.Id)!));
    }

    [Fact]
    public void NearestToleranceAndPerItemCheckboxChangeTheReportWithoutMutation()
    {
        var removed1 = new ParameterizationValueKey(
            ParameterizationValueKind.StablePair,
            "removed-1",
            null,
            null,
            "entry-1",
            null,
            null);
        var added1 = new ParameterizationValueKey(
            ParameterizationValueKind.StablePair,
            "added-1",
            null,
            null,
            "entry-1",
            null,
            null);
        var removed2 = removed1 with { SetId = "removed-2" };
        var added2 = added1 with { SetId = "added-2" };
        var key1 = new ParameterizationDescriptorMatchKey(removed1, added1);
        var key2 = new ParameterizationDescriptorMatchKey(removed2, added2);
        var cp = Mocassin.Core.Ids.CellSiteId.Create(Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5f06"));
        var pp = Mocassin.Core.Ids.ParticleId.Create(Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5f01"));
        var template = new ParameterizationTemplate(
            Mocassin.Core.Ids.ParameterizationId.New(),
            "Dialog template",
            new string('a', 64),
            DateTimeOffset.UnixEpoch,
            siteEnergies: [new SiteEnergyValue(cp, pp, new EnergyEv(0.1))]);
        var diff = new ParameterizationDiff(
            template.ModelSignature,
            new string('b', 64),
            [new ParameterizationDiffEntry(added1, null, "added 1"), new ParameterizationDiffEntry(added2, null, "added 2")],
            [new ParameterizationDiffEntry(removed1, 0.1, "removed 1"), new ParameterizationDiffEntry(removed2, 0.2, "removed 2")],
            [],
            []);
        var previews = new List<ParameterizationRebaseOptions>();
        ParameterizationRebaseResult Preview(ParameterizationRebaseOptions options)
        {
            previews.Add(options);
            var selected = options.DescriptorMatchSelection;
            var accepted = new List<ParameterizationDescriptorMatch>
            {
                new(removed1, added1, 0.1, 100, 150),
                new(removed2, added2, 0.2, 200, 260),
            }.Where(match =>
                selected is null ||
                selected.Contains(new ParameterizationDescriptorMatchKey(match.RemovedKey, match.AddedKey))).ToArray();
            var report = new ParameterizationRebaseReport(
                options.Strategy,
                diff,
                accepted.Length,
                diff.Added.Length - accepted.Length,
                diff.Removed.Length - accepted.Length,
                0,
                accepted.Length)
            {
                DescriptorMatchDetails = [.. accepted],
            };
            return new ParameterizationRebaseResult(
                template with { ModelSignature = new string('b', 64) },
                report,
                [
                    new Diagnostic(
                        ParameterizationDiagnosticCodes.RebaseReport,
                        DiagnosticSeverity.Info,
                        $"Copied {accepted.Length} values.",
                        new ModelPath("parameterization", template.Id.Value, "modelSignature")),
                ]);
        }

        var request = new RebaseDialogRequest(
            template.Name,
            template.ModelSignature,
            new string('b', 64),
            diff,
            Preview,
            CanConfirm: true);
        var dialog = new RebaseDialogViewModel(request);
        dialog.SelectedStrategy = ParameterizationRebaseStrategy.NearestGeometry;
        Assert.Equal(2, dialog.NearestMatches.Count);
        Assert.Contains("Copied 2", dialog.ReportSummary, StringComparison.Ordinal);
        Assert.True(dialog.ApplyCommand.CanExecute(null));

        dialog.NearestMatches[0].IsSelected = false;

        Assert.Contains("Copied 1", dialog.ReportSummary, StringComparison.Ordinal);
        var lastOptions = Assert.IsType<ParameterizationRebaseOptions>(previews[^1]);
        Assert.NotNull(lastOptions.DescriptorMatchSelection);
        Assert.Equal([key2], lastOptions.DescriptorMatchSelection!.ToArray());
        Assert.True(dialog.ApplyCommand.CanExecute(null));

        dialog.ToleranceText = "-1";
        Assert.True(dialog.HasError);
        Assert.False(dialog.ApplyCommand.CanExecute(null));
        dialog.ToleranceText = "250";
        Assert.False(dialog.HasError);
        Assert.Equal(250, previews[^1].NearestDistanceToleranceFm);
        Assert.True(dialog.ApplyCommand.CanExecute(null));
        _ = key1;
    }

    [Fact]
    public void ToleranceChangeRefreshesNearestCandidatesAndSelection()
    {
        var removed1 = new ParameterizationValueKey(
            ParameterizationValueKind.StablePair,
            "removed-1",
            null,
            null,
            "entry-1",
            null,
            null);
        var added1 = new ParameterizationValueKey(
            ParameterizationValueKind.StablePair,
            "added-1",
            null,
            null,
            "entry-1",
            null,
            null);
        var removed2 = removed1 with { SetId = "removed-2" };
        var added2 = added1 with { SetId = "added-2" };
        var key2 = new ParameterizationDescriptorMatchKey(removed2, added2);
        var cp = Mocassin.Core.Ids.CellSiteId.Create(Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5f06"));
        var pp = Mocassin.Core.Ids.ParticleId.Create(Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5f01"));
        var template = new ParameterizationTemplate(
            Mocassin.Core.Ids.ParameterizationId.New(),
            "Tolerance template",
            new string('a', 64),
            DateTimeOffset.UnixEpoch,
            siteEnergies: [new SiteEnergyValue(cp, pp, new EnergyEv(0.1))]);
        var diff = new ParameterizationDiff(
            template.ModelSignature,
            new string('b', 64),
            [new ParameterizationDiffEntry(added1, null, "added 1"), new ParameterizationDiffEntry(added2, null, "added 2")],
            [new ParameterizationDiffEntry(removed1, 0.1, "removed 1"), new ParameterizationDiffEntry(removed2, 0.2, "removed 2")],
            [],
            []);
        var matches = new[]
        {
            new ParameterizationDescriptorMatch(removed1, added1, 0.1, 100, 80),
            new ParameterizationDescriptorMatch(removed2, added2, 0.2, 200, 180),
        };
        ParameterizationRebaseOptions? lastOptions = null;
        ParameterizationRebaseResult Preview(ParameterizationRebaseOptions options)
        {
            lastOptions = options;
            var selected = options.DescriptorMatchSelection;
            var candidates = matches
                .Where(match => options.Strategy == ParameterizationRebaseStrategy.NearestGeometry &&
                    match.TargetDistanceBucketFm <= options.NearestDistanceToleranceFm)
                .Where(match => selected is null ||
                    selected.Contains(new ParameterizationDescriptorMatchKey(match.RemovedKey, match.AddedKey)))
                .ToArray();
            var report = new ParameterizationRebaseReport(
                options.Strategy,
                diff,
                options.Strategy == ParameterizationRebaseStrategy.NearestGeometry ? candidates.Length : diff.Matched.Length,
                diff.Added.Length - (options.Strategy == ParameterizationRebaseStrategy.NearestGeometry ? candidates.Length : 0),
                diff.Removed.Length - (options.Strategy == ParameterizationRebaseStrategy.NearestGeometry ? candidates.Length : 0),
                0,
                candidates.Length)
            {
                DescriptorMatchDetails = [.. candidates],
            };
            return new ParameterizationRebaseResult(
                template with { ModelSignature = new string('b', 64) },
                report,
                [
                    new Diagnostic(
                        ParameterizationDiagnosticCodes.RebaseReport,
                        DiagnosticSeverity.Info,
                        $"Copied {(options.Strategy == ParameterizationRebaseStrategy.NearestGeometry ? candidates.Length : diff.Matched.Length)} values.",
                        new ModelPath("parameterization", template.Id.Value, "modelSignature")),
                ]);
        }

        var dialog = new RebaseDialogViewModel(new RebaseDialogRequest(
            template.Name,
            template.ModelSignature,
            new string('b', 64),
            diff,
            Preview,
            CanConfirm: true));
        dialog.SelectedStrategy = ParameterizationRebaseStrategy.NearestGeometry;
        Assert.Single(dialog.NearestMatches);
        Assert.True(dialog.NearestMatches[0].IsSelected);
        dialog.NearestMatches[0].IsSelected = false;
        Assert.Contains("Copied 0", dialog.ReportSummary, StringComparison.Ordinal);

        dialog.ToleranceText = "200";
        Assert.Equal(2, dialog.NearestMatches.Count);
        Assert.False(dialog.NearestMatches[0].IsSelected);
        Assert.True(dialog.NearestMatches[1].IsSelected);
        Assert.Contains("Copied 1", dialog.ReportSummary, StringComparison.Ordinal);
        Assert.NotNull(lastOptions!.DescriptorMatchSelection);
        Assert.Equal([key2], lastOptions.DescriptorMatchSelection!.ToArray());

        dialog.ToleranceText = "100";
        var only = Assert.Single(dialog.NearestMatches);
        Assert.False(only.IsSelected);
        Assert.Contains("Copied 0", dialog.ReportSummary, StringComparison.Ordinal);

        dialog.ToleranceText = "50";
        Assert.Empty(dialog.NearestMatches);
        Assert.Contains("Copied 0", dialog.ReportSummary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CancelEscapeAndCloseLeaveProjectAndUndoUntouched()
    {
        var stale = await CreateStaleAsync(handler: static _ => null);
        using var workspace = stale.Workspace;
        var undo = stale.Entry.Session.Document.UndoStack.Length;
        var before = stale.Template;
        await workspace.RebaseCommand.ExecuteAsync(null);
        Assert.Equal(undo, stale.Entry.Session.Document.UndoStack.Length);
        Assert.Equal(before, workspace.FindTemplate(stale.Template.Id));

        var request = stale.Request(
            options => workspace.Source.Rebase(
                workspace.Session.Project,
                workspace.Compilation!,
                stale.Template,
                options),
            canConfirm: true);
        var dialog = new RebaseDialogViewModel(request);
        var closed = false;
        dialog.Closed += (_, _) => closed = true;
        dialog.CancelCommand.Execute(null);
        Assert.True(closed);
        Assert.Equal(DialogResultKind.Canceled, dialog.Result!.Kind);
        Assert.Null(dialog.SelectedResult);
        Assert.Equal(undo, stale.Entry.Session.Document.UndoStack.Length);
    }

    [Fact]
    public async Task ProjectOrModelChangeDuringDialogRefusesConfirm()
    {
        ParameterizationWorkspaceEditorViewModel? workspaceRef = null;
        ParameterizationTemplate? templateRef = null;
        ProjectWorkspaceEntry? entryRef = null;
        var stale = await CreateStaleAsync(
            handler: request =>
            {
                var options = new ParameterizationRebaseOptions();
                var result = request.Preview(options);
                entryRef!.Session.EditCoordinator.Apply(
                    "Concurrent rename",
                    (editor, project) => editor.UpdateParameterizationTemplate(
                        project,
                        templateRef! with { Name = "Changed during dialog" }));
                return new RebaseDialogResult(options, result);
            });
        workspaceRef = stale.Workspace;
        templateRef = stale.Template;
        entryRef = stale.Entry;
        using var workspace = stale.Workspace;
        var undo = stale.Entry.Session.Document.UndoStack.Length;

        await workspace.RebaseCommand.ExecuteAsync(null);

        Assert.Contains("changed", workspace.WorkspaceMessage ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        var current = workspace.FindTemplate(stale.Template.Id)!;
        Assert.Equal("Changed during dialog", current.Name);
        Assert.Equal(stale.Template.ModelSignature, current.ModelSignature);
        Assert.Equal(undo + 1, stale.Entry.Session.Document.UndoStack.Length);
        Assert.True(workspace.GetSignatureStatus(current) == ParameterizationSignatureStatus.Stale);
    }

    [Fact]
    public async Task ReadOnlyDisablesConfirmAndKeepMatchingDefaultRemainsSafe()
    {
        var stale = await CreateStaleAsync(readOnly: true, handler: _ => null);
        using var workspace = stale.Workspace;
        Assert.False(workspace.RebaseCommand.CanExecute(null));
        var request = stale.Request(
            options => workspace.Source.Rebase(
                workspace.Session.Project,
                workspace.Compilation!,
                stale.Template,
                options),
            canConfirm: false);
        var dialog = new RebaseDialogViewModel(request);
        Assert.Equal(ParameterizationRebaseStrategy.KeepMatching, dialog.SelectedStrategy);
        Assert.False(dialog.CanApply);
        Assert.False(dialog.ApplyCommand.CanExecute(null));
        Assert.Equal(workspace.CompiledModelSignature, dialog.PreviewResult!.Template.ModelSignature);
        Assert.Equal(stale.Diff.Matched.Length, dialog.PreviewResult.Report.CopiedValues);
        var undo = stale.Entry.Session.Document.UndoStack.Length;
        await workspace.RebaseCommand.ExecuteAsync(null);
        Assert.Equal(undo, stale.Entry.Session.Document.UndoStack.Length);
    }

    private static async Task<StaleScenario> CreateStaleAsync(
        Func<RebaseDialogRequest, RebaseDialogResult?>? handler = null,
        bool readOnly = false,
        RecordingDialogService? dialogs = null)
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        Mocassin.App.ViewModels.Projects.ProjectSession session;
        if (readOnly)
        {
            var original = Assert.Single(entry.Project.Parameterizations);
            var staleTemplate = original with { ModelSignature = new string('0', 64) };
            session = Mocassin.App.ViewModels.Projects.ProjectSession.CreateStandalone(
                entry.Project with { Parameterizations = [staleTemplate] },
                entry.Path,
                isReadOnly: true);
        }
        else
        {
            session = entry.Session;
        }

        var workspaceEntry = new Mocassin.App.ViewModels.Projects.ProjectWorkspaceEntry(session);
        dialogs ??= new RecordingDialogService { RebaseHandler = handler };
        var workspace = ParameterizationTestSupport.Create(workspaceEntry, dialogs: dialogs);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var template = Assert.Single(session.Project.Parameterizations);
        if (!readOnly)
        {
            var cell = session.Project.Model.Structure.Cell;
            session.EditCoordinator.Apply(
                "Change cell parameters",
                (editor, project) => editor.SetCellParameters(
                    project,
                    cell with
                    {
                        A = new LengthAngstrom(cell.A.Value + 0.05),
                        B = new LengthAngstrom(cell.B.Value + 0.05),
                        C = new LengthAngstrom(cell.C.Value + 0.05),
                    }));
            await ParameterizationTestSupport.CompileAsync(workspace);
        }
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
        var diff = workspace.Source.Diff(
            session.Project,
            workspace.Compilation!,
            workspace.FindTemplate(template.Id)!);
        return new StaleScenario(
            workspaceEntry,
            workspace,
            workspace.FindTemplate(template.Id)!,
            detail,
            diff);
    }

    private sealed record StaleScenario(
        Mocassin.App.ViewModels.Projects.ProjectWorkspaceEntry Entry,
        ParameterizationWorkspaceEditorViewModel Workspace,
        ParameterizationTemplate Template,
        ParameterizationTemplateDetailViewModel Detail,
        ParameterizationDiff Diff)
    {
        public RebaseDialogRequest Request(
            Func<ParameterizationRebaseOptions, ParameterizationRebaseResult> preview,
            bool canConfirm) =>
            new(
                Template.Name,
                Template.ModelSignature,
                Workspace.CompiledModelSignature ?? string.Empty,
                Diff,
                preview,
                canConfirm);
    }

}
