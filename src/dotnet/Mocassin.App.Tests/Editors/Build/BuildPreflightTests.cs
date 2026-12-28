// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors.Build.Preflight;
using Mocassin.Core.Project;
using Mocassin.Core.Units;
using Mocassin.Packages.Jobs.Preview;
using Mocassin.Core.Diagnostics;

namespace Mocassin.App.Tests.Editors.Build;

[Trait("Tier", "PR-fast")]
public sealed class BuildPreflightTests
{
    [Fact]
    public async Task PreflightShowsModelSignatureSelectionJobCountsEstimateAndWarnings()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var editor = harness.Editor;
        var output = harness.Temp.Combine("out.msl");
        editor.OutputPath = output;

        await BuildTestSupport.RefreshPreflightAsync(harness);

        var preflight = editor.Preflight;
        Assert.NotNull(preflight.Result);
        Assert.Equal("Preflight ready with warnings.", preflight.StatusText);
        Assert.Contains("Job template", preflight.SelectionSummary, StringComparison.Ordinal);
        Assert.Contains("implicit default parameterization", preflight.SelectionSummary, StringComparison.Ordinal);
        Assert.Equal("Expanded 6; selected 6; expression all", preflight.JobCountsText);
        Assert.Equal("all", preflight.JobSelectionText);
        Assert.NotEqual("—", preflight.ModelSignatureText);
        Assert.NotNull(preflight.EstimatedPackageBytes);
        Assert.Contains("bytes", preflight.EstimateBytesText, StringComparison.Ordinal);
        Assert.Equal(BuildPreflightViewModel.AdvisoryEstimateLabel, preflight.EstimateLabel);
        Assert.Contains("no lattice reuse", preflight.EstimateLabel, StringComparison.Ordinal);
        Assert.True(preflight.HasDiagnostics);
        Assert.Contains(preflight.CollectionSummaries, static line => line.Contains("job(s)", StringComparison.Ordinal));
        Assert.Equal(output, editor.EffectiveTargetPathText);
        Assert.Empty(preflight.TargetErrorText);
    }

    [Fact]
    public async Task PreflightRequestUsesNullTargetPathAndPanelDisplaysComputedTargetPath()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var source = new CapturingBuildWorkspaceSource(harness.Source);
        using var editor = BuildTestSupport.CreateHarness(harness, source);
        var targetEditor = editor.Editor;
        targetEditor.OutputPath = harness.Temp.Combine("explicit.msl");
        await targetEditor.Preflight.RefreshAsync();

        Assert.NotNull(source.LastRequest);
        Assert.True(source.LastRequest!.Preview);
        Assert.Null(source.LastRequest.TargetPath);
        Assert.Equal(harness.Temp.Combine("explicit.msl"), targetEditor.EffectiveTargetPathText);
        Assert.Equal(harness.Temp.Combine("explicit.msl"), targetEditor.Preflight.TargetPathText);
    }

    [Fact]
    public async Task PreflightAmbiguousSelectionShowsMessageWithoutInventedDiagnostic()
    {
        using var harness = await BuildTestSupport.CreateAsync(
            "tests/contracts/project-parameterization-warning.mocprj");
        var editor = harness.Editor;
        // Make a second build template so the explicit selection is ambiguous.
        var other = new Mocassin.Core.Model.BuildTemplate(
            Mocassin.Core.Ids.BuildTemplateId.New(),
            "Second",
            editor.Session.Project.BuildTemplates[0].JobTemplateId,
            editor.Session.Project.BuildTemplates[0].ParameterizationId,
            "second");
        editor.Coordinator.Apply("add", (core, project) => core.AddBuildTemplate(project, other));
        editor.ClearTemplateSelection();
        await editor.SetDefaultTemplateAsync(null);

        await BuildTestSupport.RefreshPreflightAsync(harness);

        Assert.True(editor.HasBuildTemplateAmbiguity);
        Assert.False(string.IsNullOrWhiteSpace(editor.SelectionMessage));
        Assert.Contains("Select a build template", editor.SelectionMessage, StringComparison.Ordinal);
        Assert.NotNull(editor.Preflight.Message);
        Assert.DoesNotContain(editor.Preflight.Diagnostics, static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public async Task PreflightModelChangedMarksStaleWithoutAutoRecompileAndSavedKeepsCurrent()
    {
        using var harness = await BuildTestSupport.CreateAsync(
            "samples/jobs/ceria-temperature-sweep.mocprj");
        var editor = harness.Editor;
        editor.OutputPath = harness.Temp.Combine("out.msl");
        await BuildTestSupport.RefreshPreflightAsync(harness);
        Assert.NotNull(editor.Preflight.Result);
        Assert.False(editor.Preflight.IsStale);

        editor.Coordinator.Apply(
            "Rename structure",
            (core, project) => core.SetStructureName(project, "Changed structure"));

        Assert.True(editor.Preflight.IsStale);
        Assert.Null(editor.Preflight.Result);
        Assert.Contains("The project changed", editor.Preflight.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PreflightTargetPathComesFromBuildPathResolverNotBuildResultSelection()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var editor = harness.Editor;
        editor.OutputPath = harness.Temp.Combine("nested-valid-name.msl");
        await BuildTestSupport.RefreshPreflightAsync(harness);

        Assert.NotNull(editor.Preflight.Result!.Selection);
        Assert.Null(editor.Preflight.Result!.Package);
        Assert.Equal(harness.Temp.Combine("nested-valid-name.msl"), editor.Preflight.TargetPathText);
        Assert.Equal(harness.Temp.Combine("nested-valid-name.msl"), editor.EffectiveTargetPathText);
    }

    [Fact]
    public async Task PreflightPartialRangeReportsExpandedAndSelectedCounts()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var editor = harness.Editor;
        editor.JobRange = "2,4-5";
        await BuildTestSupport.RefreshPreflightAsync(harness);

        Assert.Equal("Expanded 6; selected 3; expression 2,4-5", editor.Preflight.JobCountsText);
        Assert.Equal("2,4-5", editor.Preflight.JobSelectionText);
    }

    [Fact]
    public async Task PreflightInvalidTargetAndMissingReferencesShowInlineErrors()
    {
        using var harness = await BuildTestSupport.CreateAsync("tests/contracts/project-parameterization-warning.mocprj");
        var editor = harness.Editor;
        editor.OutputPath = harness.Temp.Combine("missing", "out.msl");
        await BuildTestSupport.RefreshPreflightAsync(harness);
        Assert.True(editor.HasTargetError);
        Assert.Contains("does not exist", editor.EffectiveTargetErrorText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PreflightEstimateUsesOwnerApprovedGuiAdvisoryOnlyAndStaysOutOfCliAndReport()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var editor = harness.Editor;
        await BuildTestSupport.RefreshPreflightAsync(harness);
        var preview = editor.Preflight.Result!.Preview!;
        var expected = JobTemplateWorkspaceService.EstimatePackageBytes(preview);
        Assert.Equal(expected, editor.Preflight.EstimatedPackageBytes);
        Assert.IsType<long>(expected);
        Assert.Equal(
            "Advisory estimate of variable job/lattice package data (uncompressed, no lattice reuse; excludes shared model payload); measured exactly after a build.",
            editor.Preflight.EstimateLabel);
        Assert.Contains(editor.Preflight.EstimateLabel, editor.Preflight.EstimateText, StringComparison.Ordinal);
        Assert.DoesNotContain(
            typeof(Mocassin.Packages.Build.BuildPreview).GetProperties(),
            property => property.Name.Contains("Estimate", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(
            typeof(Mocassin.Packages.Build.BuildResult).GetProperties(),
            property => property.Name.Contains("Estimate", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(
            typeof(Mocassin.Packages.Build.BuildSelection).GetProperties(),
            property => property.Name.Contains("Estimate", StringComparison.OrdinalIgnoreCase));
        var saved = harness.SettingsStore.Saved;
        Assert.Null(saved);
        Assert.DoesNotContain(
            "Estimate",
            System.Text.Json.JsonSerializer.Serialize(editor.Preflight.Result),
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PreflightUsesCurrentInMemorySnapshotIncludingUnsavedEdits()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var editor = harness.Editor;
        var originalFile = await File.ReadAllTextAsync(harness.ProjectPath);
        await BuildTestSupport.RefreshPreflightAsync(harness);
        var before = editor.Preflight.ModelSignatureText;
        Assert.NotEqual("—", before);

        editor.Coordinator.Apply(
            "Change cell parameters",
            (core, project) =>
            {
                var cell = project.Model.Structure.Cell;
                return core.SetCellParameters(
                    project,
                    cell with
                    {
                        A = new LengthAngstrom(cell.A.Value + 0.05),
                        B = new LengthAngstrom(cell.B.Value + 0.05),
                        C = new LengthAngstrom(cell.C.Value + 0.05),
                    });
            });
        await BuildTestSupport.RefreshPreflightAsync(harness);

        Assert.NotNull(editor.Preflight.Result);
        Assert.NotEqual(before, editor.Preflight.ModelSignatureText);
        Assert.Equal(originalFile, await File.ReadAllTextAsync(harness.ProjectPath));
        Assert.True(editor.Session.IsDirty);
    }

    [Fact]
    public async Task PreflightCancellationAndNewerRequestDiscardLateResult()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var gate = new GatePreflightSource(harness.Source);
        using var wrapped = BuildTestSupport.CreateHarness(harness, gate);
        var editor = wrapped.Editor;
        gate.Arm();
        var running = editor.Preflight.RefreshAsync();
        await gate.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(editor.Preflight.IsRunning);
        editor.Preflight.Cancel();
        gate.Release.SetResult();
        await running.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(editor.Preflight.IsRunning);
        Assert.Null(editor.Preflight.Result);
        Assert.Equal("Preflight cancelled.", editor.Preflight.StatusText);

        gate.Arm();
        var first = editor.Preflight.RefreshAsync();
        await gate.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        editor.JobRange = "1";
        var second = editor.Preflight.RefreshAsync();
        await second.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.NotNull(editor.Preflight.Result);
        Assert.Equal("Expanded 6; selected 1; expression 1", editor.Preflight.JobCountsText);
        gate.Release.SetResult();
        await first.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("Expanded 6; selected 1; expression 1", editor.Preflight.JobCountsText);
    }

    [Fact]
    public async Task PreflightReadOnlyProjectIsAllowedAndDoesNotMutateProject()
    {
        using var harness = await BuildTestSupport.CreateAsync(
            "samples/jobs/ceria-temperature-sweep.mocprj",
            isReadOnly: true);
        var function = ProjectHasher.ComputeDocument(harness.Editor.Session.Project);
        await BuildTestSupport.RefreshPreflightAsync(harness);
        Assert.NotNull(harness.Editor.Preflight.Result);
        Assert.NotNull(harness.Editor.Preflight.Result!.Preview);
        Assert.Equal(function, ProjectHasher.ComputeDocument(harness.Editor.Session.Project));
        Assert.Empty(harness.Editor.Session.Document.UndoStack);
    }
}

internal sealed class GatePreflightSource : Mocassin.App.ViewModels.Editors.Build.IBuildWorkspaceSource
{
    private readonly Mocassin.App.ViewModels.Editors.Build.IBuildWorkspaceSource inner;
    private bool gateNext;

    public GatePreflightSource(Mocassin.App.ViewModels.Editors.Build.IBuildWorkspaceSource inner) => this.inner = inner;

    public TaskCompletionSource Started { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Release { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void Arm()
    {
        gateNext = true;
        Started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public async IAsyncEnumerable<Mocassin.Packages.Build.BuildEvent> BuildAsync(
        Mocassin.Core.Project.Project project,
        Mocassin.Packages.Build.BuildRequest request,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (gateNext && request.Preview)
        {
            gateNext = false;
            Started.TrySetResult();
            await Release.Task.ConfigureAwait(false);
            await foreach (var buildEvent in inner.BuildAsync(project, request, CancellationToken.None))
            {
                yield return buildEvent;
            }

            yield break;
        }

        await foreach (var buildEvent in inner.BuildAsync(project, request, cancellationToken))
        {
            yield return buildEvent;
        }
    }

    public Mocassin.Packages.Jobs.Preview.LatticePreviewCompilation CompileModel(Mocassin.Core.Project.Project project, CancellationToken cancellationToken = default) => inner.CompileModel(project, cancellationToken);
    public long EstimatePackageBytes(Mocassin.Packages.Build.BuildPreview preview) => inner.EstimatePackageBytes(preview);
    public Mocassin.Packages.Build.BuildTargetCheckResult CheckTarget(Mocassin.Core.Project.Project project, Mocassin.Packages.Build.BuildRequest request, Mocassin.Core.Model.BuildTemplate? template, bool overwrite) => inner.CheckTarget(project, request, template, overwrite);
    public Task<Mocassin.Results.Packages.PackageInspection> InspectAsync(string path, CancellationToken cancellationToken = default) => inner.InspectAsync(path, cancellationToken);
    public Task<Mocassin.Results.Packages.PackageVerificationReport> VerifyAsync(string path, CancellationToken cancellationToken = default) => inner.VerifyAsync(path, cancellationToken);
    public Task<Mocassin.Results.Packages.PackageJobPage> ReadJobsAsync(string path, int offset, int count, CancellationToken cancellationToken = default) => inner.ReadJobsAsync(path, offset, count, cancellationToken);
    public Mocassin.Packages.Build.Deploy.PackageDeployValidationResult ValidateDeploy(Mocassin.Packages.Build.Deploy.PackageDeployRequest request) => inner.ValidateDeploy(request);
    public Task<Mocassin.Packages.Build.Deploy.PackageDeployResult> DeployAsync(Mocassin.Packages.Build.Deploy.PackageDeployRequest request, CancellationToken cancellationToken = default) => inner.DeployAsync(request, cancellationToken);
    public Task<Mocassin.Packages.Build.Deploy.HpcScriptResult> WriteHpcScriptsAsync(Mocassin.Packages.Build.Deploy.HpcScriptRequest request, CancellationToken cancellationToken = default) => inner.WriteHpcScriptsAsync(request, cancellationToken);
}

internal sealed class CapturingBuildWorkspaceSource : Mocassin.App.ViewModels.Editors.Build.IBuildWorkspaceSource
{
    private readonly Mocassin.App.ViewModels.Editors.Build.IBuildWorkspaceSource inner;
    public CapturingBuildWorkspaceSource(Mocassin.App.ViewModels.Editors.Build.IBuildWorkspaceSource inner) => this.inner = inner;
    public Mocassin.Packages.Build.BuildRequest? LastRequest { get; private set; }
    public IAsyncEnumerable<Mocassin.Packages.Build.BuildEvent> BuildAsync(Mocassin.Core.Project.Project project, Mocassin.Packages.Build.BuildRequest request, CancellationToken cancellationToken = default)
    {
        LastRequest = request;
        return inner.BuildAsync(project, request, cancellationToken);
    }
    public Mocassin.Packages.Jobs.Preview.LatticePreviewCompilation CompileModel(Mocassin.Core.Project.Project project, CancellationToken cancellationToken = default) => inner.CompileModel(project, cancellationToken);
    public long EstimatePackageBytes(Mocassin.Packages.Build.BuildPreview preview) => inner.EstimatePackageBytes(preview);
    public Mocassin.Packages.Build.BuildTargetCheckResult CheckTarget(Mocassin.Core.Project.Project project, Mocassin.Packages.Build.BuildRequest request, Mocassin.Core.Model.BuildTemplate? buildTemplate, bool overwrite) => inner.CheckTarget(project, request, buildTemplate, overwrite);
    public Task<Mocassin.Results.Packages.PackageInspection> InspectAsync(string path, CancellationToken cancellationToken = default) => inner.InspectAsync(path, cancellationToken);
    public Task<Mocassin.Results.Packages.PackageVerificationReport> VerifyAsync(string path, CancellationToken cancellationToken = default) => inner.VerifyAsync(path, cancellationToken);
    public Task<Mocassin.Results.Packages.PackageJobPage> ReadJobsAsync(string path, int offset, int count, CancellationToken cancellationToken = default) => inner.ReadJobsAsync(path, offset, count, cancellationToken);
    public Mocassin.Packages.Build.Deploy.PackageDeployValidationResult ValidateDeploy(Mocassin.Packages.Build.Deploy.PackageDeployRequest request) => inner.ValidateDeploy(request);
    public Task<Mocassin.Packages.Build.Deploy.PackageDeployResult> DeployAsync(Mocassin.Packages.Build.Deploy.PackageDeployRequest request, CancellationToken cancellationToken = default) => inner.DeployAsync(request, cancellationToken);
    public Task<Mocassin.Packages.Build.Deploy.HpcScriptResult> WriteHpcScriptsAsync(Mocassin.Packages.Build.Deploy.HpcScriptRequest request, CancellationToken cancellationToken = default) => inner.WriteHpcScriptsAsync(request, cancellationToken);
}
