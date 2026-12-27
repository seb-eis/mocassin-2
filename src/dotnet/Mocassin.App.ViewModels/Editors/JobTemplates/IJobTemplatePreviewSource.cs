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
/// App-local seam over the Packages job-template workspace service and shared statistics service.
/// </summary>
internal interface IJobTemplatePreviewSource
{
    public LatticePreviewCompilation Compile(Project project, CancellationToken cancellationToken);

    public JobTemplateSummary Describe(Project project, JobTemplate template);

    public JobTemplateSettingsHints ResolveSettingsHints(Project project, JobCollection collection, JobConfig? config = null);

    public JobTemplatePreview? TryCreatePreview(
        Project project,
        LatticePreviewCompilation compilation,
        JobTemplate template,
        CancellationToken cancellationToken,
        out ImmutableArray<Diagnostic> diagnostics);

    public LatticePreview? TryCreateConfigPreview(
        Project project,
        LatticePreviewCompilation compilation,
        JobConfigId configId,
        LatticeRequest request,
        ImmutableArray<DopingValue> dopings,
        out ImmutableArray<Diagnostic> diagnostics);

    public int ResolvePositionCount(LatticePreviewCompilation compilation);

    public ModelStatistics? TryCreateStatistics(
        Project project,
        ValidationOptions options,
        out ImmutableArray<Diagnostic> diagnostics,
        CancellationToken cancellationToken = default);
}
