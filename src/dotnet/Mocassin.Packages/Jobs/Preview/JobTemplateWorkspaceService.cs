// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Mocassin.Compilation.Compiler;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;
using Mocassin.Core.Model.Simulations;
using Mocassin.Core.Project;
using Mocassin.Packages.Build;
using Mocassin.Packages.Build.Internal;
using Mocassin.Packages.Projects;

namespace Mocassin.Packages.Jobs.Preview;

/// <summary>
/// The authoring seam for job templates: model-only compile, summary/settings hints, shared expansion preview with
/// owner-aware diagnostics, staged config preview, and the advisory package-size estimate.
/// </summary>
public sealed class JobTemplateWorkspaceService
{
    private readonly ILatticePreviewService previewService;

    /// <summary>
    /// Initializes the service over the shared preview service.
    /// </summary>
    /// <param name="previewService">The shared preview service; null uses a new production service.</param>
    public JobTemplateWorkspaceService(ILatticePreviewService? previewService = null)
    {
        this.previewService = previewService ?? new LatticePreviewService();
    }

    /// <summary>
    /// Validates and compiles the model-only snapshot of one project.
    /// </summary>
    /// <param name="project">The project snapshot.</param>
    /// <param name="cancellationToken">Cancels compilation.</param>
    /// <returns>The opaque compilation handle and diagnostics.</returns>
    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "The approved workspace seam is an injectable instance service.")]
    public LatticePreviewCompilation Compile(Project project, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        cancellationToken.ThrowIfCancellationRequested();
        var snapshot = project with
        {
            Parameterizations = [],
            JobTemplates = [],
            BuildTemplates = [],
        };
        var validation = ProjectValidationService.Validate(snapshot);
        if (validation.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
        {
            return LatticePreviewCompilation.Failed(validation);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var result = new ModelCompiler().Compile(snapshot, cancellationToken: cancellationToken);
        if (!result.IsSuccess || result.Model is null)
        {
            return LatticePreviewCompilation.Failed(result.Diagnostics);
        }

        var diagnostics = new DiagnosticBag(result.Diagnostics);
        diagnostics.AddRange(validation.Where(static diagnostic => diagnostic.Severity != DiagnosticSeverity.Error));
        return new LatticePreviewCompilation(
            result.Report.ModelSignature,
            ProjectHasher.Compute(project),
            diagnostics.Sorted)
        {
            Model = result.Model,
            PositionCount = result.Model.Structure.PositionCount,
        };
    }

    /// <summary>
    /// Resolves the effective authored settings hints from simulation → collection base → config overrides.
    /// </summary>
    /// <param name="project">The project snapshot.</param>
    /// <param name="collection">The collection.</param>
    /// <param name="config">The optional configuration overrides.</param>
    /// <returns>The effective values and seed source.</returns>
    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "The approved workspace seam is an injectable instance service.")]
    public JobTemplateSettingsHints ResolveSettingsHints(
        Project project,
        JobCollection collection,
        JobConfig? config = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(collection);
        var simulation = FindSimulation(project, collection.SimulationId);
        if (simulation is null)
        {
            return new JobTemplateSettingsHints(
                SimulationKind.Kmc,
                ResolveLayer(null, collection.BaseSettings, config?.Overrides),
                ResolveSeedSource(project, collection, null));
        }

        var simulationLayer = ToSimulationLayer(simulation);
        return new JobTemplateSettingsHints(
            simulation.Kind,
            ResolveLayer(simulationLayer, collection.BaseSettings, config?.Overrides),
            ResolveSeedSource(project, collection, simulation));
    }

    /// <summary>
    /// Describes one template without compiling.
    /// </summary>
    /// <param name="project">The project snapshot.</param>
    /// <param name="template">The template.</param>
    /// <returns>The authored summary and structural diagnostics.</returns>
    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "The approved workspace seam is an injectable instance service.")]
    public JobTemplateSummary Describe(Project project, JobTemplate template)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(template);
        var diagnostics = GetOwnedStructuralDiagnostics(project, template);
        var collections = template.Collections is { IsDefault: false } authored
            ? authored
            : ImmutableArray<JobCollection>.Empty;
        var collectionSummaries = ImmutableArray.CreateBuilder<JobCollectionSummary>();
        long totalJobs = 0;
        var configCount = 0;
        foreach (var collection in collections)
        {
            if (collection is null)
            {
                continue;
            }

            var simulation = FindSimulation(project, collection.SimulationId);
            var configs = collection.Configs is { IsDefault: false } configValues
                ? configValues
                : ImmutableArray<JobConfig>.Empty;
            var jobCount = collection.JobCountPerConfig ?? simulation?.JobCount;
            var validJobCount = jobCount is >= 1 and <= 1_000 ? jobCount : null;
            var configSummaries = ImmutableArray.CreateBuilder<JobConfigSummary>();
            foreach (var config in configs)
            {
                if (config is null)
                {
                    continue;
                }

                configSummaries.Add(new JobConfigSummary(config.Id, config.Name, config.Lattice, validJobCount));
                if (validJobCount is { } count)
                {
                    totalJobs += count;
                }
            }

            configCount += configSummaries.Count;
            if (validJobCount is { } effective && configSummaries.Count > 0)
            {
                // totalJobs already counted per config above.
                _ = effective;
            }

            collectionSummaries.Add(new JobCollectionSummary(
                collection.Id,
                collection.Name,
                collection.SimulationId,
                simulation?.Name,
                simulation?.Kind,
                validJobCount,
                configSummaries.ToImmutable()));
        }

        return new JobTemplateSummary(
            template.Id,
            template.Name,
            collectionSummaries.Count,
            configCount,
            totalJobs,
            collectionSummaries.ToImmutable(),
            diagnostics);
    }

    /// <summary>
    /// Creates the owner-attributed job-expansion preview of one template.
    /// </summary>
    /// <param name="project">The project snapshot.</param>
    /// <param name="compilation">The successful model-only compilation handle.</param>
    /// <param name="template">The selected template.</param>
    /// <param name="cancellationToken">Cancels preview work.</param>
    /// <param name="diagnostics">The owner-remapped diagnostics (warnings on success, errors on failure).</param>
    /// <returns>The preview, or null on any validation/expansion/preview error.</returns>
    public JobTemplatePreview? TryCreatePreview(
        Project project,
        LatticePreviewCompilation compilation,
        JobTemplate template,
        CancellationToken cancellationToken,
        out ImmutableArray<Diagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(compilation);
        ArgumentNullException.ThrowIfNull(template);
        cancellationToken.ThrowIfCancellationRequested();
        if (compilation.Model is not { } model)
        {
            diagnostics = compilation.Diagnostics;
            return null;
        }

        var collected = new List<Diagnostic>();
        var structural = GetOwnedStructuralDiagnostics(project, template);
        collected.AddRange(structural);
        if (structural.Any(static item => item.Severity == DiagnosticSeverity.Error))
        {
            diagnostics = Merge(collected);
            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();
        var compiled = JobTemplateCompiledChecks.Run(
            project,
            model,
            template,
            previewService,
            cancellationToken);
        foreach (var owned in compiled)
        {
            collected.Add(RemapOwnedDiagnostic(owned, template.Id));
        }

        if (collected.Any(static item => item.Severity == DiagnosticSeverity.Error))
        {
            diagnostics = Merge(collected);
            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();
        var expansion = JobTemplateExpander.Expand(project, model, template);
        foreach (var diagnostic in expansion.Diagnostics)
        {
            collected.Add(diagnostic);
        }

        if (!expansion.IsSuccess)
        {
            diagnostics = Merge(collected);
            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();
        var options = new BuildOptions();
        var previewResult = BuildPreviewBuilder.Build(
            project,
            model,
            template,
            expansion.Jobs,
            previewService,
            options,
            cancellationToken);
        if (previewResult.Preview is null)
        {
            collected.AddRange(previewResult.Diagnostics);
            diagnostics = Merge(collected);
            return null;
        }

        var build = previewResult.Preview;
        var ranges = BuildConfigRanges(template, expansion.Jobs);
        var estimate = EstimatePackageBytes(build);
        diagnostics = Merge(collected);
        if (diagnostics.Any(static item => item.Severity == DiagnosticSeverity.Error))
        {
            return null;
        }

        return new JobTemplatePreview(template.Id, build, ranges, estimate);
    }

    /// <summary>
    /// Creates a staged configuration lattice/doping preview with diagnostics remapped to the config paths.
    /// </summary>
    /// <param name="project">The project snapshot.</param>
    /// <param name="compilation">The successful model-only compilation handle.</param>
    /// <param name="configId">The owning configuration id for diagnostic paths.</param>
    /// <param name="request">The staged lattice request.</param>
    /// <param name="dopings">The staged doping values.</param>
    /// <param name="diagnostics">The remapped diagnostics.</param>
    /// <returns>The preview, or null on invalid data/failed compilation.</returns>
    public LatticePreview? TryCreateConfigPreview(
        Project project,
        LatticePreviewCompilation compilation,
        JobConfigId configId,
        LatticeRequest request,
        ImmutableArray<DopingValue> dopings,
        out ImmutableArray<Diagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(compilation);
        ArgumentNullException.ThrowIfNull(request);
        if (compilation.Model is not { } model)
        {
            diagnostics = compilation.Diagnostics;
            return null;
        }

        var preview = previewService.TryCreatePreview(project, model, request, dopings, out var raw);
        diagnostics = raw.IsDefaultOrEmpty
            ? ImmutableArray<Diagnostic>.Empty
            : [.. raw.Select(diagnostic => RemapDiagnostic(diagnostic, configId))];
        return preview;
    }

    /// <summary>
    /// Computes the advisory variable job/lattice package-size estimate from a preview.
    /// </summary>
    /// <param name="preview">The build preview.</param>
    /// <returns>The saturated long estimate.</returns>
    public static long EstimatePackageBytes(BuildPreview preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        try
        {
            checked
            {
                long bytes = 64L;
                bytes += 512L * preview.Collections.Length;
                foreach (var collection in preview.Collections)
                {
                    bytes += 1024L * collection.Configs.Length;
                    foreach (var config in collection.Configs)
                    {
                        bytes += (long)config.JobCount * ((long)config.PositionCount + 256L);
                    }
                }

                return bytes;
            }
        }
        catch (OverflowException)
        {
            return long.MaxValue;
        }
    }

    private static ImmutableArray<Diagnostic> GetOwnedStructuralDiagnostics(
        Project project,
        JobTemplate template)
    {
        var snapshot = project with
        {
            Parameterizations = [],
            JobTemplates = [template],
            BuildTemplates = [],
        };
        var all = ProjectValidator.Validate(snapshot);
        var collections = template.Collections is { IsDefault: false } authoredCollections
            ? authoredCollections
            : ImmutableArray<JobCollection>.Empty;
        var collectionIds = new HashSet<Guid>(
            collections
            .Where(static collection => collection is not null)
            .Select(static collection => collection.Id.Value));
        var configIds = new HashSet<Guid>(
            collections
            .Where(static collection => collection is not null && collection.Configs is { IsDefaultOrEmpty: false })
            .SelectMany(static collection => collection.Configs!.Value)
            .Where(static config => config is not null)
            .Select(static config => config.Id.Value));
        var filtered = new List<Diagnostic>();
        foreach (var diagnostic in all)
        {
            var path = diagnostic.Path;
            if (path is null)
            {
                continue;
            }

            var isOwned = path.Domain switch
            {
                "jobTemplate" => path.ObjectId == template.Id.Value,
                "jobCollection" => collectionIds.Contains(path.ObjectId),
                "jobConfig" => configIds.Contains(path.ObjectId),
                _ => false,
            };
            if (isOwned)
            {
                filtered.Add(diagnostic);
            }
        }

        return Merge(filtered);
    }

    private static Diagnostic RemapOwnedDiagnostic(OwnedJobDiagnostic owned, JobTemplateId templateId)
    {
        var targetPath = owned.Target switch
        {
            JobDiagnosticTarget.Template => new ModelPath(
                "jobTemplate",
                (owned.TemplateId == default ? templateId : owned.TemplateId).Value,
                owned.Diagnostic.Path?.Property ?? "collections"),
            JobDiagnosticTarget.Collection => new ModelPath(
                "jobCollection",
                owned.CollectionId?.Value ?? Guid.Empty,
                owned.Diagnostic.Path?.Property ?? "selectionOptimizers"),
            JobDiagnosticTarget.ConfigLattice => new ModelPath(
                "jobConfig",
                owned.ConfigId?.Value ?? Guid.Empty,
                "lattice"),
            JobDiagnosticTarget.ConfigDopings => new ModelPath(
                "jobConfig",
                owned.ConfigId?.Value ?? Guid.Empty,
                "dopings"),
            _ => new ModelPath(
                "jobConfig",
                owned.ConfigId?.Value ?? Guid.Empty,
                owned.Diagnostic.Path?.Property),
        };
        return CopyDiagnostic(owned.Diagnostic, targetPath);
    }

    private static Diagnostic RemapDiagnostic(Diagnostic diagnostic, JobConfigId configId)
    {
        var target = JobTemplateCompiledChecks.ResolveTarget(diagnostic);
        var property = target switch
        {
            JobDiagnosticTarget.ConfigLattice => "lattice",
            JobDiagnosticTarget.ConfigDopings => "dopings",
            JobDiagnosticTarget.ConfigGeneral => diagnostic.Path?.Property,
            _ => diagnostic.Path?.Property,
        };
        return CopyDiagnostic(diagnostic, new ModelPath("jobConfig", configId.Value, property));
    }

    private static Diagnostic CopyDiagnostic(Diagnostic diagnostic, ModelPath path) =>
        new(
            diagnostic.Code,
            diagnostic.Severity,
            diagnostic.Message,
            path,
            diagnostic.Hint,
            diagnostic.Related);

    private static ImmutableArray<Diagnostic> Merge(IEnumerable<Diagnostic> diagnostics)
    {
        var bag = new DiagnosticBag();
        bag.AddRange(diagnostics);
        var seen = new HashSet<(string Code, ModelPath? Path, string Message)>();
        var builder = ImmutableArray.CreateBuilder<Diagnostic>();
        foreach (var diagnostic in bag.Sorted)
        {
            if (seen.Add((diagnostic.Code, diagnostic.Path, diagnostic.Message)))
            {
                builder.Add(diagnostic);
            }
        }

        return builder.ToImmutable();
    }

    private static ImmutableArray<JobTemplateConfigRange> BuildConfigRanges(
        JobTemplate template,
        ImmutableArray<JobDescriptor> jobs)
    {
        var collections = template.Collections is { IsDefault: false } authored
            ? authored
            : ImmutableArray<JobCollection>.Empty;
        var result = ImmutableArray.CreateBuilder<JobTemplateConfigRange>();
        for (var collectionIndex = 0; collectionIndex < collections.Length; collectionIndex++)
        {
            var collection = collections[collectionIndex];
            if (collection is null || collection.Configs is not { IsDefaultOrEmpty: false } configs)
            {
                continue;
            }

            for (var configIndex = 0; configIndex < configs.Length; configIndex++)
            {
                var config = configs[configIndex];
                if (config is null)
                {
                    continue;
                }

                var selected = jobs.Where(job =>
                    job.CollectionIndex == collectionIndex && job.ConfigIndex == configIndex).ToArray();
                var first = selected.Length == 0 ? 0 : selected.Min(static job => job.JobId);
                var last = selected.Length == 0 ? 0 : selected.Max(static job => job.JobId);
                result.Add(new JobTemplateConfigRange(
                    collection.Id,
                    config.Id,
                    selected.Length,
                    first,
                    last));
            }
        }

        return result.ToImmutable();
    }

    private static JobSettings ResolveLayer(
        JobSettings? simulation,
        JobSettings? baseSettings,
        JobSettings? overrides)
    {
        var extensions = overrides?.Extensions ?? baseSettings?.Extensions ?? simulation?.Extensions;
        return new JobSettings
        {
            TemperatureK = overrides?.TemperatureK ?? baseSettings?.TemperatureK ?? simulation?.TemperatureK,
            TargetMcsp = overrides?.TargetMcsp ?? baseSettings?.TargetMcsp ?? simulation?.TargetMcsp,
            WriteOutCount = overrides?.WriteOutCount ?? baseSettings?.WriteOutCount ?? simulation?.WriteOutCount,
            TimeLimitSeconds = overrides?.TimeLimitSeconds ?? baseSettings?.TimeLimitSeconds ?? simulation?.TimeLimitSeconds,
            MinSuccessRate = overrides?.MinSuccessRate ?? baseSettings?.MinSuccessRate ?? simulation?.MinSuccessRate,
            Flags = overrides?.Flags ?? baseSettings?.Flags ?? simulation?.Flags,
            Instruction = overrides?.Instruction ?? baseSettings?.Instruction ?? simulation?.Instruction,
            PreRunMcsp = overrides?.PreRunMcsp ?? baseSettings?.PreRunMcsp ?? simulation?.PreRunMcsp,
            ElectricFieldModulusVm = overrides?.ElectricFieldModulusVm ?? baseSettings?.ElectricFieldModulusVm ??
                simulation?.ElectricFieldModulusVm,
            ElectricFieldDirection = overrides?.ElectricFieldDirection ?? baseSettings?.ElectricFieldDirection ??
                simulation?.ElectricFieldDirection,
            NormalizationEnergyEv = overrides?.NormalizationEnergyEv ?? baseSettings?.NormalizationEnergyEv ??
                simulation?.NormalizationEnergyEv,
            MaxAttemptFrequencyHz = overrides?.MaxAttemptFrequencyHz ?? baseSettings?.MaxAttemptFrequencyHz ??
                simulation?.MaxAttemptFrequencyHz,
            BreakTolerance = overrides?.BreakTolerance ?? baseSettings?.BreakTolerance ?? simulation?.BreakTolerance,
            BreakSampleLengthMcsp = overrides?.BreakSampleLengthMcsp ?? baseSettings?.BreakSampleLengthMcsp ??
                simulation?.BreakSampleLengthMcsp,
            BreakSampleIntervalMcsp = overrides?.BreakSampleIntervalMcsp ?? baseSettings?.BreakSampleIntervalMcsp ??
                simulation?.BreakSampleIntervalMcsp,
            ResultSampleMcsp = overrides?.ResultSampleMcsp ?? baseSettings?.ResultSampleMcsp ?? simulation?.ResultSampleMcsp,
            Extensions = extensions,
        };
    }

    private static JobSettings ToSimulationLayer(Simulation simulation)
    {
        var layer = new JobSettings
        {
            TemperatureK = simulation.TemperatureK,
            TargetMcsp = simulation.TargetMcsp,
            WriteOutCount = simulation.WriteOutCount,
            TimeLimitSeconds = simulation.TimeLimitSeconds,
            MinSuccessRate = simulation.MinSuccessRate,
            Flags = simulation.Flags,
            Instruction = simulation.Instruction,
        };
        if (simulation is KineticSimulation kinetic)
        {
            return layer with
            {
                PreRunMcsp = kinetic.PreRunMcsp,
                ElectricFieldModulusVm = kinetic.ElectricFieldModulusVm,
                ElectricFieldDirection = kinetic.ElectricFieldDirection,
                NormalizationEnergyEv = kinetic.NormalizationEnergyEv,
                MaxAttemptFrequencyHz = kinetic.MaxAttemptFrequencyHz,
            };
        }

        var metropolis = (MetropolisSimulation)simulation;
        return layer with
        {
            BreakTolerance = metropolis.BreakTolerance,
            BreakSampleLengthMcsp = metropolis.BreakSampleLengthMcsp,
            BreakSampleIntervalMcsp = metropolis.BreakSampleIntervalMcsp,
            ResultSampleMcsp = metropolis.ResultSampleMcsp,
        };
    }

    private static string ResolveSeedSource(Project project, JobCollection collection, Simulation? simulation)
    {
        if (!string.IsNullOrEmpty(collection.RngSeed))
        {
            return "collection";
        }

        if (simulation is not null && !string.IsNullOrEmpty(simulation.RngSeed))
        {
            return "simulation";
        }

        return "project";
    }

    private static Simulation? FindSimulation(Project project, SimulationId id)
    {
        if (project.Model.Simulations.IsDefault)
        {
            return null;
        }

        return project.Model.Simulations.FirstOrDefault(candidate => candidate is not null && candidate.Id == id);
    }
}
