// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors.JobTemplates;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;
using Mocassin.Packages.Jobs;
using Mocassin.Packages.Jobs.Preview;
using Mocassin.Packages.Projects.Validation;
using Mocassin.Symmetry.Energy;
using Mocassin.Symmetry.Structure;
using Mocassin.Symmetry.Transitions;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.Tests.Editors.JobTemplates;

internal static class JobTemplateTestSupport
{
    public static IJobTemplatePreviewSource RealSource() =>
        new JobTemplatePreviewSource(
            new JobTemplateWorkspaceService(new LatticePreviewService()),
            new ModelStatisticsService(
                new StructurePreviewService(),
                new EnergyPreviewService(),
                new TransitionPreviewService()));

    public static Task<ProjectWorkspaceEntry> LoadJobSampleAsync() =>
        ProjectFixtures.LoadAsync("samples", "jobs", "ceria-temperature-sweep.mocprj");

    public static JobTemplateEditorViewModel Editor(
        ProjectWorkspaceEntry entry,
        IJobTemplatePreviewSource? source = null,
        IBuildTemplateShortcut? shortcut = null,
        Action? openProblems = null,
        ManualTimeProvider? clock = null)
    {
        var editor = new JobTemplateEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            source ?? RealSource(),
            new ProjectModelHasher(),
            new InlineUiDispatcher(),
            clock ?? new ManualTimeProvider(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero)),
            shortcut ?? new UnavailableBuildTemplateShortcut(),
            openProblems);
        return editor;
    }

    public static JobTemplateEditorViewModel Editor(
        ProjectSession session,
        IJobTemplatePreviewSource? source = null,
        IBuildTemplateShortcut? shortcut = null,
        Action? openProblems = null,
        ManualTimeProvider? clock = null)
    {
        return new JobTemplateEditorViewModel(
            session,
            new ShellRegionsViewModel(),
            source ?? RealSource(),
            new ProjectModelHasher(),
            new InlineUiDispatcher(),
            clock ?? new ManualTimeProvider(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero)),
            shortcut ?? new UnavailableBuildTemplateShortcut(),
            openProblems);
    }

    public static ProjectSession Standalone(ProjectModel project, string path) =>
        ProjectSession.CreateStandalone(project, path);
}

internal sealed class ScriptedJobTemplatePreviewSource : IJobTemplatePreviewSource
{
    private readonly IJobTemplatePreviewSource inner;

    public ScriptedJobTemplatePreviewSource(IJobTemplatePreviewSource inner) => this.inner = inner;

    public Func<Mocassin.Core.Project.Project, CancellationToken, LatticePreviewCompilation>? CompileFactory { get; set; }

    public Func<Mocassin.Core.Project.Project, LatticePreviewCompilation, JobTemplate, CancellationToken, (JobTemplatePreview? Preview, ImmutableArray<Mocassin.Core.Diagnostics.Diagnostic> Diagnostics)>? PreviewFactory { get; set; }

    public LatticePreviewCompilation Compile(Mocassin.Core.Project.Project project, CancellationToken cancellationToken) =>
        CompileFactory?.Invoke(project, cancellationToken) ?? inner.Compile(project, cancellationToken);

    public JobTemplateSummary Describe(Mocassin.Core.Project.Project project, JobTemplate template) =>
        inner.Describe(project, template);

    public JobTemplateSettingsHints ResolveSettingsHints(
        Mocassin.Core.Project.Project project,
        JobCollection collection,
        JobConfig? config = null) =>
        inner.ResolveSettingsHints(project, collection, config);

    public JobTemplatePreview? TryCreatePreview(
        Mocassin.Core.Project.Project project,
        LatticePreviewCompilation compilation,
        JobTemplate template,
        CancellationToken cancellationToken,
        out ImmutableArray<Mocassin.Core.Diagnostics.Diagnostic> diagnostics)
    {
        PreviewCallCount++;
        if (PreviewFactory is null)
        {
            return inner.TryCreatePreview(project, compilation, template, cancellationToken, out diagnostics);
        }

        var (preview, values) = PreviewFactory(project, compilation, template, cancellationToken);
        diagnostics = values;
        return preview;
    }

    public LatticePreview? TryCreateConfigPreview(
        Mocassin.Core.Project.Project project,
        LatticePreviewCompilation compilation,
        JobConfigId configId,
        LatticeRequest request,
        ImmutableArray<DopingValue> dopings,
        out ImmutableArray<Mocassin.Core.Diagnostics.Diagnostic> diagnostics)
    {
        ConfigPreviewCallCount++;
        return inner.TryCreateConfigPreview(project, compilation, configId, request, dopings, out diagnostics);
    }

    public int ResolvePositionCount(LatticePreviewCompilation compilation) =>
        inner.ResolvePositionCount(compilation);

    public int PreviewCallCount { get; private set; }

    public int ConfigPreviewCallCount { get; private set; }

    public ModelStatistics? TryCreateStatistics(
        Mocassin.Core.Project.Project project,
        ValidationOptions options,
        out ImmutableArray<Mocassin.Core.Diagnostics.Diagnostic> diagnostics,
        CancellationToken cancellationToken = default) =>
        inner.TryCreateStatistics(project, options, out diagnostics, cancellationToken);
}
