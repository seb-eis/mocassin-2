// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Dialogs;
using Mocassin.App.ViewModels.Editors.Lattice.Preview;
using Mocassin.App.ViewModels.Editors.Parameterization;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Compilation.Compiler;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Particles;
using Mocassin.Core.Model.Transitions;
using Mocassin.Core.Project;
using Mocassin.Core.Units;
using Mocassin.Packages.Parameterization;
using Mocassin.Packages.Projects;

namespace Mocassin.App.Tests.Editors.Parameterization;

/// <summary>
/// Shared real workspace wiring for the parameterization App tests: real service/source, real compiler through
/// the service, and only UI/OS boundaries, clocks, and configurable source hooks as doubles.
/// </summary>
internal static class ParameterizationTestSupport
{
    public static Task<ProjectWorkspaceEntry> LoadCeriaAsync() => ProjectFixtures.LoadCeriaAsync();

    public static Task<ProjectWorkspaceEntry> LoadCeriaParametersAsync() =>
        ProjectFixtures.LoadAsync("samples", "parameterizations", "ceria-parameters.mocprj");

    public static Task<ProjectWorkspaceEntry> LoadCeriaKmcAsync() =>
        ProjectFixtures.LoadAsync("samples", "simulations", "ceria-kmc.mocprj");

    public static async Task<ProjectWorkspaceEntry> LoadChiralParametersAsync()
    {
        var loaded = await ProjectFixtures.LoadAsync("tests", "contracts", "project-chiral-p4mm.mocprj");
        var extraParticle = new Particle(
            ParticleId.New(),
            "P1",
            "P1",
            new ChargeElementary(0.0),
            false);
        var particleSet = loaded.Project.Model.ParticleSets.Single();
        var project = loaded.Project with
        {
            Model = loaded.Project.Model with
            {
                Particles = [.. loaded.Project.Model.Particles, extraParticle],
                ParticleSets =
                [
                    particleSet with { ParticleIds = [.. particleSet.ParticleIds, extraParticle.Id] },
                ],
            },
        };
        var compilation = new ModelCompiler().Compile(project);
        if (!compilation.IsSuccess)
        {
            throw new InvalidOperationException(
                string.Join(Environment.NewLine, compilation.Diagnostics.Select(static item => item.ToString())));
        }

        var template = new ParameterizationFactory().Create(
            project,
            compilation.Model!,
            new ParameterizationTemplateOptions
            {
                Name = "Chiral parameters",
                CreatedUtc = DateTimeOffset.UnixEpoch,
            }).Template;
        return Standalone(project with { Parameterizations = [template] });
    }

    public static Task<ProjectWorkspaceEntry> LoadBuildTemplateFixtureAsync() =>
        ProjectFixtures.LoadAsync("tests", "contracts", "project-parameterization-warning.mocprj");

    public static Task<ProjectWorkspaceEntry> LoadJobSampleAsync() =>
        ProjectFixtures.LoadAsync("tests", "contracts", "project-job-templates-populated.mocprj");

    public static ProjectStoreOptions Options(long maxDocumentBytes = 0) =>
        maxDocumentBytes > 0
            ? new ProjectStoreOptions { ValidateOnLoad = false, MaxDocumentBytes = maxDocumentBytes }
            : new ProjectStoreOptions { ValidateOnLoad = false };

    public static IParameterizationWorkspaceSource RealSource(ProjectStoreOptions? options = null)
    {
        var effective = options ?? Options();
        return new ParameterizationWorkspaceSource(
            new ParameterizationWorkspaceService(effective),
            new ParameterizationTemplateExchange(effective));
    }

    public static ParameterizationWorkspaceEditorViewModel Create(
        ProjectSession session,
        IParameterizationWorkspaceSource? source = null,
        IClipboardService? clipboard = null,
        IStorageService? storage = null,
        IDialogService? dialogs = null,
        IUiDispatcher? dispatcher = null,
        TimeProvider? clock = null,
        IProjectModelHasher? hasher = null,
        Action? openProblems = null) =>
        new(
            session,
            new ShellRegionsViewModel(),
            source ?? RealSource(),
            clipboard ?? new RecordingClipboardService(),
            storage ?? new FakeStorageService(),
            dialogs ?? new RecordingDialogService(),
            dispatcher ?? new InlineUiDispatcher(),
            hasher ?? new ProjectModelHasher(),
            clock ?? new ManualTimeProvider(),
            openProblems);

    public static ParameterizationWorkspaceEditorViewModel Create(
        ProjectWorkspaceEntry entry,
        IParameterizationWorkspaceSource? source = null,
        IClipboardService? clipboard = null,
        IStorageService? storage = null,
        IDialogService? dialogs = null,
        IUiDispatcher? dispatcher = null,
        TimeProvider? clock = null,
        Action? openProblems = null) =>
        Create(entry.Session, source, clipboard, storage, dialogs, dispatcher, clock, openProblems: openProblems);

    public static ProjectWorkspaceEntry Standalone(
        Project project,
        bool isReadOnly = false,
        ValidationResultOverride? validation = null)
    {
        var session = validation is null
            ? ProjectSession.CreateStandalone(project, "test.mocprj", isReadOnly: isReadOnly)
            : ProjectSession.CreateFromLoad(
                new ProjectLoadResult(project, validation.Diagnostics),
                "test.mocprj",
                null,
                isReadOnly,
                null,
                new Mocassin.Packages.Projects.Validation.ProjectValidationPipeline());
        return new ProjectWorkspaceEntry(session);
    }

    public static async Task CompileAsync(ParameterizationWorkspaceEditorViewModel workspace)
    {
        await workspace.CompileCommand.ExecuteAsync(null);
        if (!workspace.IsCompiled)
        {
            throw new InvalidOperationException(
                $"Compile did not succeed: {workspace.CompileStatusText} {workspace.CompileDiagnosticsText}");
        }
    }

    public static ParameterizationTemplateDetailViewModel RequireDetail(
        ParameterizationWorkspaceEditorViewModel workspace,
        Guid templateId)
    {
        if (workspace.FindTemplate(templateId) is null)
        {
            throw new InvalidOperationException($"Template {templateId:D} does not exist.");
        }

        if (!workspace.RequestSelection(templateId))
        {
            throw new InvalidOperationException($"Could not select template {templateId:D}.");
        }

        return (ParameterizationTemplateDetailViewModel)workspace.Detail!;
    }

    public static async Task<ParameterizationTemplate> CreateCompiledTemplateAsync(
        ProjectWorkspaceEntry entry,
        ParameterizationWorkspaceEditorViewModel workspace)
    {
        await CompileAsync(workspace);
        await AddAsync(workspace);
        var created = workspace.SelectedTemplate ?? throw new InvalidOperationException("Add did not select a template.");
        return created;
    }

    public static Task AddAsync(ParameterizationWorkspaceEditorViewModel workspace) =>
        ((IAsyncRelayCommand)workspace.AddCommand).ExecuteAsync(null);

    public static Task DuplicateAsync(ParameterizationWorkspaceEditorViewModel workspace) =>
        ((IAsyncRelayCommand)workspace.DuplicateCommand).ExecuteAsync(null);

    public static string? FindFirstError(IEnumerable<Diagnostic> diagnostics) =>
        diagnostics.FirstOrDefault(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)?.Message;

    internal sealed record ValidationResultOverride(ImmutableArray<Diagnostic> Diagnostics);

    /// <summary>
    /// A real-source wrapper with configurable hooks and call counters for compile/cancellation and preflight
    /// tests. Every unconfigured operation delegates to the real workspace source.
    /// </summary>
    internal sealed class ConfigurableWorkspaceSource : IParameterizationWorkspaceSource
    {
        private readonly IParameterizationWorkspaceSource inner;

        public ConfigurableWorkspaceSource(IParameterizationWorkspaceSource? inner = null)
        {
            this.inner = inner ?? RealSource();
        }

        public Func<Project, CancellationToken, ParameterizationWorkspaceCompilation>? CompileHandler { get; set; }

        public Func<Project, ParameterizationTemplateOptions, CancellationToken, ParameterizationWorkspaceCreationResult>? CreateTemplateHandler { get; set; }

        public Func<Project, ParameterizationId?, CancellationToken, ImmutableArray<Diagnostic>>? ValidateDocumentSizeHandler { get; set; }

        public Func<Project, ParameterizationWorkspaceCompilation, ParameterizationTemplate, ImmutableArray<ParameterizationGroupSetCatalogEntry>>? DescribeGroupSetsHandler { get; set; }

        public Func<Project, ParameterizationWorkspaceCompilation, ParameterizationTemplate, string, int, int, ParameterizationGroupSlotPage>? GetGroupSetSlotsHandler { get; set; }

        public Func<Project, long>? MeasureDocumentBytesHandler { get; set; }

        public Func<Project, ParameterizationWorkspaceCompilation, ParameterizationTemplate, ParameterizationSummary>? SummaryHandler { get; set; }

        public Func<Project, ParameterizationWorkspaceCompilation, ParameterizationTemplate, ImmutableArray<Diagnostic>, ParameterizationWorkspaceReport>? InspectHandler { get; set; }

        public Func<Project, ParameterizationWorkspaceCompilation, ParameterizationTemplate, CancellationToken, ParameterizationTemplateEditResult>? FillUnsetDefaultsHandler { get; set; }

        public int CompileCalls { get; private set; }

        public int MeasureCalls { get; private set; }

        public int ValidateSizeCalls { get; private set; }

        public long MaxDocumentBytes => inner.MaxDocumentBytes;

        public ParameterizationWorkspaceCompilation Compile(Project project, CancellationToken cancellationToken = default)
        {
            CompileCalls++;
            return CompileHandler is not null
                ? CompileHandler(project, cancellationToken)
                : inner.Compile(project, cancellationToken);
        }

        public ParameterizationWorkspaceCreationResult CreateTemplate(
            Project project,
            ParameterizationTemplateOptions options,
            CancellationToken cancellationToken = default) =>
            CreateTemplateHandler is not null
                ? CreateTemplateHandler(project, options, cancellationToken)
                : inner.CreateTemplate(project, options, cancellationToken);

        public ParameterizationSummary DescribeSummary(
            Project project,
            ParameterizationWorkspaceCompilation compilation,
            ParameterizationTemplate template,
            CancellationToken cancellationToken = default) =>
            SummaryHandler is not null
                ? SummaryHandler(project, compilation, template)
                : inner.DescribeSummary(project, compilation, template, cancellationToken);

        public ImmutableArray<Diagnostic> ValidateTemplate(
            Project project,
            ParameterizationWorkspaceCompilation compilation,
            ParameterizationTemplate template,
            ParameterizationOptions? options = null,
            CancellationToken cancellationToken = default) =>
            inner.ValidateTemplate(project, compilation, template, options, cancellationToken);

        public ParameterizationWorkspaceReport Inspect(
            Project project,
            ParameterizationWorkspaceCompilation compilation,
            ParameterizationTemplate template,
            ImmutableArray<Diagnostic> retainedRebaseDiagnostics = default,
            CancellationToken cancellationToken = default) =>
            InspectHandler is not null
                ? InspectHandler(project, compilation, template, retainedRebaseDiagnostics)
                : inner.Inspect(project, compilation, template, retainedRebaseDiagnostics, cancellationToken);

        public ImmutableArray<ParameterizationPairSetCatalogEntry> DescribePairSets(
            Project project,
            ParameterizationWorkspaceCompilation compilation,
            ParameterizationTemplate template) =>
            inner.DescribePairSets(project, compilation, template);

        public ParameterizationPairSetSlots GetPairSetSlots(
            Project project,
            ParameterizationWorkspaceCompilation compilation,
            ParameterizationTemplate template,
            ParameterizationValueKind kind,
            string energyId) =>
            inner.GetPairSetSlots(project, compilation, template, kind, energyId);

        public ImmutableArray<ParameterizationGroupSetCatalogEntry> DescribeGroupSets(
            Project project,
            ParameterizationWorkspaceCompilation compilation,
            ParameterizationTemplate template) =>
            DescribeGroupSetsHandler is not null
                ? DescribeGroupSetsHandler(project, compilation, template)
                : inner.DescribeGroupSets(project, compilation, template);

        public ParameterizationGroupSlotPage GetGroupSetSlots(
            Project project,
            ParameterizationWorkspaceCompilation compilation,
            ParameterizationTemplate template,
            string clusterEnergyId,
            int offset,
            int count) =>
            GetGroupSetSlotsHandler is not null
                ? GetGroupSetSlotsHandler(project, compilation, template, clusterEnergyId, offset, count)
                : inner.GetGroupSetSlots(project, compilation, template, clusterEnergyId, offset, count);

        public ImmutableArray<ParameterizationRuleSetCatalogEntry> DescribeRuleSets(
            Project project,
            ParameterizationWorkspaceCompilation compilation,
            ParameterizationTemplate template) =>
            inner.DescribeRuleSets(project, compilation, template);

        public ParameterizationRuleSlotPage GetRuleSetSlots(
            Project project,
            ParameterizationWorkspaceCompilation compilation,
            ParameterizationTemplate template,
            TransitionKind transitionKind,
            Guid transitionId,
            int offset,
            int count) =>
            inner.GetRuleSetSlots(project, compilation, template, transitionKind, transitionId, offset, count);

        public ParameterizationDiff Diff(
            Project project,
            ParameterizationWorkspaceCompilation compilation,
            ParameterizationTemplate template,
            CancellationToken cancellationToken = default) =>
            inner.Diff(project, compilation, template, cancellationToken);

        public ParameterizationRebaseResult Rebase(
            Project project,
            ParameterizationWorkspaceCompilation compilation,
            ParameterizationTemplate template,
            ParameterizationRebaseOptions rebaseOptions,
            CancellationToken cancellationToken = default) =>
            inner.Rebase(project, compilation, template, rebaseOptions, cancellationToken);

        public long MeasureDocumentBytes(Project project)
        {
            MeasureCalls++;
            return MeasureDocumentBytesHandler is not null
                ? MeasureDocumentBytesHandler(project)
                : inner.MeasureDocumentBytes(project);
        }

        public ImmutableArray<Diagnostic> ValidateDocumentSize(
            Project candidate,
            ParameterizationId? templateId = null,
            CancellationToken cancellationToken = default)
        {
            ValidateSizeCalls++;
            return ValidateDocumentSizeHandler is not null
                ? ValidateDocumentSizeHandler(candidate, templateId, cancellationToken)
                : inner.ValidateDocumentSize(candidate, templateId, cancellationToken);
        }

        public ParameterizationTemplateEditResult FillUnsetDefaults(
            Project project,
            ParameterizationWorkspaceCompilation compilation,
            ParameterizationTemplate template,
            CancellationToken cancellationToken = default) =>
            FillUnsetDefaultsHandler is not null
                ? FillUnsetDefaultsHandler(project, compilation, template, cancellationToken)
                : inner.FillUnsetDefaults(project, compilation, template, cancellationToken);

        public ParameterizationTextResult Export(Project source, ImmutableArray<ParameterizationId> selectedIds) =>
            inner.Export(source, selectedIds);

        public ParameterizationFragmentImportResult Import(string text, Project current) =>
            inner.Import(text, current);
    }
}
