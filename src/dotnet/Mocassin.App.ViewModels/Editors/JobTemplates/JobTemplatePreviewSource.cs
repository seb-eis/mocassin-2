// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;
using Mocassin.Packages.Jobs;
using Mocassin.Packages.Jobs.Preview;
using Mocassin.Packages.Projects.Validation;
using Project = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.JobTemplates;

/// <summary>
/// Production adapter over the Packages workspace service and shared statistics service.
/// </summary>
internal sealed class JobTemplatePreviewSource : IJobTemplatePreviewSource
{
    private readonly JobTemplateWorkspaceService service;
    private readonly ModelStatisticsService statistics;

    public JobTemplatePreviewSource(JobTemplateWorkspaceService service, ModelStatisticsService statistics)
    {
        this.service = service ?? throw new ArgumentNullException(nameof(service));
        this.statistics = statistics ?? throw new ArgumentNullException(nameof(statistics));
    }

    public LatticePreviewCompilation Compile(Project project, CancellationToken cancellationToken) =>
        service.Compile(project, cancellationToken);

    public JobTemplateSummary Describe(Project project, JobTemplate template) =>
        service.Describe(project, template);

    public JobTemplateSettingsHints ResolveSettingsHints(Project project, JobCollection collection, JobConfig? config = null) =>
        service.ResolveSettingsHints(project, collection, config);

    public JobTemplatePreview? TryCreatePreview(
        Project project,
        LatticePreviewCompilation compilation,
        JobTemplate template,
        CancellationToken cancellationToken,
        out ImmutableArray<Diagnostic> diagnostics) =>
        service.TryCreatePreview(project, compilation, template, cancellationToken, out diagnostics);

    public LatticePreview? TryCreateConfigPreview(
        Project project,
        LatticePreviewCompilation compilation,
        JobConfigId configId,
        LatticeRequest request,
        ImmutableArray<DopingValue> dopings,
        out ImmutableArray<Diagnostic> diagnostics) =>
        service.TryCreateConfigPreview(project, compilation, configId, request, dopings, out diagnostics);

    public int ResolvePositionCount(LatticePreviewCompilation compilation) => compilation.PositionCount;

    public ModelStatistics? TryCreateStatistics(
        Project project,
        ValidationOptions options,
        out ImmutableArray<Diagnostic> diagnostics,
        CancellationToken cancellationToken = default) =>
        statistics.TryCreate(project, options, out diagnostics, cancellationToken);
}
