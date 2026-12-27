// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors.JobTemplates;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;
using Mocassin.Packages.Jobs;
using Mocassin.Packages.Jobs.Preview;
using Mocassin.Packages.Projects.Validation;

namespace Mocassin.App.Tests.Editors.JobTemplates;

[Trait("Tier", "PR-fast")]
public sealed class JobTemplateExpansionPreviewTests
{
    [Fact]
    public async Task PreviewShowsTotalsCountsRangesFingerprintEstimateAndBuildBoundary()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Template(template.Id)));
        await editor.CompileAsync();
        await editor.RefreshPreviewNowAsync();
        Assert.Equal("6", editor.ExpansionPreview.TotalJobsText);
        Assert.Equal("1–6", editor.ExpansionPreview.JobIdRangeText);
        Assert.Equal(64, editor.ExpansionPreview.SeedFingerprint.Length);
        Assert.Equal(4, editor.ExpansionPreview.ConfigRows.Count);
        Assert.Contains("bytes", editor.ExpansionPreview.EstimatedPackageBytesText);
        Assert.Contains("Advisory", editor.ExpansionPreview.EstimatedPackageSizeText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("model only", editor.ExpansionPreview.ModelOnlySnapshotNote, StringComparison.OrdinalIgnoreCase);
        Assert.False(editor.ExpansionPreview.BuildThisTemplateEnabled);
        Assert.Contains("26C", editor.ExpansionPreview.BuildThisTemplateExplanation);
        var projectHash = Mocassin.Core.Project.ProjectHasher.ComputeDocument(entry.Project);
        await editor.ExpansionPreview.BuildTemplateCommand.ExecuteAsync(null);
        Assert.Equal(projectHash, Mocassin.Core.Project.ProjectHasher.ComputeDocument(entry.Project));
    }

    [Fact]
    public async Task PreviewFailureShowsDiagnosticsAndNoPartialValues()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var real = JobTemplateTestSupport.RealSource();
        var failing = new FailingPreviewSource(real);
        using var editor = JobTemplateTestSupport.Editor(entry, failing);
        var template = entry.Project.JobTemplates[0];
        editor.SelectNode(JobTemplateNodeRef.Template(template.Id));
        await editor.CompileAsync();
        await editor.RefreshPreviewNowAsync();
        Assert.Null(editor.ExpansionPreview.Preview);
        Assert.Equal("—", editor.ExpansionPreview.TotalJobsText);
        Assert.Equal("—", editor.ExpansionPreview.JobIdRangeText);
        Assert.True(editor.ExpansionPreview.HasDiagnostics);
        Assert.Contains(editor.ExpansionPreview.DiagnosticRows, row => row.Code == "JOB012");
    }

    [Fact]
    public async Task ModelEditInvalidatesCompileAndPreviewWhileTemplateEditAndSaveKeepIt()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        editor.SelectNode(JobTemplateNodeRef.Template(template.Id));
        await editor.CompileAsync();
        Assert.NotNull(editor.Compilation);
        Assert.NotNull(editor.ExpansionPreview.Preview);

        var collection = template.Collections!.Value[0];
        editor.SelectNode(JobTemplateNodeRef.Collection(collection.Id));
        var detail = Assert.IsType<JobTemplateCollectionDetailViewModel>(editor.Detail);
        detail.EditNameText = "Renamed T773";
        detail.ApplyActionCommand.Execute(null);
        Assert.NotNull(editor.Compilation);
        await editor.RefreshPreviewNowAsync();
        Assert.NotNull(editor.ExpansionPreview.Preview);

        entry.Session.EditCoordinator.Apply(
            "Rename structure",
            (projectEditor, project) => projectEditor.SetStructureName(project, "Changed structure"));
        Assert.Null(editor.Compilation);
        Assert.True(editor.ExpansionPreview.IsStale);
        Assert.Contains("model changed", editor.ModelChangedBannerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("error", editor.Compilation?.Diagnostics.Select(d => d.Code) ?? []);
    }


    [Fact]
    public async Task CompileActionRunsOffThreadCancelsAndReportsFailureWithoutMutation()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var hash = Mocassin.Core.Project.ProjectHasher.ComputeDocument(entry.Project);
        var failedSource = new ScriptedJobTemplatePreviewSource(JobTemplateTestSupport.RealSource())
        {
            CompileFactory = static (_, _) => LatticePreviewCompilation.Failed(
                [new Diagnostic("CMP001", DiagnosticSeverity.Error, "Compile failed.")]),
        };
        using (var failedEditor = JobTemplateTestSupport.Editor(entry, failedSource))
        {
            await failedEditor.CompileAsync();
            Assert.Null(failedEditor.Compilation);
            Assert.False(failedEditor.IsCompiling);
            Assert.Contains("Compile failed", failedEditor.CompileStatusText, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(failedEditor.ExpansionPreview.DiagnosticRows, row => row.Code == "CMP001");
            Assert.Equal(hash, Mocassin.Core.Project.ProjectHasher.ComputeDocument(entry.Project));
        }

        var blocked = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var blockingSource = new ScriptedJobTemplatePreviewSource(JobTemplateTestSupport.RealSource())
        {
            CompileFactory = (_, token) =>
            {
                blocked.TrySetResult(true);
                Task.Delay(Timeout.Infinite, token).GetAwaiter().GetResult();
                return LatticePreviewCompilation.Failed([]);
            },
        };
        using (var cancelEditor = JobTemplateTestSupport.Editor(entry, blockingSource))
        {
            var compileTask = cancelEditor.CompileAsync();
            await blocked.Task;
            Assert.True(cancelEditor.IsCompiling);
            cancelEditor.CancelCompileCommand.Execute(null);
            await compileTask;
            Assert.False(cancelEditor.IsCompiling);
            Assert.Null(cancelEditor.Compilation);
            Assert.Equal("Cancelled.", cancelEditor.CompileStatusText);
            Assert.Equal(hash, Mocassin.Core.Project.ProjectHasher.ComputeDocument(entry.Project));
        }
    }

    [Fact]
    public async Task ModelOnlyCompileSnapshotNoteIsVisibleAndUnrelatedBuildErrorDoesNotBlockPreview()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var template = entry.Project.JobTemplates[0];
        var invalidBuild = new Mocassin.Core.Model.BuildTemplate(
            Mocassin.Core.Ids.BuildTemplateId.New(),
            "Broken build",
            Mocassin.Core.Ids.JobTemplateId.New(),
            Mocassin.Core.Ids.ParameterizationId.New(),
            "out");
        var project = entry.Project with { BuildTemplates = [invalidBuild] };
        var session = JobTemplateTestSupport.Standalone(project, entry.Path);
        await session.ValidationCoordinator.RevalidateAsync();
        using var editor = JobTemplateTestSupport.Editor(session);
        Assert.False(editor.IsRecoveryMode);
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Template(template.Id)));
        Assert.Contains("model only", editor.ExpansionPreview.ModelOnlySnapshotNote, StringComparison.OrdinalIgnoreCase);
        await editor.CompileAsync();
        Assert.NotNull(editor.Compilation);
        Assert.NotNull(editor.ExpansionPreview.Preview);
        Assert.Contains(
            session.ValidationCoordinator.Diagnostics,
            diagnostic => diagnostic.Severity == DiagnosticSeverity.Error &&
                diagnostic.Path is not null && diagnostic.Path.Domain == "buildTemplate");
        Assert.DoesNotContain(
            editor.ExpansionPreview.DiagnosticRows,
            row => row.Diagnostic.Path is not null && row.Diagnostic.Path.Domain == "buildTemplate");
    }

    [Fact]
    public async Task PreviewMatchesPackagesServiceForTheCeriaSweep()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        editor.SelectNode(JobTemplateNodeRef.Template(template.Id));
        await editor.CompileAsync();
        await editor.RefreshPreviewNowAsync();
        var service = new Mocassin.Packages.Jobs.Preview.JobTemplateWorkspaceService();
        var compilation = service.Compile(entry.Project);
        var expected = service.TryCreatePreview(entry.Project, compilation, template, CancellationToken.None, out _);
        Assert.NotNull(expected);
        Assert.NotNull(editor.ExpansionPreview.Preview);
        var actual = editor.ExpansionPreview.Preview!;
        Assert.Equal(expected!.Build.TotalJobs, actual.Build.TotalJobs);
        Assert.Equal(expected.Build.FirstJobId, actual.Build.FirstJobId);
        Assert.Equal(expected.Build.LastJobId, actual.Build.LastJobId);
        Assert.Equal(expected.Build.SeedFingerprint, actual.Build.SeedFingerprint);
        Assert.Equal(expected.EstimatedPackageBytes, actual.EstimatedPackageBytes);
        Assert.True(expected.ConfigRanges.SequenceEqual(actual.ConfigRanges));
    }

    [Fact]
    public async Task BuildThisTemplateIsVisibleDisabledWith26CBoundaryAndNeverMutates()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        editor.SelectNode(JobTemplateNodeRef.Template(template.Id));
        await editor.CompileAsync();
        await editor.RefreshPreviewNowAsync();
        var preview = editor.ExpansionPreview;
        Assert.False(preview.BuildThisTemplateEnabled);
        Assert.False(preview.CanBuildTemplate);
        Assert.False(preview.BuildTemplateCommand.CanExecute(null));
        Assert.Equal("Package building arrives with build templates and the build panel in spec 26C.", preview.BuildThisTemplateExplanation);
        var hash = Mocassin.Core.Project.ProjectHasher.ComputeDocument(entry.Project);
        var undo = entry.Session.Document.UndoStack.Length;
        await preview.BuildTemplateCommand.ExecuteAsync(null);
        Assert.Equal(hash, Mocassin.Core.Project.ProjectHasher.ComputeDocument(entry.Project));
        Assert.Equal(undo, entry.Session.Document.UndoStack.Length);
    }

    [Fact]
    public async Task AvailableBuildTemplateShortcutReceivesSelectedTemplateIdAndUnavailableDefaultStaysDisabled()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var template = entry.Project.JobTemplates[0];
        var shortcut = new RecordingBuildTemplateShortcut();
        using (var editor = JobTemplateTestSupport.Editor(entry, shortcut: shortcut))
        {
            Assert.True(editor.SelectNode(JobTemplateNodeRef.Template(template.Id)));
            Assert.False(editor.ExpansionPreview.BuildTemplateCommand.CanExecute(null));
            await editor.CompileAsync();
            await editor.RefreshPreviewNowAsync();
            Assert.True(editor.ExpansionPreview.BuildThisTemplateEnabled);
            Assert.True(editor.ExpansionPreview.BuildTemplateCommand.CanExecute(null));
            var hash = Mocassin.Core.Project.ProjectHasher.ComputeDocument(entry.Project);
            await editor.ExpansionPreview.BuildTemplateCommand.ExecuteAsync(null);
            Assert.Equal([template.Id], shortcut.Requested);
            Assert.Equal(hash, Mocassin.Core.Project.ProjectHasher.ComputeDocument(entry.Project));
        }

        using (var defaultEditor = JobTemplateTestSupport.Editor(entry))
        {
            Assert.True(defaultEditor.SelectNode(JobTemplateNodeRef.Template(template.Id)));
            await defaultEditor.CompileAsync();
            await defaultEditor.RefreshPreviewNowAsync();
            Assert.False(defaultEditor.ExpansionPreview.BuildThisTemplateEnabled);
            Assert.False(defaultEditor.ExpansionPreview.BuildTemplateCommand.CanExecute(null));
            Assert.Equal(
                "Package building arrives with build templates and the build panel in spec 26C.",
                defaultEditor.ExpansionPreview.BuildThisTemplateExplanation);
        }
    }

    [Fact]
    public async Task SetStaleClearsPreviewDiagnosticsAndFailureFlags()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var source = new ScriptedJobTemplatePreviewSource(JobTemplateTestSupport.RealSource())
        {
            PreviewFactory = static (_, _, _, _) => (
                null,
                [new Diagnostic("JOB012", DiagnosticSeverity.Error, "Compensation failed.")]),
        };
        using var editor = JobTemplateTestSupport.Editor(entry, source);
        var template = entry.Project.JobTemplates[0];
        editor.SelectNode(JobTemplateNodeRef.Template(template.Id));
        await editor.CompileAsync();
        Assert.Null(editor.ExpansionPreview.Preview);
        Assert.NotEmpty(editor.ExpansionPreview.DiagnosticRows);
        Assert.True(editor.ExpansionPreview.HasPreviewFailed);
        Assert.True(editor.ExpansionPreview.HasCompileDiagnostics);

        editor.ExpansionPreview.SetStale("The model changed — compile to preview again.");

        Assert.Null(editor.ExpansionPreview.Preview);
        Assert.Empty(editor.ExpansionPreview.DiagnosticRows);
        Assert.Empty(editor.ExpansionPreview.Diagnostics);
        Assert.False(editor.ExpansionPreview.HasPreviewFailed);
        Assert.False(editor.ExpansionPreview.HasCompileDiagnostics);
        Assert.Equal(string.Empty, editor.ExpansionPreview.CompileDiagnosticsText);
        Assert.False(editor.ExpansionPreview.IsPreviewing);
    }

    [Fact]
    public async Task PreviewDebouncesRapidEditsThroughSchedulerAndCancelsOnModelChange()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        var source = new ScriptedJobTemplatePreviewSource(JobTemplateTestSupport.RealSource());
        using var editor = JobTemplateTestSupport.Editor(entry, source, clock: clock);
        var template = entry.Project.JobTemplates[0];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Template(template.Id)));
        await editor.CompileAsync();
        Assert.Equal(1, source.PreviewCallCount);

        var detail = Assert.IsType<JobTemplateTemplateDetailViewModel>(editor.Detail);
        detail.EditNameText = "Debounced";
        detail.ApplyActionCommand.Execute(null);
        Assert.Equal(1, source.PreviewCallCount);
        clock.Advance(TimeSpan.FromMilliseconds(100));
        Assert.Equal(1, source.PreviewCallCount);
        clock.Advance(TimeSpan.FromMilliseconds(150));
        Assert.Equal(2, source.PreviewCallCount);
        Assert.NotNull(editor.ExpansionPreview.Preview);
        Assert.Equal("Debounced", editor.ExpansionPreview.Preview!.Build.JobTemplateName);

        detail = Assert.IsType<JobTemplateTemplateDetailViewModel>(editor.Detail);
        detail.EditNameText = "Debounced again";
        detail.ApplyActionCommand.Execute(null);
        entry.Session.EditCoordinator.Apply(
            "Rename structure",
            (projectEditor, project) => projectEditor.SetStructureName(project, "Changed structure"));
        Assert.Null(editor.Compilation);
        Assert.Null(editor.ExpansionPreview.Preview);
        clock.Advance(TimeSpan.FromMilliseconds(300));
        Assert.Equal(2, source.PreviewCallCount);
        Assert.Null(editor.ExpansionPreview.Preview);
    }

    [Fact]
    public async Task ExpansionPreviewRowsExposeOptimizerDualDofDopingNamesAndNavigableDiagnostics()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Template(template.Id)));
        await editor.CompileAsync();
        await editor.RefreshPreviewNowAsync();

        var optimizer = Assert.Single(editor.ExpansionPreview.OptimizerRows);
        Assert.False(string.IsNullOrWhiteSpace(optimizer.SiteText));
        Assert.False(string.IsNullOrWhiteSpace(optimizer.ParticleText));
        Assert.True(optimizer.TargetCount > 0);
        Assert.Contains("Dual-DOF", optimizer.DualDof, StringComparison.OrdinalIgnoreCase);
        Assert.NotEmpty(editor.ExpansionPreview.DualDofSummary);
        Assert.Contains(editor.ExpansionPreview.DualDofSummary, line => line.Contains("Dual-DOF", StringComparison.OrdinalIgnoreCase));
        var configRow = editor.ExpansionPreview.ConfigRows[0];
        Assert.Contains("Reduce ceria", configRow.Dopings, StringComparison.Ordinal);
        Assert.Contains("priority 0", configRow.Dopings, StringComparison.Ordinal);

        var diagnostic = editor.ExpansionPreview.DiagnosticRows.First(row => row.IsNavigable);
        Mocassin.Core.Diagnostics.ModelPath? navigated = null;
        editor.NavigationRequested += (_, path) => navigated = path;
        Assert.True(editor.ExpansionPreview.ActivateDiagnostic(diagnostic));
        Assert.Equal(diagnostic.Diagnostic.Path, navigated);
        editor.ExpansionPreview.ActivateDiagnosticCommand.Execute(diagnostic);
        Assert.Equal(diagnostic.Diagnostic.Path, navigated);
    }

    private sealed class RecordingBuildTemplateShortcut : IBuildTemplateShortcut
    {
        public bool IsAvailable => true;
        public List<JobTemplateId> Requested { get; } = [];
        public Task<bool> RequestAsync(JobTemplateId templateId)
        {
            Requested.Add(templateId);
            return Task.FromResult(true);
        }
    }

    private sealed class FailingPreviewSource : IJobTemplatePreviewSource
    {
        private readonly IJobTemplatePreviewSource inner;
        public FailingPreviewSource(IJobTemplatePreviewSource inner) => this.inner = inner;
        public LatticePreviewCompilation Compile(Mocassin.Core.Project.Project project, CancellationToken ct) => inner.Compile(project, ct);
        public JobTemplateSummary Describe(Mocassin.Core.Project.Project project, JobTemplate template) => inner.Describe(project, template);
        public JobTemplateSettingsHints ResolveSettingsHints(Mocassin.Core.Project.Project project, JobCollection collection, JobConfig? config = null) => inner.ResolveSettingsHints(project, collection, config);
        public JobTemplatePreview? TryCreatePreview(Mocassin.Core.Project.Project project, LatticePreviewCompilation compilation, JobTemplate template, CancellationToken ct, out ImmutableArray<Diagnostic> diagnostics)
        {
            diagnostics = [new Diagnostic("JOB012", DiagnosticSeverity.Error, "Compensation failed.")];
            return null;
        }
        public LatticePreview? TryCreateConfigPreview(Mocassin.Core.Project.Project project, LatticePreviewCompilation compilation, JobConfigId configId, LatticeRequest request, ImmutableArray<DopingValue> dopings, out ImmutableArray<Diagnostic> diagnostics) => inner.TryCreateConfigPreview(project, compilation, configId, request, dopings, out diagnostics);
        public int ResolvePositionCount(LatticePreviewCompilation compilation) => inner.ResolvePositionCount(compilation);
        public ModelStatistics? TryCreateStatistics(Mocassin.Core.Project.Project project, ValidationOptions options, out ImmutableArray<Diagnostic> diagnostics, CancellationToken ct = default) => inner.TryCreateStatistics(project, options, out diagnostics, ct);
    }
}
