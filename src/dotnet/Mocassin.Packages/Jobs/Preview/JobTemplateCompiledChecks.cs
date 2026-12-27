// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Mocassin.Compilation.Compiler;
using Mocassin.Compilation.Simulations;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;
using Mocassin.Core.Project;
using Mocassin.Packages.Jobs.Optimization;

namespace Mocassin.Packages.Jobs.Preview;

/// <summary>
/// The owning job-template node of one compiled-bound diagnostic.
/// </summary>
internal enum JobDiagnosticTarget
{
    Template,
    Collection,
    ConfigLattice,
    ConfigDopings,
    ConfigGeneral,
}

/// <summary>
/// One compiled-bound diagnostic with its owner and remap target.
/// </summary>
/// <param name="Diagnostic">The original diagnostic emitted by the shared check.</param>
/// <param name="TemplateId">The owning template.</param>
/// <param name="CollectionId">The owning collection, if any.</param>
/// <param name="ConfigId">The owning configuration, if any.</param>
/// <param name="Target">The owning path/property target.</param>
internal sealed record OwnedJobDiagnostic(
    Diagnostic Diagnostic,
    JobTemplateId TemplateId,
    JobCollectionId? CollectionId,
    JobConfigId? ConfigId,
    JobDiagnosticTarget Target);

/// <summary>
/// Shared compiled-bound job-template checks returning owner-tagged diagnostics.
/// </summary>
/// <remarks>
/// The validation stage projects the original diagnostics unchanged for CLI/build parity; the workspace service
/// remaps each entry to its owning template/collection/configuration path without parsing messages or doping IDs.
/// </remarks>
internal static class JobTemplateCompiledChecks
{
    private const int jobWarningThreshold = 10_000;
    private const int jobHardLimit = 99_999;

    /// <summary>
    /// Runs the compiled-bound checks for one template in collection/config order.
    /// </summary>
    public static ImmutableArray<OwnedJobDiagnostic> Run(
        Project project,
        CompiledModel model,
        JobTemplate template,
        ILatticePreviewService previewService,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(previewService);

        var owned = new List<OwnedJobDiagnostic>();
        var collections = template.Collections is { IsDefault: false } value
            ? value
            : ImmutableArray<JobCollection>.Empty;
        if (collections.Length == 0)
        {
            return [];
        }

        var simulations = IndexSimulations(model);
        var totalJobs = 0L;
        foreach (var collection in collections)
        {
            if (collection is null)
            {
                continue;
            }

            cancellationToken.ThrowIfCancellationRequested();
            simulations.TryGetValue(collection.SimulationId, out var simulation);
            var configs = collection.Configs is { IsDefault: false } configValues
                ? configValues
                : ImmutableArray<JobConfig>.Empty;
            var jobCount = collection.JobCountPerConfig ?? simulation?.Settings.JobCount ?? 0;
            if (jobCount > 0 && configs.Length > 0)
            {
                totalJobs += (long)jobCount * configs.Length;
            }
        }

        var templatePath = new ModelPath("jobTemplate", template.Id.Value, "collections");
        if (totalJobs > jobHardLimit)
        {
            owned.Add(new OwnedJobDiagnostic(
                Error(
                    JobDiagnosticCodes.JobLimitExceeded,
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"The template expands to {totalJobs} jobs; the hard limit is {jobHardLimit}."),
                    templatePath),
                template.Id,
                null,
                null,
                JobDiagnosticTarget.Template));
            return [.. owned];
        }

        if (totalJobs > jobWarningThreshold)
        {
            owned.Add(new OwnedJobDiagnostic(
                Warning(
                    JobDiagnosticCodes.JobCountWarning,
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"The template expands to {totalJobs} jobs; the warning threshold is {jobWarningThreshold}."),
                    templatePath),
                template.Id,
                null,
                null,
                JobDiagnosticTarget.Template));
        }

        foreach (var collection in collections)
        {
            if (collection is null)
            {
                continue;
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (simulations.TryGetValue(collection.SimulationId, out var simulation))
            {
                var optimizers = collection.Optimizers is { IsDefault: false } optimizerValue
                    ? optimizerValue
                    : ImmutableArray<SelectionOptimizer>.Empty;
                if (optimizers.Length > 0)
                {
                    _ = SelectionOptimizerResolver.Resolve(
                        model,
                        simulation,
                        collection.Id,
                        optimizers,
                        out var diagnostics);
                    foreach (var diagnostic in diagnostics)
                    {
                        owned.Add(new OwnedJobDiagnostic(
                            diagnostic,
                            template.Id,
                            collection.Id,
                            null,
                            JobDiagnosticTarget.Collection));
                    }
                }
            }

            var configs = collection.Configs is { IsDefault: false } configValues
                ? configValues
                : ImmutableArray<JobConfig>.Empty;
            foreach (var config in configs)
            {
                if (config is null)
                {
                    continue;
                }

                cancellationToken.ThrowIfCancellationRequested();
                AddLatticeChecks(
                    project,
                    model,
                    template.Id,
                    collection,
                    config,
                    previewService,
                    owned,
                    cancellationToken);
            }
        }

        return [.. owned];
    }

    private static void AddLatticeChecks(
        Project project,
        CompiledModel model,
        JobTemplateId templateId,
        JobCollection collection,
        JobConfig config,
        ILatticePreviewService previewService,
        List<OwnedJobDiagnostic> owned,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var request = config.Lattice;
        if (request is null)
        {
            return;
        }

        var positionCount = model.Structure.PositionCount;
        if (positionCount <= 0)
        {
            throw new InvalidOperationException("The compiled model has no canonical P1 positions.");
        }

        if (request.A is < SupercellGenerator.MinimumCellCount or > SupercellGenerator.MaximumCellCount ||
            request.B is < SupercellGenerator.MinimumCellCount or > SupercellGenerator.MaximumCellCount ||
            request.C is < SupercellGenerator.MinimumCellCount or > SupercellGenerator.MaximumCellCount)
        {
            return;
        }

        var totalPositions = (long)request.A * request.B * request.C * positionCount;
        var path = new ModelPath("jobConfig", config.Id.Value, "lattice");
        if (totalPositions > SupercellGenerator.MaximumPositions)
        {
            owned.Add(new OwnedJobDiagnostic(
                Error(
                    JobDiagnosticCodes.InvalidCellSize,
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"The supercell request ({request.A}, {request.B}, {request.C}) with {positionCount} positions " +
                        $"per cell expands to {totalPositions} positions; the hard limit is " +
                        $"{SupercellGenerator.MaximumPositions}."),
                    path),
                templateId,
                collection.Id,
                config.Id,
                JobDiagnosticTarget.ConfigLattice));
            return;
        }

        if (totalPositions > SupercellGenerator.PositionWarningThreshold)
        {
            owned.Add(new OwnedJobDiagnostic(
                Warning(
                    JobDiagnosticCodes.LargeSupercell,
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"The supercell has {totalPositions} positions; the warning threshold is " +
                        $"{SupercellGenerator.PositionWarningThreshold}."),
                    path),
                templateId,
                collection.Id,
                config.Id,
                JobDiagnosticTarget.ConfigLattice));
        }

        var dopings = config.Dopings is { IsDefault: false } value
            ? value
            : ImmutableArray<DopingValue>.Empty;
        if (dopings.Length == 0)
        {
            return;
        }

        _ = previewService.TryCreatePreview(project, model, request, dopings, out var previewDiagnostics);
        foreach (var diagnostic in previewDiagnostics)
        {
            if (diagnostic.Code is JobDiagnosticCodes.InvalidCellSize or JobDiagnosticCodes.LargeSupercell)
            {
                continue;
            }

            owned.Add(new OwnedJobDiagnostic(
                diagnostic,
                templateId,
                collection.Id,
                config.Id,
                ResolveTarget(diagnostic)));
        }
    }

    internal static JobDiagnosticTarget ResolveTarget(Diagnostic diagnostic)
    {
        var property = diagnostic.Path?.Property ?? string.Empty;
        if (property.EndsWith("latticePreview/lattice", StringComparison.Ordinal))
        {
            return JobDiagnosticTarget.ConfigLattice;
        }

        if (property.EndsWith("latticePreview/dopings", StringComparison.Ordinal))
        {
            return JobDiagnosticTarget.ConfigDopings;
        }

        return diagnostic.Code switch
        {
            JobDiagnosticCodes.InvalidCellSize or JobDiagnosticCodes.LargeSupercell => JobDiagnosticTarget.ConfigLattice,
            JobDiagnosticCodes.InvalidDopingFraction or JobDiagnosticCodes.UnknownDoping
                or JobDiagnosticCodes.UnrealizedDoping or JobDiagnosticCodes.FractionMismatch
                or JobDiagnosticCodes.InvalidCompensation or JobDiagnosticCodes.NonNeutralLattice =>
                JobDiagnosticTarget.ConfigDopings,
            _ => JobDiagnosticTarget.ConfigGeneral,
        };
    }

    private static Dictionary<SimulationId, CompiledSimulation> IndexSimulations(CompiledModel model)
    {
        var simulations = model.Simulations.IsDefault
            ? ImmutableArray<CompiledSimulation>.Empty
            : model.Simulations;
        var lookup = new Dictionary<SimulationId, CompiledSimulation>(simulations.Length);
        foreach (var simulation in simulations)
        {
            if (simulation is not null)
            {
                lookup.TryAdd(simulation.Id, simulation);
            }
        }

        return lookup;
    }

    private static Diagnostic Error(string code, string message, ModelPath path) =>
        new(code, DiagnosticSeverity.Error, message, path, JobDiagnosticCodes.HelpFor(code));

    private static Diagnostic Warning(string code, string message, ModelPath path) =>
        new(code, DiagnosticSeverity.Warning, message, path, JobDiagnosticCodes.HelpFor(code));
}
