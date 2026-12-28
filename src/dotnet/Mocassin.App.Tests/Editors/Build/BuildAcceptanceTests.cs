// SPDX-License-Identifier: MIT

using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.Files;
using Mocassin.App.Tests.Editors.JobTemplates;
using Mocassin.App.Tests.Editors.Simulations;
using Mocassin.App.ViewModels.Diagnostics;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Settings.Build;
using Mocassin.App.ViewModels.Documents;
using Mocassin.App.ViewModels.Editors.Build;
using Mocassin.App.ViewModels.Editors.Build.Execution;
using Mocassin.App.ViewModels.Editors.JobTemplates;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Project;
using Mocassin.Packages.Build;
using Mocassin.Packages.Build.Deploy;
using Mocassin.Packages.Jobs.Preview;
using Mocassin.Results.Packages;
using Mocassin.App.ViewModels.Editors.Build.Preflight;

namespace Mocassin.App.Tests.Editors.Build;

[Trait("Tier", "PR-fast")]
public sealed class BuildAcceptanceTests
{
    [Fact]
    public async Task CeriaBuildTemplateCreateCompilePreflightBuildInspectVerifyDeployAndHistoryFlow()
    {
        using var harness = await BuildTestSupport.CreateAsync(
            "tests/contracts/project-parameterization-warning.mocprj",
            project => project with { BuildTemplates = [] });
        var editor = harness.Editor;

        editor.NewTemplateCommand.Execute(null);
        var form = Assert.IsType<BuildTemplateDetailViewModel>(editor.Detail);
        Assert.Equal("Build template", form.EditNameText);
        Assert.Equal("project", form.EditOutputNameText);
        form.EditNameText = "Ceria acceptance build";
        form.EditOutputNameText = "ceria-acceptance";
        Assert.True(form.CanApply, form.NameError + form.OutputNameError + form.JobTemplateErrorText + form.ParameterizationErrorText);
        form.ApplyActionCommand.Execute(null);
        var created = Assert.Single(editor.Session.Project.BuildTemplates);
        Assert.Equal("Ceria acceptance build", created.Name);
        Assert.Equal("ceria-acceptance", created.OutputName);
        Assert.Single(editor.Session.Document.UndoStack);
        var projectHash = ProjectHasher.ComputeDocument(editor.Session.Project);

        await editor.CompileCommand.ExecuteAsync(null);
        Assert.True(editor.IsCompiled);
        Assert.True(editor.RequestSelection(created.Id.Value));
        var detail = Assert.IsType<BuildTemplateDetailViewModel>(editor.Detail);
        Assert.Equal("Current", detail.SignatureStatusText);

        var output = harness.Temp.Combine("ceria-acceptance.msl");
        editor.OutputPath = output;
        await BuildTestSupport.RefreshPreflightAsync(harness);
        Assert.NotNull(editor.Preflight.Result);
        Assert.Equal("ceria-acceptance.msl", Path.GetFileName(editor.EffectiveTargetPathText));
        Assert.Equal(BuildPreflightViewModel.AdvisoryEstimateLabel, editor.Preflight.EstimateLabel);
        Assert.NotNull(editor.Preflight.EstimatedPackageBytes);

        await editor.BuildAsync();
        Assert.Equal("Succeeded", editor.Result.OutcomeText);
        Assert.NotNull(editor.Result.BuildResult);
        Assert.NotNull(editor.Result.Verification);
        Assert.True(editor.Result.Verification!.IsValid);
        Assert.True(File.Exists(output));
        Assert.All(editor.Run.Stages, static stage => Assert.Equal(BuildStageStatus.Completed, stage.Status));
        Assert.Equal(projectHash, ProjectHasher.ComputeDocument(editor.Session.Project));
        Assert.Single(editor.Session.Document.UndoStack);

        await editor.Result.InspectCommand.ExecuteAsync(null);
        Assert.NotNull(editor.Result.Inspection);
        Assert.Equal(editor.Result.BuildResult.Package!.JobCount, editor.Result.Inspection!.JobCount);
        await editor.Result.VerifyCommand.ExecuteAsync(null);
        Assert.True(editor.Result.Verification!.IsValid);
        Assert.NotEmpty(editor.Result.Verification.Checks);

        var destination = harness.Temp.Combine("deploy");
        Directory.CreateDirectory(destination);
        editor.Deploy.DestinationDirectory = destination;
        editor.Deploy.FileName = "ceria-acceptance.msl";
        editor.Deploy.WriteSlurmScript = true;
        editor.Deploy.PrepareJobsDirectory = true;
        await editor.Deploy.DeployCommand.ExecuteAsync(null);
        Assert.False(editor.Deploy.HasDeployError, editor.Deploy.DeployError);
        Assert.NotNull(editor.Deploy.DeployResult);
        Assert.True(File.Exists(Path.Combine(destination, "ceria-acceptance.msl")));
        Assert.True(File.Exists(Path.Combine(destination, "ceria-acceptance-slurm.sbatch")));
        Assert.True(Directory.Exists(Path.Combine(destination, "jobs")));
        Assert.Contains(
            "IO_ROOT=\"$SCRIPT_DIR/$JOBS_DIR_NAME\"",
            await File.ReadAllTextAsync(Path.Combine(destination, "ceria-acceptance-slurm.sbatch")),
            StringComparison.Ordinal);

        var history = Assert.Single(editor.History.Entries);
        Assert.Equal("Succeeded", history.OutcomeText);
        Assert.Equal("Passed", history.VerificationText);
        Assert.Equal(created.Id.Value, history.Entry.BuildTemplateId);
        Assert.Equal("Ceria acceptance build", history.Entry.BuildTemplateName);
        Assert.Equal(output, history.Entry.PackagePath);
        Assert.Equal(editor.Result.BuildResult.Package.JobCount, history.Entry.JobCount);
        Assert.Equal(editor.Result.BuildResult.Package.SizeBytes, history.Entry.SizeBytes);
        Assert.Equal(editor.Result.BuildResult.Package.JobCount, editor.JobTable.TotalCount);
    }

    [Fact]
    public async Task CreateJobTemplateFromSimulationBuildThisTemplateAndBuildFlow()
    {
        using var harness = await BuildTestSupport.CreateAsync(
            "samples/jobs/ceria-temperature-sweep.mocprj",
            project =>
            {
                var compilation = new JobTemplateWorkspaceService().Compile(project);
                Assert.True(compilation.IsSuccess);
                var parameterization = new ParameterizationTemplate(
                    ParameterizationId.New(),
                    "Ceria acceptance parameters",
                    compilation.ModelSignature!,
                    new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero));
                return project with { Parameterizations = [parameterization] };
            });
        var session = harness.Editor.Session;
        var simulation = session.Project.Model.Simulations.Single();
        var parameterizationId = session.Project.Parameterizations.Single().Id;
        using var simulationEditor = SimulationTestSupport.Editor(session);
        var simulationDetail = SimulationTestSupport.SelectSimulation(simulationEditor, simulation.Id);
        await simulationDetail.Preview.CompileCommand.ExecuteAsync(null);
        Assert.True(simulationDetail.Preview.CreateJobTemplateCommand.CanExecute(null));
        await simulationDetail.Preview.CreateJobTemplateCommand.ExecuteAsync(null);
        var createdJob = Assert.Single(session.Project.JobTemplates, template =>
            template.Name == simulation.Name + " jobs");

        var workspace = new WorkspaceViewModel();
        workspace.Add(new ProjectWorkspaceEntry(session));
        var documents = new DocumentCollectionViewModel();
        var layout = new ShellRegionsViewModel();
        var dispatcher = new InlineUiDispatcher();
        var factory = new BuildWorkspaceEditorViewModelFactory(
            harness.Source,
            new ProjectModelHasher(),
            dispatcher,
            harness.Storage,
            harness.Dialogs,
            harness.Launcher,
            harness.Clipboard,
            new ProjectFileProbe(),
            new BuildSettingsService(harness.SettingsService),
            harness.Diagnostics,
            harness.Notifications,
            new ProblemsChannelOpener(),
            harness.Clock,
            4);
        var opener = new BuildWorkspaceOpener(workspace, documents, factory, layout);
        var shortcut = new BuildTemplateShortcut(
            workspace,
            opener,
            new BuildSettingsService(harness.SettingsService));
        using var jobTemplateEditor = JobTemplateTestSupport.Editor(session, shortcut: shortcut);
        Assert.True(jobTemplateEditor.SelectNode(JobTemplateNodeRef.Template(createdJob.Id)));
        await jobTemplateEditor.CompileAsync();
        await jobTemplateEditor.RefreshPreviewNowAsync();
        Assert.NotNull(jobTemplateEditor.ExpansionPreview.Preview);
        Assert.True(jobTemplateEditor.ExpansionPreview.BuildThisTemplateEnabled);
        Assert.Equal("Opens the Build workspace for this job template.", jobTemplateEditor.ExpansionPreview.BuildThisTemplateExplanation);
        Assert.True(jobTemplateEditor.ExpansionPreview.BuildTemplateCommand.CanExecute(null));

        await jobTemplateEditor.ExpansionPreview.BuildTemplateCommand.ExecuteAsync(null);

        var buildDocument = Assert.IsType<BuildWorkspaceDocumentViewModel>(documents.ActiveDocument);
        var buildEditor = buildDocument.Build;
        Assert.Equal(BuildWorkspaceSection.BuildTemplate, buildEditor.SelectedSection);
        Assert.True(buildEditor.IsNewTemplateForm);
        var newForm = Assert.IsType<BuildTemplateDetailViewModel>(buildEditor.Detail);
        Assert.Equal(createdJob.Id.Value, newForm.SelectedJobTemplateId);
        Assert.Equal(parameterizationId.Value, newForm.SelectedParameterizationId);
        Assert.Equal("project", newForm.EditOutputNameText);
        Assert.True(newForm.CanApply, newForm.NameError + newForm.JobTemplateErrorText + newForm.ParameterizationErrorText);
        newForm.ApplyActionCommand.Execute(null);
        var buildTemplate = Assert.Single(session.Project.BuildTemplates);
        Assert.Equal(createdJob.Id, buildTemplate.JobTemplateId);
        Assert.Equal(parameterizationId, buildTemplate.ParameterizationId);

        await buildEditor.BuildAsync();
        Assert.Equal("Succeeded", buildEditor.Result.OutcomeText);
        Assert.True(File.Exists(harness.Temp.Combine("project.msl")));
        Assert.Equal(simulation.JobCount, buildEditor.Result.BuildResult!.Package!.JobCount);
        Assert.Single(buildEditor.History.Entries);
        await documents.CloseAsync(buildDocument);
    }

    [Fact]
    public async Task ProjectDefaultsWithoutBuildTemplateBuildsCeriaJobSampleAndMatchesCli()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var editor = harness.Editor;
        Assert.Empty(editor.Session.Project.BuildTemplates);
        Assert.Empty(editor.Session.Project.Parameterizations);
        editor.OutputPath = harness.Temp.Combine("project.msl");

        await editor.BuildAsync();

        Assert.Equal("Succeeded", editor.Result.OutcomeText);
        Assert.NotNull(editor.Result.BuildResult!.Selection);
        Assert.Null(editor.Result.BuildResult.Selection!.BuildTemplate);
        Assert.True(editor.Result.BuildResult.Selection.ImplicitDefaultParameterization);
        Assert.Equal(harness.Temp.Combine("project.msl"), editor.Result.BuildResult.Package!.Path);
        Assert.True(editor.Result.BuildResult.Package!.JobCount > 0);

        var cliEquivalent = harness.Temp.Combine("cli.msl");
        var fileBuild = await new BuildPipeline().BuildToCompletionAsync(new BuildRequest
        {
            ProjectPath = harness.ProjectPath,
            TargetPath = cliEquivalent,
        });
        Assert.Equal(BuildStatus.Succeeded, fileBuild.Status);
        Assert.Equal(editor.Result.BuildResult.Package.JobCount, fileBuild.Package!.JobCount);
        using var guiSummary = await new MslPackageInspector().BuildCanonicalSummaryAsync(harness.Temp.Combine("project.msl"));
        using var cliSummary = await new MslPackageInspector().BuildCanonicalSummaryAsync(cliEquivalent);
        Assert.Equal(cliSummary.RootElement.GetRawText(), guiSummary.RootElement.GetRawText());
    }

    [Fact]
    public async Task ModelChangedStalePreflightBuildWarningAndRefreshFlow()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var editor = harness.Editor;
        editor.OutputPath = harness.Temp.Combine("out.msl");
        await BuildTestSupport.RefreshPreflightAsync(harness);
        Assert.NotNull(editor.Preflight.Result);
        Assert.False(editor.Preflight.IsStale);

        editor.Coordinator.Apply(
            "Rename structure",
            (core, project) => core.SetStructureName(project, "Edited before build"));
        Assert.True(editor.Preflight.IsStale);
        Assert.Null(editor.Preflight.Result);
        await BuildTestSupport.RefreshPreflightAsync(harness);
        Assert.NotNull(editor.Preflight.Result);
        Assert.False(editor.Preflight.IsStale);

        await editor.BuildAsync();
        Assert.Equal("Succeeded", editor.Result.OutcomeText);
        Assert.False(editor.ModelChangedDuringBuildVisible);

        // A model change while a build is running shows the captured-snapshot warning and keeps the result.
        using var second = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        second.Editor.OutputPath = second.Temp.Combine("out.msl");
        var editingSource = new MutatingBuildSource(second.Source, () =>
            second.Editor.Coordinator.Apply(
                "Rename structure",
                (core, project) => core.SetStructureName(project, "Edited during build")));
        using var editingHarness = BuildTestSupport.CreateHarness(second, editingSource);
        var editingEditor = editingHarness.Editor;
        editingEditor.OutputPath = second.Temp.Combine("out.msl");
        await editingEditor.BuildAsync();
        Assert.Equal("Succeeded", editingEditor.Result.OutcomeText);
        Assert.True(editingEditor.ModelChangedDuringBuildVisible);
        Assert.Contains("captured", editingEditor.ModelChangedDuringBuildText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(editingEditor.Run.LogEntries, entry => entry.Text.Contains("captured snapshot", StringComparison.Ordinal));
    }

    [Fact]
    public async Task LoadedInvalidBuildTemplatesRecoverInOneUndoAndBuild()
    {
        using var harness = await BuildTestSupport.CreateAsync(
            "tests/contracts/project-parameterization-warning.mocprj",
            project => project with
            {
                BuildTemplates = [project.BuildTemplates[0] with { Name = " ", OutputName = "../bad" }],
            });
        var editor = harness.Editor;
        Assert.True(editor.IsRecoveryMode);
        Assert.True(editor.StageRemoveInvalidCommand.CanExecute(null));
        editor.StageRemoveInvalidCommand.Execute(null);
        Assert.True(editor.ApplyRecoveryCommand.CanExecute(null));
        await editor.ApplyRecoveryCommand.ExecuteAsync(null);
        Assert.False(editor.IsRecoveryMode);
        Assert.Empty(editor.Session.Project.BuildTemplates);
        Assert.Single(editor.Session.Document.UndoStack);

        editor.OutputPath = harness.Temp.Combine("recovered.msl");
        await editor.BuildAsync();
        Assert.Equal("Succeeded", editor.Result.OutcomeText);
        Assert.True(File.Exists(harness.Temp.Combine("recovered.msl")));
    }

    [Fact]
    public async Task CancelAndFailurePathsLeaveNoPartialPackage()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var editor = harness.Editor;
        var output = harness.Temp.Combine("existing.msl");
        await File.WriteAllBytesAsync(output, [1, 2, 3, 4]);
        editor.OutputPath = output;
        Assert.True(editor.HasTargetError);
        await editor.BuildAsync();
        Assert.Equal([1, 2, 3, 4], await File.ReadAllBytesAsync(output));
        Assert.Null(editor.Result.BuildResult);

        editor.Overwrite = true;
        editor.JobRange = "99";
        await editor.BuildAsync();
        Assert.Equal("Failed", editor.Result.OutcomeText);
        Assert.Equal([1, 2, 3, 4], await File.ReadAllBytesAsync(output));
        Assert.Empty(Directory.EnumerateFiles(harness.Temp.Path, "*.mocassin*", SearchOption.AllDirectories));

        using var second = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var blocking = new BlockingBuildSource(second.Source);
        using var cancelling = BuildTestSupport.CreateHarness(second, blocking);
        cancelling.Editor.OutputPath = second.Temp.Combine("cancelled.msl");
        var buildTask = cancelling.Editor.BuildAsync();
        await blocking.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        cancelling.Editor.CancelBuild();
        blocking.Release.TrySetResult();
        await buildTask.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("Cancelled", cancelling.Editor.Result.OutcomeText);
        Assert.False(File.Exists(second.Temp.Combine("cancelled.msl")));
        Assert.Empty(Directory.EnumerateFiles(second.Temp.Path, "*.mocassin*", SearchOption.AllDirectories));
        var history = Assert.Single(cancelling.Editor.History.Entries);
        Assert.Equal("Cancelled", history.OutcomeText);
        Assert.Equal("Skipped", history.VerificationText);
    }
}

internal sealed class MutatingBuildSource : Mocassin.App.ViewModels.Editors.Build.IBuildWorkspaceSource
{
    private readonly Mocassin.App.ViewModels.Editors.Build.IBuildWorkspaceSource inner;
    private readonly Action mutate;
    private bool mutated;

    public MutatingBuildSource(Mocassin.App.ViewModels.Editors.Build.IBuildWorkspaceSource inner, Action mutate)
    {
        this.inner = inner;
        this.mutate = mutate;
    }

    public async IAsyncEnumerable<BuildEvent> BuildAsync(
        Core.Project.Project project,
        BuildRequest request,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var buildEvent in inner.BuildAsync(project, request, cancellationToken))
        {
            if (!mutated)
            {
                mutated = true;
                mutate();
            }

            yield return buildEvent;
        }
    }

    public LatticePreviewCompilation CompileModel(Core.Project.Project project, CancellationToken cancellationToken = default) => inner.CompileModel(project, cancellationToken);
    public long EstimatePackageBytes(BuildPreview preview) => inner.EstimatePackageBytes(preview);
    public BuildTargetCheckResult CheckTarget(Core.Project.Project project, BuildRequest request, BuildTemplate? template, bool overwrite) => inner.CheckTarget(project, request, template, overwrite);
    public Task<PackageInspection> InspectAsync(string path, CancellationToken cancellationToken = default) => inner.InspectAsync(path, cancellationToken);
    public Task<PackageVerificationReport> VerifyAsync(string path, CancellationToken cancellationToken = default) => inner.VerifyAsync(path, cancellationToken);
    public Task<PackageJobPage> ReadJobsAsync(string path, int offset, int count, CancellationToken cancellationToken = default) => inner.ReadJobsAsync(path, offset, count, cancellationToken);
    public PackageDeployValidationResult ValidateDeploy(PackageDeployRequest request) => inner.ValidateDeploy(request);
    public Task<PackageDeployResult> DeployAsync(PackageDeployRequest request, CancellationToken cancellationToken = default) => inner.DeployAsync(request, cancellationToken);
    public Task<HpcScriptResult> WriteHpcScriptsAsync(HpcScriptRequest request, CancellationToken cancellationToken = default) => inner.WriteHpcScriptsAsync(request, cancellationToken);
}

internal sealed class BlockingBuildSource : Mocassin.App.ViewModels.Editors.Build.IBuildWorkspaceSource
{
    private readonly Mocassin.App.ViewModels.Editors.Build.IBuildWorkspaceSource inner;
    public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public BlockingBuildSource(Mocassin.App.ViewModels.Editors.Build.IBuildWorkspaceSource inner) => this.inner = inner;

    public async IAsyncEnumerable<BuildEvent> BuildAsync(
        Core.Project.Project project,
        BuildRequest request,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        Started.TrySetResult();
        await Release.Task.ConfigureAwait(false);
        await foreach (var buildEvent in inner.BuildAsync(project, request, cancellationToken))
        {
            yield return buildEvent;
        }
    }

    public LatticePreviewCompilation CompileModel(Core.Project.Project project, CancellationToken cancellationToken = default) => inner.CompileModel(project, cancellationToken);
    public long EstimatePackageBytes(BuildPreview preview) => inner.EstimatePackageBytes(preview);
    public BuildTargetCheckResult CheckTarget(Core.Project.Project project, BuildRequest request, BuildTemplate? template, bool overwrite) => inner.CheckTarget(project, request, template, overwrite);
    public Task<PackageInspection> InspectAsync(string path, CancellationToken cancellationToken = default) => inner.InspectAsync(path, cancellationToken);
    public Task<PackageVerificationReport> VerifyAsync(string path, CancellationToken cancellationToken = default) => inner.VerifyAsync(path, cancellationToken);
    public Task<PackageJobPage> ReadJobsAsync(string path, int offset, int count, CancellationToken cancellationToken = default) => inner.ReadJobsAsync(path, offset, count, cancellationToken);
    public PackageDeployValidationResult ValidateDeploy(PackageDeployRequest request) => inner.ValidateDeploy(request);
    public Task<PackageDeployResult> DeployAsync(PackageDeployRequest request, CancellationToken cancellationToken = default) => inner.DeployAsync(request, cancellationToken);
    public Task<HpcScriptResult> WriteHpcScriptsAsync(HpcScriptRequest request, CancellationToken cancellationToken = default) => inner.WriteHpcScriptsAsync(request, cancellationToken);
}
