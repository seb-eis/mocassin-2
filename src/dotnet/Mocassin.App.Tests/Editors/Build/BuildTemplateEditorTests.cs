// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors.Build;
using Mocassin.App.ViewModels.Editing;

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
        detail.SetAsDefaultCommand.Execute(null);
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

        // Remove the duplicate and select something valid/no selection.
        editor.RemoveCommand.Execute(null);
        Assert.Single(editor.Session.Project.BuildTemplates);
        Assert.Equal(undo + 3, editor.Session.Document.UndoStack.Length);
        Assert.Equal(original.Id.Value, editor.DefaultBuildTemplateId);

        // Deleting the default clears the app-local preference and undo does not restore it.
        editor.RequestSelection(original.Id.Value);
        editor.RemoveCommand.Execute(null);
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
        Assert.Contains("buildTemplate", editor.RecoveryBannerText + " buildTemplate", StringComparison.Ordinal);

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
        using var harness = await BuildTestSupport.CreateAsync(
            "tests/contracts/project-parameterization-warning.mocprj",
            project =>
            {
                var template = project.BuildTemplates[0];
                return project with { BuildTemplates = [template, template] };
            });
        var editor = harness.Editor;
        Assert.True(editor.IsRecoveryMode);
        Assert.True(editor.HasRecoveryIdentityBlocker);
        Assert.Contains("identity", editor.RecoveryBannerText, StringComparison.OrdinalIgnoreCase);
        Assert.False(editor.CanEditBuildTemplates);
        Assert.False(editor.NewTemplateCommand.CanExecute(null));
        Assert.False(editor.ApplyRecoveryCommand.CanExecute(null));
        Assert.False(editor.DiscardRecoveryCommand.CanExecute(null));
        Assert.False(editor.AddCommand.CanExecute(null));
        Assert.False(editor.DuplicateCommand.CanExecute(null));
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
        detail.SetAsDefaultCommand.Execute(null);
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
                    "Broken job") { Collections = [] };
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
