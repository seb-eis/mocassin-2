// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors.Build;
using Mocassin.Core.Editing;

namespace Mocassin.App.Tests.Editors.Build;

[Trait("Tier", "PR-fast")]
public sealed class BuildTemplateEditorTests
{
    [Fact]
    public async Task SmokeCreatesWorkspaceAndAddsBuildTemplate()
    {
        using var harness = await BuildTestSupport.CreateAsync(
            "tests/contracts/project-parameterization-warning.mocprj",
            project => project with { BuildTemplates = [] });
        var editor = harness.Editor;
        Assert.Equal("Build", editor.Descriptor.Title);
        Assert.False(editor.IsRecoveryMode);
        var undoBefore = editor.Session.Document.UndoStack.Length;

        editor.NewTemplateCommand.Execute(null);
        var detail = Assert.IsType<BuildTemplateDetailViewModel>(editor.Detail);
        Assert.NotNull(detail.SelectedJobTemplateOption);
        Assert.NotNull(detail.SelectedParameterizationOption);
        Assert.True(detail.CanApply, detail.JobTemplateErrorText + detail.ParameterizationErrorText + detail.OutputNameError + detail.NameError);
        detail.ApplyActionCommand.Execute(null);

        var added = Assert.Single(editor.Session.Project.BuildTemplates);
        Assert.Equal("Build template", added.Name);
        Assert.Equal("project", added.OutputName);
        Assert.Equal(undoBefore + 1, editor.Session.Document.UndoStack.Length);
        Assert.Equal(added.Id.Value, editor.DefaultBuildTemplateId);
        Assert.Equal(added.Id.Value, harness.SettingsStore.Saved!.Build.Projects.Single().DefaultBuildTemplateId);
        Assert.IsType<BuildTemplateDetailViewModel>(editor.Detail);
        Assert.False(editor.IsNewTemplateForm);
    }

    [Fact]
    public async Task DuplicateUpdateRemoveAndDefaultFollowOneUndoAndSafeStems()
    {
        using var harness = await BuildTestSupport.CreateAsync(
            "tests/contracts/project-parameterization-warning.mocprj");
        var editor = harness.Editor;
        var original = editor.Session.Project.BuildTemplates[0];
        Assert.Null(editor.DefaultBuildTemplateId);
        Assert.True(editor.RequestSelection(original.Id.Value));
        var detail = Assert.IsType<BuildTemplateDetailViewModel>(editor.Detail);
        Assert.False(detail.IsDefaultTemplate);
        Assert.True(detail.SetAsDefaultCommand.CanExecute(null));
        await detail.SetAsDefaultCommand.ExecuteAsync(null);
        Assert.Equal(original.Id.Value, editor.DefaultBuildTemplateId);
        Assert.True(detail.IsDefaultTemplate);
        Assert.False(detail.SetAsDefaultCommand.CanExecute(null));
        var undo = editor.Session.Document.UndoStack.Length;
        var undoPreference = undo;
        Assert.Equal(undoPreference, editor.Session.Document.UndoStack.Length);

        detail.Name = "Renamed build";
        detail.OutputName = "renamed";
        Assert.True(detail.HasUncommittedChanges);
        detail.ApplyActionCommand.Execute(null);
        Assert.Equal("Renamed build", editor.Session.Project.BuildTemplates[0].Name);
        Assert.Equal("renamed", editor.Session.Project.BuildTemplates[0].OutputName);
        Assert.Equal(undo + 1, editor.Session.Document.UndoStack.Length);
        Assert.False(detail.HasUncommittedChanges);

        // Same-value apply is a no-op with no new undo entry.
        detail.ApplyActionCommand.Execute(null);
        Assert.Equal(undo + 1, editor.Session.Document.UndoStack.Length);

        // Duplicate uses a unique name and -copy output stem in one undo.
        editor.DuplicateCommand.Execute(null);
        Assert.Equal(2, editor.Session.Project.BuildTemplates.Length);
        var copy = editor.Session.Project.BuildTemplates.Single(candidate => candidate.Id != original.Id);
        Assert.Equal("Renamed build copy", copy.Name);
        Assert.Equal("renamed-copy", copy.OutputName);
        Assert.Equal(undo + 2, editor.Session.Document.UndoStack.Length);
        Assert.Equal(copy.Id.Value, editor.SelectedTemplateId);

        // Invalid output name disables apply and is rejected locally.
        var copyDetail = Assert.IsType<BuildTemplateDetailViewModel>(editor.Detail);
        copyDetail.OutputName = "../bad";
        Assert.True(copyDetail.HasOutputNameError);
        Assert.Contains("PROJ020", copyDetail.OutputNameError, StringComparison.Ordinal);
        Assert.False(copyDetail.CanApply);
        copyDetail.OutputName = @"bad\name";
        Assert.True(copyDetail.HasOutputNameError);
        copyDetail.OutputName = "renamed-copy";
        Assert.True(copyDetail.CanApply);

        // Remove uses the shared pending-removal card and commits one undo on confirmation.
        editor.RemoveCommand.Execute(null);
        Assert.True(editor.HasPendingRemove);
        Assert.Equal(2, editor.Session.Project.BuildTemplates.Length);
        editor.ConfirmRemoveCommand.Execute(null);
        Assert.Single(editor.Session.Project.BuildTemplates);
        Assert.Equal(undo + 3, editor.Session.Document.UndoStack.Length);
        Assert.Equal(original.Id.Value, editor.DefaultBuildTemplateId);

        // Deleting the default clears the app-local preference and undo does not restore it.
        editor.RequestSelection(original.Id.Value);
        editor.RemoveCommand.Execute(null);
        Assert.True(editor.HasPendingRemove);
        editor.ConfirmRemoveCommand.Execute(null);
        Assert.Empty(editor.Session.Project.BuildTemplates);
        Assert.Null(editor.DefaultBuildTemplateId);
        Assert.Null(harness.SettingsStore.Saved!.Build.Projects.SingleOrDefault()?.DefaultBuildTemplateId);
        Assert.True(editor.Session.EditCoordinator.Undo());
        Assert.Single(editor.Session.Project.BuildTemplates);
        Assert.Null(editor.DefaultBuildTemplateId);
    }

    [Fact]
    public async Task MissingReferencesShowInlineErrorsAndPickerRepairStagesRecovery()
    {
        using var harness = await BuildTestSupport.CreateAsync(
            "tests/contracts/project-parameterization-warning.mocprj",
            project =>
            {
                var template = project.BuildTemplates[0];
                return project with
                {
                    BuildTemplates =
                    [
                        template with
                        {
                            JobTemplateId = Mocassin.Core.Ids.JobTemplateId.Create(Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4dffff")),
                        },
                    ],
                };
            });
        var editor = harness.Editor;
        Assert.True(editor.IsRecoveryMode);
        var invalid = editor.Session.Project.BuildTemplates[0];
        Assert.True(editor.RequestSelection(invalid.Id.Value));
        var detail = Assert.IsType<BuildTemplateDetailViewModel>(editor.Detail);
        Assert.True(detail.HasJobTemplateError);
        Assert.Contains("PROJ010", detail.JobTemplateErrorText, StringComparison.Ordinal);
        Assert.False(detail.CanApply);
        Assert.Contains("invalid build templates", editor.RecoveryBannerText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(invalid.Name, editor.RecoveryBannerText, StringComparison.Ordinal);
        Assert.DoesNotContain("Unrelated errors", editor.RecoveryBannerText, StringComparison.Ordinal);

        var validJob = detail.JobTemplateOptions.Single(option => !option.IsMissing);
        detail.SelectedJobTemplateOption = validJob;
        Assert.False(detail.HasJobTemplateError);
        Assert.True(detail.CanApply);
        detail.ApplyActionCommand.Execute(null);

        Assert.Equal(validJob.Id, editor.FindCurrentTemplate(invalid.Id.Value)!.JobTemplateId.Value);
        Assert.True(editor.RecoverySessionHasChanges);
        await editor.ApplyRecoveryCommand.ExecuteAsync(null);
        Assert.False(editor.IsRecoveryMode);
        Assert.Equal(validJob.Id, editor.Session.Project.BuildTemplates[0].JobTemplateId.Value);
    }

    [Fact]
    public async Task RecoveryBatchRemoveAllInvalidBuildTemplatesInOneUndo()
    {
        using var harness = await BuildTestSupport.CreateAsync(
            "tests/contracts/project-parameterization-warning.mocprj",
            project => project with
            {
                BuildTemplates = [project.BuildTemplates[0] with { Name = " ", OutputName = "../bad" }],
            });
        var editor = harness.Editor;
        Assert.True(editor.IsRecoveryMode);
        var undo = editor.Session.Document.UndoStack.Length;
        Assert.True(editor.StageRemoveInvalidCommand.CanExecute(null));
        editor.StageRemoveInvalidCommand.Execute(null);
        await editor.ApplyRecoveryCommand.ExecuteAsync(null);
        Assert.False(editor.IsRecoveryMode);
        Assert.Empty(editor.Session.Project.BuildTemplates);
        Assert.Equal(undo + 1, editor.Session.Document.UndoStack.Length);
    }

    [Fact]
    public async Task BuildTemplateIdentityDuplicateOrNullElementShowsBlockedBannerNotAutoRepair()
    {
        using (var duplicateHarness = await BuildTestSupport.CreateAsync(
            "tests/contracts/project-parameterization-warning.mocprj",
            project =>
            {
                var template = project.BuildTemplates[0];
                return project with { BuildTemplates = [template, template] };
            }))
        {
            var editor = duplicateHarness.Editor;
            Assert.True(editor.IsRecoveryMode);
            Assert.True(editor.HasRecoveryIdentityBlocker);
            Assert.Contains("duplicate", editor.RecoveryBannerText, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("identity", editor.RecoveryBannerText, StringComparison.OrdinalIgnoreCase);
            Assert.False(editor.CanEditBuildTemplates);
            Assert.False(editor.NewTemplateCommand.CanExecute(null));
            Assert.False(editor.ApplyRecoveryCommand.CanExecute(null));
            Assert.False(editor.DiscardRecoveryCommand.CanExecute(null));
            Assert.False(editor.AddCommand.CanExecute(null));
            Assert.False(editor.DuplicateCommand.CanExecute(null));
        }

        using var nullHarness = await BuildTestSupport.CreateAsync(
            "tests/contracts/project-parameterization-warning.mocprj",
            project =>
            {
                var template = project.BuildTemplates[0];
                return project with { BuildTemplates = [template, null!] };
            });
        var nullEditor = nullHarness.Editor;
        Assert.True(nullEditor.IsRecoveryMode);
        Assert.True(nullEditor.HasRecoveryIdentityBlocker);
        Assert.Contains("null", nullEditor.RecoveryBannerText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("identity", nullEditor.RecoveryBannerText, StringComparison.OrdinalIgnoreCase);
        Assert.False(nullEditor.CanEditBuildTemplates);
        Assert.False(nullEditor.NewTemplateCommand.CanExecute(null));
        Assert.False(nullEditor.AddCommand.CanExecute(null));
        Assert.False(nullEditor.DuplicateCommand.CanExecute(null));
        Assert.False(nullEditor.ApplyRecoveryCommand.CanExecute(null));
        Assert.False(nullEditor.DiscardRecoveryCommand.CanExecute(null));
        Assert.False(nullEditor.StageRemoveInvalidCommand.CanExecute(null));
    }

    [Fact]
    public async Task RecoveryStagesMixedUpdateAndRemovalInOneUndo()
    {
        using var harness = await BuildTestSupport.CreateAsync(
            "tests/contracts/project-parameterization-warning.mocprj",
            project =>
            {
                var template = project.BuildTemplates[0];
                return project with
                {
                    BuildTemplates =
                    [
                        template with { Name = " ", OutputName = "keep" },
                        template with
                        {
                            Id = Mocassin.Core.Ids.BuildTemplateId.New(),
                            Name = "Drop invalid",
                            JobTemplateId = Mocassin.Core.Ids.JobTemplateId.Create(Guid.NewGuid()),
                            OutputName = "drop",
                        },
                    ],
                };
            });
        var editor = harness.Editor;
        Assert.True(editor.IsRecoveryMode);
        var keep = editor.Session.Project.BuildTemplates[0];
        var drop = editor.Session.Project.BuildTemplates[1];
        var undo = editor.Session.Document.UndoStack.Length;

        Assert.True(editor.RequestSelection(keep.Id.Value));
        var detail = Assert.IsType<BuildTemplateDetailViewModel>(editor.Detail);
        detail.EditNameText = "Repaired keep";
        Assert.True(detail.CanApply);
        detail.ApplyActionCommand.Execute(null);
        Assert.Equal("Repaired keep", editor.FindCurrentTemplate(keep.Id.Value)!.Name);
        Assert.True(editor.RecoverySessionHasChanges);

        Assert.True(editor.RequestSelection(drop.Id.Value));
        editor.RequestRemove();
        Assert.True(editor.HasPendingRemove);
        editor.ConfirmRemoveCommand.Execute(null);
        Assert.Null(editor.FindCurrentTemplate(drop.Id.Value));
        Assert.True(editor.RecoverySessionHasChanges);

        await editor.ApplyRecoveryCommand.ExecuteAsync(null);
        Assert.False(editor.IsRecoveryMode);
        var final = Assert.Single(editor.Session.Project.BuildTemplates);
        Assert.Equal(keep.Id, final.Id);
        Assert.Equal("Repaired keep", final.Name);
        Assert.Equal(undo + 1, editor.Session.Document.UndoStack.Length);

        Assert.True(editor.Session.EditCoordinator.Undo());
        Assert.True(editor.IsRecoveryMode);
        Assert.Equal(2, editor.Session.Project.BuildTemplates.Length);
    }

    [Fact]
    public async Task RecoveryRejectsResidualInvalidTemplateWithDiagnosticsAndNoChange()
    {
        using var harness = await BuildTestSupport.CreateAsync(
            "tests/contracts/project-parameterization-warning.mocprj",
            project =>
            {
                var template = project.BuildTemplates[0];
                return project with
                {
                    BuildTemplates =
                    [
                        template with { Name = " ", OutputName = "first" },
                        template with
                        {
                            Id = Mocassin.Core.Ids.BuildTemplateId.New(),
                            Name = " ",
                            OutputName = "second",
                        },
                    ],
                };
            });
        var editor = harness.Editor;
        Assert.True(editor.IsRecoveryMode);
        var first = editor.Session.Project.BuildTemplates[0];
        var second = editor.Session.Project.BuildTemplates[1];
        var undo = editor.Session.Document.UndoStack.Length;
        Assert.True(editor.RequestSelection(first.Id.Value));
        var detail = Assert.IsType<BuildTemplateDetailViewModel>(editor.Detail);
        detail.EditNameText = "Repaired first";
        detail.ApplyActionCommand.Execute(null);
        Assert.True(editor.RecoverySessionHasChanges);

        await editor.ApplyRecoveryCommand.ExecuteAsync(null);

        Assert.True(editor.IsRecoveryMode);
        Assert.True(editor.HasRecoveryError);
        Assert.Contains("PROJ020", editor.RecoveryError, StringComparison.Ordinal);
        Assert.Contains("buildTemplate", editor.RecoveryError, StringComparison.Ordinal);
        Assert.Equal(undo, editor.Session.Document.UndoStack.Length);
        Assert.Equal(" ", editor.Session.Project.BuildTemplates[0].Name);
        Assert.Equal(" ", editor.Session.Project.BuildTemplates[1].Name);
        Assert.True(editor.RecoverySessionHasChanges);

        Assert.True(editor.RequestSelection(second.Id.Value));
        var secondDetail = Assert.IsType<BuildTemplateDetailViewModel>(editor.Detail);
        secondDetail.EditNameText = "Repaired second";
        secondDetail.ApplyActionCommand.Execute(null);
        await editor.ApplyRecoveryCommand.ExecuteAsync(null);
        Assert.False(editor.IsRecoveryMode);
        Assert.Equal("Repaired first", editor.Session.Project.BuildTemplates[0].Name);
        Assert.Equal("Repaired second", editor.Session.Project.BuildTemplates[1].Name);
        Assert.Equal(undo + 1, editor.Session.Document.UndoStack.Length);
    }

    [Fact]
    public async Task SignatureStatusTracksCompileModelCompileAndModelChangeInvalidation()
    {
        using var harness = await BuildTestSupport.CreateAsync("tests/contracts/project-parameterization-warning.mocprj");
        var editor = harness.Editor;
        var template = editor.Session.Project.BuildTemplates[0];
        Assert.True(editor.RequestSelection(template.Id.Value));
        var detail = Assert.IsType<BuildTemplateDetailViewModel>(editor.Detail);
        Assert.False(editor.IsCompiled);
        Assert.Equal("Unknown", detail.SignatureStatusText);

        await editor.CompileCommand.ExecuteAsync(null);
        Assert.True(editor.IsCompiled);
        Assert.StartsWith("Compiled", editor.CompileStatusText, StringComparison.Ordinal);
        Assert.NotEqual("Unknown", detail.SignatureStatusText);
        Assert.NotEqual("—", detail.CompiledSignatureText);

        editor.Coordinator.Apply(
            "Rename structure",
            (core, project) => core.SetStructureName(project, "Changed structure"));
        Assert.False(editor.IsCompiled);
        Assert.True(editor.ModelChangedBannerVisible);
        Assert.Equal("The model changed — compile to check signatures.", editor.ModelChangedBannerText);
        Assert.Equal("Unknown", detail.SignatureStatusText);

        await editor.CompileCommand.ExecuteAsync(null);
        Assert.True(editor.IsCompiled);
        Assert.False(editor.ModelChangedBannerVisible);
    }

    [Fact]
    public async Task CompileModelRunsOffThreadCancelsAndReportsFailureWithoutMutation()
    {
        using var harness = await BuildTestSupport.CreateAsync("tests/contracts/project-parameterization-warning.mocprj");
        var hash = Mocassin.Core.Project.ProjectHasher.ComputeDocument(harness.Editor.Session.Project);
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancelling = BuildTestSupport.CreateHarness(
            harness,
            new CancellingCompileSource(harness.Source, started));
        var task = cancelling.Editor.CompileCommand.ExecuteAsync(null);
        await started.Task;
        Assert.True(cancelling.Editor.IsCompiling);
        Assert.True(cancelling.Editor.CancelCompileCommand.CanExecute(null));
        cancelling.Editor.CancelCompileCommand.Execute(null);
        await task;
        Assert.False(cancelling.Editor.IsCompiling);
        Assert.Null(cancelling.Editor.Compilation);
        Assert.Equal("Cancelled.", cancelling.Editor.CompileStatusText);
        Assert.Equal(hash, Mocassin.Core.Project.ProjectHasher.ComputeDocument(cancelling.Editor.Session.Project));
    }

    [Fact]
    public async Task ReadOnlyDisablesTemplateEditsButAllowsCompilePreflightBuildDeployAndSetDefault()
    {
        using var harness = await BuildTestSupport.CreateAsync(
            "tests/contracts/project-parameterization-warning.mocprj",
            isReadOnly: true);
        var editor = harness.Editor;
        var template = editor.Session.Project.BuildTemplates[0];
        Assert.True(editor.RequestSelection(template.Id.Value));
        var detail = Assert.IsType<BuildTemplateDetailViewModel>(editor.Detail);
        Assert.True(editor.IsReadOnly);
        Assert.False(detail.CanApply);
        Assert.False(detail.CanEditForm);
        Assert.True(detail.SetAsDefaultCommand.CanExecute(null));
        await detail.SetAsDefaultCommand.ExecuteAsync(null);
        Assert.Equal(template.Id.Value, editor.DefaultBuildTemplateId);

        await editor.CompileCommand.ExecuteAsync(null);
        Assert.True(editor.IsCompiled);
        editor.OutputPath = harness.Temp.Combine("out.msl");
        await BuildTestSupport.RefreshPreflightAsync(harness);
        Assert.NotNull(editor.Preflight.Result);
        await editor.BuildAsync();
        Assert.Equal("Succeeded", editor.Result.OutcomeText);
        Assert.Empty(editor.Session.Document.UndoStack);
        Assert.False(editor.Session.Document.IsDirty);
        var destination = harness.Temp.Combine("deploy");
        Directory.CreateDirectory(destination);
        editor.Deploy.DestinationDirectory = destination;
        await editor.Deploy.DeployCommand.ExecuteAsync(null);
        Assert.NotNull(editor.Deploy.DeployResult);
    }

    [Fact]
    public async Task SelectionAndRecoveryUnrelatedStructuralErrorBlocksRecoveryAndNamesOwningDomain()
    {
        using var harness = await BuildTestSupport.CreateAsync(
            "tests/contracts/project-parameterization-warning.mocprj",
            project =>
            {
                var invalidJob = new Mocassin.Core.Model.Jobs.JobTemplate(
                    Mocassin.Core.Ids.JobTemplateId.New(),
                    "Broken job")
                { Collections = [] };
                return project with
                {
                    JobTemplates = [.. project.JobTemplates, invalidJob],
                    BuildTemplates =
                    [
                        project.BuildTemplates[0] with
                        {
                            JobTemplateId = Mocassin.Core.Ids.JobTemplateId.Create(Guid.NewGuid()),
                        },
                    ],
                };
            });
        var editor = harness.Editor;
        Assert.True(editor.IsRecoveryMode);
        Assert.Contains("jobTemplate", editor.RecoveryBannerText, StringComparison.Ordinal);
        Assert.True(editor.RequestSelection(editor.Session.Project.BuildTemplates[0].Id.Value));
        var detail = Assert.IsType<BuildTemplateDetailViewModel>(editor.Detail);
        detail.SelectedJobTemplateOption = detail.JobTemplateOptions.First(option => !option.IsMissing);
        Assert.True(detail.CanApply);
        detail.ApplyActionCommand.Execute(null);
        var undo = editor.Session.Document.UndoStack.Length;
        await editor.ApplyRecoveryCommand.ExecuteAsync(null);
        Assert.True(editor.IsRecoveryMode);
        Assert.True(editor.HasRecoveryError);
        Assert.Contains("JOB", editor.RecoveryError, StringComparison.Ordinal);
        Assert.Equal(undo, editor.Session.Document.UndoStack.Length);
    }

    [Fact]
    public async Task AddRequiresJobTemplateAndParameterizationAndDisablesApplyWithExplanations()
    {
        using var noParameterization = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var emptyEditor = noParameterization.Editor;
        emptyEditor.NewTemplateCommand.Execute(null);
        var emptyForm = Assert.IsType<BuildTemplateDetailViewModel>(emptyEditor.Detail);
        Assert.True(emptyForm.HasNoParameterizations);
        Assert.Contains("No parameterization templates", emptyForm.ParameterizationEmptyNote, StringComparison.Ordinal);
        Assert.False(emptyForm.CanApply);
        Assert.False(emptyForm.ApplyActionCommand.CanExecute(null));
        Assert.True(emptyForm.HasParameterizationError);
        Assert.Contains("PROJ010", emptyForm.ParameterizationErrorText, StringComparison.Ordinal);

        using var ambiguous = await BuildTestSupport.CreateAsync(
            "tests/contracts/project-parameterization-warning.mocprj",
            project =>
            {
                var first = project.Parameterizations[0];
                return project with
                {
                    Parameterizations = [first, first with { Id = Mocassin.Core.Ids.ParameterizationId.New(), Name = "Second" }],
                };
            });
        var editor = ambiguous.Editor;
        editor.NewTemplateCommand.Execute(null);
        var form = Assert.IsType<BuildTemplateDetailViewModel>(editor.Detail);
        Assert.Null(form.SelectedParameterizationId);
        Assert.False(form.CanApply);
        form.SelectedParameterizationOption = form.ParameterizationOptions.First();
        Assert.True(form.CanApply, form.ParameterizationErrorText);
    }

    [Fact]
    public async Task ListColumnsAddDefaultMarkerAndSelectionSurviveUndoRedoAndRefresh()
    {
        using var harness = await BuildTestSupport.CreateAsync("tests/contracts/project-parameterization-warning.mocprj");
        var editor = harness.Editor;
        var template = editor.Session.Project.BuildTemplates[0];
        Assert.Equal(
            ["Name", "Default", "Job template", "Parameterization", "Output name", "Signature", "Status"],
            BuildWorkspaceEditorViewModel.Columns.Select(static column => column.Header).ToArray());
        Assert.True(editor.RequestSelection(template.Id.Value));
        var detail = Assert.IsType<BuildTemplateDetailViewModel>(editor.Detail);
        Assert.Equal(template.Name, detail.EditNameText);
        Assert.Equal("unset", detail.EditOutputNameText);
        Assert.False(detail.IsDefaultTemplate);
        var undo = editor.Session.Document.UndoStack.Length;
        var dirty = editor.Session.IsDirty;
        await detail.SetAsDefaultCommand.ExecuteAsync(null);
        Assert.True(detail.IsDefaultTemplate);
        Assert.Equal(undo, editor.Session.Document.UndoStack.Length);
        Assert.Equal(dirty, editor.Session.IsDirty);
        Assert.Equal(template.Id.Value, harness.SettingsStore.Saved!.Build.Projects.Single().DefaultBuildTemplateId);

        detail.EditNameText = "List flow rename";
        detail.ApplyActionCommand.Execute(null);
        Assert.Equal(undo + 1, editor.Session.Document.UndoStack.Length);
        Assert.True(editor.Session.EditCoordinator.Undo());
        Assert.Equal(undo, editor.Session.Document.UndoStack.Length);
        Assert.Equal(template.Id.Value, editor.SelectedTemplateId);
        Assert.Equal(template.Name, Assert.IsType<BuildTemplateDetailViewModel>(editor.Detail).EditNameText);
        Assert.True(editor.Session.EditCoordinator.Redo());
        Assert.Equal("List flow rename", Assert.IsType<BuildTemplateDetailViewModel>(editor.Detail).EditNameText);
        Assert.Equal(template.Id.Value, editor.SelectedTemplateId);
    }

    [Fact]
    public async Task ForeignEditReloadsUnmodifiedFormConflictsDirtyFormAndRemovedTemplateReleasesDetail()
    {
        using var harness = await BuildTestSupport.CreateAsync("tests/contracts/project-parameterization-warning.mocprj");
        var editor = harness.Editor;
        var template = editor.Session.Project.BuildTemplates[0];
        Assert.True(editor.RequestSelection(template.Id.Value));
        var detail = Assert.IsType<BuildTemplateDetailViewModel>(editor.Detail);
        editor.Coordinator.Apply(
            "Foreign rename",
            (core, project) => core.UpdateBuildTemplate(project, template with { Name = "Foreign name" }));
        Assert.False(detail.HasConflict);
        Assert.Equal("Foreign name", detail.EditNameText);

        detail.EditNameText = "Local staged name";
        editor.Coordinator.Apply(
            "Second foreign rename",
            (core, project) => core.UpdateBuildTemplate(project, template with { Name = "Second foreign name" }));
        Assert.True(detail.HasConflict);
        Assert.Equal("Local staged name", detail.EditNameText);
        detail.RevertActionCommand.Execute(null);
        Assert.False(detail.HasConflict);
        Assert.Equal("Second foreign name", detail.EditNameText);

        editor.Coordinator.Apply(
            "Foreign remove",
            (core, project) => core.RemoveBuildTemplate(project, template.Id));
        Assert.True(editor.IsEmpty);
        Assert.Null(editor.Detail);
        Assert.True(editor.IsNoSelectionVisible);
        Assert.True(editor.IsEmpty);
    }

    [Fact]
    public async Task ReplacedProjectRebuildsListPreservingValidSelectionOnlyAndClearsStaleState()
    {
        using var harness = await BuildTestSupport.CreateAsync("tests/contracts/project-parameterization-warning.mocprj");
        var editor = harness.Editor;
        var template = editor.Session.Project.BuildTemplates[0];
        Assert.True(editor.RequestSelection(template.Id.Value));
        await editor.CompileCommand.ExecuteAsync(null);
        await BuildTestSupport.RefreshPreflightAsync(harness);
        Assert.True(editor.IsCompiled);
        Assert.NotNull(editor.Preflight.Result);

        var sameId = editor.Session.Project with
        {
            BuildTemplates = [template with { Name = "Replaced template" }],
        };
        var document = new ProjectDocument(sameId);
        editor.Session.Document = document;
        editor.Session.EditCoordinator.ReplaceDocument(document, canEdit: true);
        Assert.False(editor.IsCompiled);
        Assert.Null(editor.Preflight.Result);
        Assert.Equal(template.Id.Value, editor.SelectedTemplateId);
        Assert.Equal("Replaced template", Assert.IsType<BuildTemplateDetailViewModel>(editor.Detail).EditNameText);

        var different = editor.Session.Project with
        {
            BuildTemplates = [template with { Id = Mocassin.Core.Ids.BuildTemplateId.New(), Name = "Different id" }],
        };
        var differentDocument = new ProjectDocument(different);
        editor.Session.Document = differentDocument;
        editor.Session.EditCoordinator.ReplaceDocument(differentDocument, canEdit: true);
        Assert.Single(editor.Session.Project.BuildTemplates);
        Assert.Equal("Different id", Assert.Single(editor.Session.Project.BuildTemplates).Name);
    }

    [Fact]
    public async Task RecoveryModeDisablesAddDuplicateDuplicateAndDiscardsOverlayOnForeignEdit()
    {
        using var harness = await BuildTestSupport.CreateAsync(
            "tests/contracts/project-parameterization-warning.mocprj",
            project => project with
            {
                BuildTemplates = [project.BuildTemplates[0] with { Name = " " }],
            });
        var editor = harness.Editor;
        var invalid = editor.Session.Project.BuildTemplates[0];
        Assert.True(editor.IsRecoveryMode);
        Assert.False(editor.NewTemplateCommand.CanExecute(null));
        Assert.False(editor.AddCommand.CanExecute(null));
        Assert.False(editor.DuplicateCommand.CanExecute(null));
        Assert.True(editor.RequestSelection(invalid.Id.Value));
        var detail = Assert.IsType<BuildTemplateDetailViewModel>(editor.Detail);
        detail.EditNameText = "Repaired name";
        detail.ApplyActionCommand.Execute(null);
        Assert.True(editor.RecoverySessionHasChanges);

        var replacement = editor.Session.Project with
        {
            BuildTemplates = [invalid with { Name = " " }],
        };
        var replacementDocument = new ProjectDocument(replacement);
        editor.Session.Document = replacementDocument;
        editor.Session.EditCoordinator.ReplaceDocument(replacementDocument, canEdit: true);
        Assert.False(editor.RecoverySessionHasChanges);
        Assert.True(editor.IsRecoveryMode);
        Assert.True(editor.RecoveryBannerVisible);
        Assert.Equal(" ", editor.Session.Project.BuildTemplates[0].Name);
    }

    [Fact]
    public async Task RecoveryUndoRestoresLoadedInvalidStateAndReentersRecovery()
    {
        using var harness = await BuildTestSupport.CreateAsync(
            "tests/contracts/project-parameterization-warning.mocprj",
            project => project with
            {
                BuildTemplates = [project.BuildTemplates[0] with { Name = " ", OutputName = "../bad" }],
            });
        var editor = harness.Editor;
        Assert.True(editor.IsRecoveryMode);
        Assert.False(editor.NewTemplateCommand.CanExecute(null));
        editor.StageRemoveInvalidCommand.Execute(null);
        await editor.ApplyRecoveryCommand.ExecuteAsync(null);
        Assert.False(editor.IsRecoveryMode);
        Assert.Empty(editor.Session.Project.BuildTemplates);
        Assert.Single(editor.Session.Document.UndoStack);

        Assert.True(editor.Session.EditCoordinator.Undo());
        Assert.True(editor.IsRecoveryMode);
        Assert.True(editor.RecoveryBannerVisible);
        Assert.Single(editor.Session.Project.BuildTemplates);
        Assert.Equal(" ", editor.Session.Project.BuildTemplates[0].Name);
        Assert.False(editor.NewTemplateCommand.CanExecute(null));
    }
}

internal sealed class CancellingCompileSource : Mocassin.App.ViewModels.Editors.Build.IBuildWorkspaceSource
{
    private readonly Mocassin.App.ViewModels.Editors.Build.IBuildWorkspaceSource inner;
    private readonly TaskCompletionSource<bool> started;

    public CancellingCompileSource(Mocassin.App.ViewModels.Editors.Build.IBuildWorkspaceSource inner, TaskCompletionSource<bool> started)
    {
        this.inner = inner;
        this.started = started;
    }

    public IAsyncEnumerable<Mocassin.Packages.Build.BuildEvent> BuildAsync(Mocassin.Core.Project.Project project, Mocassin.Packages.Build.BuildRequest request, CancellationToken cancellationToken = default) => inner.BuildAsync(project, request, cancellationToken);
    public Mocassin.Packages.Jobs.Preview.LatticePreviewCompilation CompileModel(Mocassin.Core.Project.Project project, CancellationToken cancellationToken = default)
    {
        started.TrySetResult(true);
        Task.Delay(Timeout.Infinite, cancellationToken).GetAwaiter().GetResult();
        return inner.CompileModel(project, cancellationToken);
    }
    public long EstimatePackageBytes(Mocassin.Packages.Build.BuildPreview preview) => inner.EstimatePackageBytes(preview);
    public Mocassin.Packages.Build.BuildTargetCheckResult CheckTarget(Mocassin.Core.Project.Project project, Mocassin.Packages.Build.BuildRequest request, Mocassin.Core.Model.BuildTemplate? buildTemplate, bool overwrite) => inner.CheckTarget(project, request, buildTemplate, overwrite);
    public Task<Mocassin.Results.Packages.PackageInspection> InspectAsync(string path, CancellationToken cancellationToken = default) => inner.InspectAsync(path, cancellationToken);
    public Task<Mocassin.Results.Packages.PackageVerificationReport> VerifyAsync(string path, CancellationToken cancellationToken = default) => inner.VerifyAsync(path, cancellationToken);
    public Task<Mocassin.Results.Packages.PackageJobPage> ReadJobsAsync(string path, int offset, int count, CancellationToken cancellationToken = default) => inner.ReadJobsAsync(path, offset, count, cancellationToken);
    public Mocassin.Packages.Build.Deploy.PackageDeployValidationResult ValidateDeploy(Mocassin.Packages.Build.Deploy.PackageDeployRequest request) => inner.ValidateDeploy(request);
    public Task<Mocassin.Packages.Build.Deploy.PackageDeployResult> DeployAsync(Mocassin.Packages.Build.Deploy.PackageDeployRequest request, CancellationToken cancellationToken = default) => inner.DeployAsync(request, cancellationToken);
    public Task<Mocassin.Packages.Build.Deploy.HpcScriptResult> WriteHpcScriptsAsync(Mocassin.Packages.Build.Deploy.HpcScriptRequest request, CancellationToken cancellationToken = default) => inner.WriteHpcScriptsAsync(request, cancellationToken);
}
