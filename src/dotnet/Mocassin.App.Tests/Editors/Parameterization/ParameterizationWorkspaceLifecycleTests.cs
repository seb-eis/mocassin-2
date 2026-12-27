// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Diagnostics;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Parameterization;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Project;
using Mocassin.Packages.Parameterization;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.Tests.Editors.Parameterization;

/// <summary>
/// Pins the workspace template-list lifecycle: Add from model, Duplicate, Rename, Delete/blocked delete,
/// multi-select batch semantics, selection, and inspector facts.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ParameterizationWorkspaceLifecycleTests
{
    [Fact]
    public async Task AddFromModelCreatesHeaderOnlyTemplateSelectsItAndUndoes()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaAsync();
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        using var workspace = ParameterizationTestSupport.Create(entry, clock: clock);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        workspace.AddCommand.Execute(null);

        Assert.Equal(2, entry.Project.Parameterizations.Length);
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
        var created = workspace.SelectedTemplate;
        Assert.NotNull(created);
        Assert.Equal(clock.GetUtcNow(), created!.CreatedUtc);
        Assert.Empty(created.SiteEnergies);
        Assert.Equal(2, workspace.Table.Rows.Count);
        Assert.False(string.Equals(entry.Project.Parameterizations[0].Id, created.Id));
        Assert.NotNull(workspace.Detail);
        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Single(entry.Project.Parameterizations);
    }

    [Fact]
    public async Task AddWithBuildTemplateProjectCreatesWithoutProj010()
    {
        var entry = await ParameterizationTestSupport.LoadBuildTemplateFixtureAsync();
        using var workspace = ParameterizationTestSupport.Create(entry);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        workspace.AddCommand.Execute(null);

        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
        Assert.Equal(2, entry.Project.Parameterizations.Length);
        Assert.DoesNotContain("PROJ010", workspace.WorkspaceMessage ?? string.Empty, StringComparison.Ordinal);
        Assert.Single(entry.Project.BuildTemplates);
    }

    [Fact]
    public async Task AddRefusesInvalidModelAndCompileFailureWithoutUndoOrRejectedEdit()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaAsync();
        var site = entry.Project.Structure.Sites[0];
        var invalidProject = entry.Project with
        {
            Model = entry.Project.Model with
            {
                Structure = entry.Project.Model.Structure with
                {
                    Sites = [site with { ParticleSetId = ParticleSetId.New() }],
                },
            },
        };
        var invalid = ParameterizationTestSupport.Standalone(invalidProject);
        using (var workspace = ParameterizationTestSupport.Create(invalid))
        {
            var undoDepth = invalid.Session.Document.UndoStack.Length;
            Assert.False(workspace.AddCommand.CanExecute(null));
            workspace.AddCommand.Execute(null);
            Assert.Equal(undoDepth, invalid.Session.Document.UndoStack.Length);
            Assert.Single(invalid.Project.Parameterizations);
            Assert.True(workspace.HasStructuralProjectErrors);
        }

        var source = new ParameterizationTestSupport.ConfigurableWorkspaceSource
        {
            CreateTemplateHandler = static (project, _, _) =>
                new ParameterizationWorkspaceCreationResult(
                    null,
                    ParameterizationWorkspaceCompilation.Failed(
                    [
                        new Diagnostic(
                            ProjectDiagnosticCodes.InvalidDocument,
                            DiagnosticSeverity.Error,
                            "Injected compile failure.",
                            new ModelPath("parameterization", Guid.Empty)),
                    ]),
                    [
                        new Diagnostic(
                            ProjectDiagnosticCodes.InvalidDocument,
                            DiagnosticSeverity.Error,
                            "Injected compile failure.",
                            new ModelPath("parameterization", Guid.Empty)),
                    ]),
        };
        using var failing = ParameterizationTestSupport.Create(entry, source);
        var failingUndo = entry.Session.Document.UndoStack.Length;
        failing.AddCommand.Execute(null);
        Assert.Equal(failingUndo, entry.Session.Document.UndoStack.Length);
        Assert.Single(entry.Project.Parameterizations);
        Assert.Contains("Injected compile failure", failing.WorkspaceMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DuplicateCopiesValuesWithNewIdCreatedUtcAndUniqueName()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 2, 9, 30, 0, TimeSpan.Zero));
        using var workspace = ParameterizationTestSupport.Create(entry, clock: clock);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var original = Assert.Single(entry.Project.Parameterizations);
        Assert.True(workspace.RequestSelection(original.Id.Value));
        var undoDepth = entry.Session.Document.UndoStack.Length;

        workspace.DuplicateCommand.Execute(null);

        Assert.Equal(2, entry.Project.Parameterizations.Length);
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
        var copy = workspace.SelectedTemplate!;
        Assert.NotEqual(original.Id, copy.Id);
        Assert.Equal("Ceria parameters copy", copy.Name);
        Assert.Equal(clock.GetUtcNow(), copy.CreatedUtc);
        Assert.Equal(original.ModelSignature, copy.ModelSignature);
        Assert.Equal(original.SiteEnergies.ToArray(), copy.SiteEnergies.ToArray());
        Assert.Equal(original.StablePairSets.Length, copy.StablePairSets.Length);
        Assert.Equal(
            original.GroupSets.SelectMany(static set => set.Entries).Select(static entry => entry.Energy.Value).ToArray(),
            copy.GroupSets.SelectMany(static set => set.Entries).Select(static entry => entry.Energy.Value).ToArray());
        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Single(entry.Project.Parameterizations);
    }

    [Fact]
    public async Task RenameCommitsOneUndoRejectsEmptyAndWarnsDuplicateName()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaAsync();
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 3, 8, 15, 0, TimeSpan.Zero));
        using var workspace = ParameterizationTestSupport.Create(entry, clock: clock);
        var template = Assert.Single(entry.Project.Parameterizations);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        detail.EditNameText = "  ";
        var empty = detail.Commit();
        Assert.Equal(EditApplyOutcome.Rejected, empty.Outcome);
        Assert.True(detail.HasError);
        Assert.Equal(undoDepth, entry.Session.Document.UndoStack.Length);
        Assert.Equal(template.Name, Assert.Single(entry.Project.Parameterizations).Name);

        detail.EditNameText = "Renamed parameters";
        var renamed = detail.Commit();
        Assert.Equal(EditApplyOutcome.Applied, renamed.Outcome);
        Assert.True(renamed.HasChange);
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
        Assert.Equal("Renamed parameters", Assert.Single(entry.Project.Parameterizations).Name);
        Assert.True(workspace.TryGetSessionModified(template.Id, out var modified));
        Assert.Equal(clock.GetUtcNow(), modified);

        workspace.DuplicateCommand.Execute(null);
        var copy = workspace.SelectedTemplate!;
        var originalDetail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
        originalDetail.EditNameText = copy.Name;
        var warning = originalDetail.Commit();
        Assert.Equal(EditApplyOutcome.Applied, warning.Outcome);
        Assert.Contains("PRM010", originalDetail.WarningMessage ?? string.Empty, StringComparison.Ordinal);
        Assert.Contains(entry.Project.Parameterizations, candidate => candidate.Name == copy.Name);
    }

    [Fact]
    public async Task DeleteUnreferencedIsOneUndoAndMultiSelectBatchIsAllOrNothing()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaAsync();
        using var workspace = ParameterizationTestSupport.Create(entry);
        workspace.AddCommand.Execute(null);
        workspace.AddCommand.Execute(null);
        Assert.Equal(3, entry.Project.Parameterizations.Length);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        workspace.Table.UpdateSelection(workspace.Table.Rows.Take(2));
        workspace.RequestRemove();
        Assert.True(workspace.HasPendingRemove);
        workspace.ConfirmRemoveCommand.Execute(null);

        Assert.Single(entry.Project.Parameterizations);
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal(3, entry.Project.Parameterizations.Length);
    }

    [Fact]
    public async Task DeleteBlockedByBuildTemplateNamesItAndAgreesWithCore()
    {
        var entry = await ParameterizationTestSupport.LoadBuildTemplateFixtureAsync();
        using var workspace = ParameterizationTestSupport.Create(entry);
        var template = Assert.Single(entry.Project.Parameterizations);
        Assert.True(workspace.RequestSelection(template.Id.Value));

        Assert.False(workspace.TryRemoveSelected());

        Assert.True(workspace.HasBlockedDelete);
        Assert.Contains("Unset warning", workspace.BlockedDeleteMessage, StringComparison.Ordinal);
        Assert.Contains("26C", workspace.BlockedDeleteMessage, StringComparison.Ordinal);
        Assert.Single(entry.Project.Parameterizations);
        var core = new ProjectEditor().RemoveParameterizationTemplates(
            entry.Project,
            [template.Id]);
        Assert.False(core.IsSuccess);
        Assert.Contains(core.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public async Task SelectionInspectorAndUsageShowTemplateFacts()
    {
        var entry = await ParameterizationTestSupport.LoadBuildTemplateFixtureAsync();
        using var workspace = ParameterizationTestSupport.Create(entry);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var template = Assert.Single(entry.Project.Parameterizations);
        Assert.True(workspace.RequestSelection(template.Id.Value));

        var inspector = Assert.IsType<InspectorSummaryViewModel>(workspace.CreateInspector());

        Assert.Contains(inspector.Details, detail => detail.Contains(template.Id.Value.ToString("D"), StringComparison.Ordinal));
        Assert.Contains(inspector.Details, detail => detail.StartsWith("Signature status:", StringComparison.Ordinal));
        Assert.Contains(inspector.Details, detail => detail.Contains("Unset warning", StringComparison.Ordinal));
        Assert.Contains(inspector.Details, detail => detail.StartsWith("Template ID:", StringComparison.Ordinal));
        Assert.Single(workspace.Table.Rows);
        Assert.Equal("Current", workspace.Table.Rows[0].Cells[1].Text);
    }
}
