// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Model.Jobs;
using Mocassin.Core.Project;
using Mocassin.Packages.Jobs;
using Mocassin.Packages.Jobs.Preview;

namespace Mocassin.Packages.Projects.Validation;

/// <summary>
/// Runs the compiled-bound job-template checks in the <see cref="ValidationStage.Build"/> stage.
/// </summary>
/// <remarks>
/// The Core <c>JobTemplateValidator</c> owns the structural rules that do not need a compiled model.
/// This stage delegates to the shared <see cref="JobTemplateCompiledChecks"/> helper and emits the original flat
/// diagnostics and paths used by CLI/build validation. The job-template workspace uses the same helper to attribute and
/// remap diagnostics to their owning configuration.
/// </remarks>
public sealed class JobTemplateValidationStage : IValidationStage
{
    private readonly ILatticePreviewService previewService;

    /// <summary>
    /// Initializes the stage with the production preview service.
    /// </summary>
    public JobTemplateValidationStage()
        : this(new LatticePreviewService())
    {
    }

    /// <summary>
    /// Initializes the stage with an explicit lattice-preview service.
    /// </summary>
    /// <param name="previewService">The service that evaluates the doping outcomes on the compiled model.</param>
    /// <exception cref="ArgumentNullException"><paramref name="previewService"/> is <see langword="null"/>.</exception>
    public JobTemplateValidationStage(ILatticePreviewService previewService)
    {
        ArgumentNullException.ThrowIfNull(previewService);
        this.previewService = previewService;
    }

    /// <inheritdoc />
    public ValidationStage Stage => ValidationStage.Build;

    /// <inheritdoc />
    public ImmutableArray<Diagnostic> Validate(ValidationContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.CompiledModel is null)
        {
            return [];
        }

        var project = context.Project;
        var model = context.CompiledModel;
        var bag = new DiagnosticBag();
        bag.AddRange(ProjectValidator.Validate(project));

        var templates = project.JobTemplates.IsDefault
            ? ImmutableArray<JobTemplate>.Empty
            : project.JobTemplates;
        foreach (var template in templates)
        {
            if (template is null)
            {
                continue;
            }

            cancellationToken.ThrowIfCancellationRequested();
            foreach (var owned in JobTemplateCompiledChecks.Run(
                         project,
                         model,
                         template,
                         previewService,
                         cancellationToken))
            {
                bag.Add(owned.Diagnostic);
            }
        }

        return bag.Sorted;
    }
}
