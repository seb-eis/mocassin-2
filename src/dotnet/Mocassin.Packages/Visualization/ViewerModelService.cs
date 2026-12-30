// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Mocassin.Compilation.Compiler;
using Mocassin.Compilation.Structure;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Jobs;
using Mocassin.Core.Model.Structure;
using Mocassin.Core.Project;
using Mocassin.Packages.Jobs;
using Mocassin.Packages.Parameterization;
using Mocassin.Packages.Projects;
using static Mocassin.Packages.Visualization.ViewerOccupancyRequest;

namespace Mocassin.Packages.Visualization;

/// <summary>
/// Read-only compiled and parameterized viewer snapshot service. It never mutates the project or package format.
/// </summary>
/// <remarks>
/// The service validates a model-only copy of the project (excluding parameterization, job-template, build-template,
/// and view-settings failures from gating), compiles the model, applies the selected parameterization template
/// independently, and derives the requested occupancy through the shared job expander or preview generator. Every
/// returned array is deterministic, and failures are reported through diagnostics/warnings while preserving the
/// compiled model snapshot where possible.
/// </remarks>
public sealed class ViewerModelService
{
    /// <summary>
    /// Builds a viewer snapshot for one request.
    /// </summary>
    /// <param name="request">The immutable project snapshot, optional parameterization template id, and occupancy source.</param>
    /// <param name="cancellationToken">The cancellation token observed during validation, compilation, and generation.</param>
    /// <returns>
    /// The snapshot result containing the compiled model, optional energy overlay, occupancy lattice, sorted
    /// diagnostics, non-gating warnings, and fallback flags. A requested occupancy that cannot be generated reports
    /// <see cref="ViewerModelResult.UsesDefaultOccupancy"/>, applies the default building block, and returns its
    /// materialized default lattice snapshot.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="request"/>, its project, or its occupancy source is <see langword="null"/>.
    /// </exception>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "The viewer snapshot service is an injectable instance service.")]
    public ViewerModelResult Create(ViewerModelRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Project);
        ArgumentNullException.ThrowIfNull(request.Occupancy);
        cancellationToken.ThrowIfCancellationRequested();

        var project = request.Project;
        var modelSnapshot = project with
        {
            Parameterizations = [],
            JobTemplates = [],
            BuildTemplates = [],
            ViewSettings = ViewSettings.Default,
        };
        var validation = ProjectValidationService.Validate(modelSnapshot);
        var modelDiagnostics = validation
            .Where(static diagnostic =>
                diagnostic.Path is null ||
                !string.Equals(diagnostic.Path.Domain, "project", StringComparison.Ordinal))
            .ToImmutableArray();
        var diagnostics = ImmutableArray.CreateBuilder<Diagnostic>();
        diagnostics.AddRange(validation);
        var warnings = validation
            .Where(static diagnostic =>
                diagnostic.Path is not null &&
                string.Equals(diagnostic.Path.Domain, "project", StringComparison.Ordinal))
            .Select(static diagnostic => diagnostic.Message)
            .Concat(validation
                .Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Warning)
                .Select(static diagnostic => diagnostic.Message))
            .ToList();

        var gating = modelDiagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        if (gating)
        {
            return new ViewerModelResult(
                null,
                null,
                null,
                Sorted(diagnostics),
                [.. warnings.Distinct(StringComparer.Ordinal)],
                false,
                false,
                request.Occupancy is not Default);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var compilation = new ModelCompiler().Compile(project, cancellationToken: cancellationToken);
        diagnostics.AddRange(compilation.Diagnostics);
        if (!compilation.IsSuccess || compilation.Model is null)
        {
            warnings.AddRange(compilation.Diagnostics
                .Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Warning)
                .Select(static diagnostic => diagnostic.Message));
            return new ViewerModelResult(
                null,
                null,
                null,
                Sorted(diagnostics),
                [.. warnings.Distinct(StringComparer.Ordinal)],
                false,
                false,
                request.Occupancy is not Default);
        }

        var compiled = compilation.Model;
        var snapshot = BuildSnapshot(project, compiled);
        var energy = BuildEnergy(project, compiled, request.ParameterizationTemplateId, diagnostics, warnings, cancellationToken);
        var lattice = BuildLattice(project, compiled, snapshot, request.Occupancy, diagnostics, warnings, cancellationToken);
        var usesDefault = request.Occupancy is not Default && lattice is null;
        if (usesDefault)
        {
            warnings.Add("The requested occupancy could not be generated; the default building block applies.");
            lattice = DefaultLattice(project, compiled, snapshot);
        }

        return new ViewerModelResult(
            snapshot,
            energy,
            lattice,
            Sorted(diagnostics),
            [.. warnings.Distinct(StringComparer.Ordinal)],
            true,
            energy is not null,
            usesDefault);
    }

    private static ViewerModelSnapshot BuildSnapshot(Project project, CompiledModel compiled)
    {
        var structure = compiled.Structure;
        var particles = compiled.Particles.Particles
            .Select(static particle => new ViewerParticleSnapshot(
                particle.Index,
                particle.Id,
                particle.Name,
                particle.Symbol,
                particle.ChargeElementary))
            .ToImmutableArray();
        var sites = structure.Sites
            .Select(static site => new ViewerSiteSnapshot(
                site.Index,
                site.Id,
                site.Name,
                site.Fractional,
                site.Stability,
                site.ParticleSetId,
                site.PositionIndices.IsDefault ? [] : site.PositionIndices))
            .ToImmutableArray();
        var positions = structure.Positions
            .Select(static position => new ViewerPositionSnapshot(
                position.P,
                position.Fractional,
                position.Cartesian,
                position.SiteIndex,
                position.SiteId,
                position.Stability))
            .ToImmutableArray();
        var pairs = compiled.Energy.PairGeometries
            .Select(static pair => new ViewerPairGeometrySnapshot(
                pair.GeometryId,
                pair.EnergyId,
                pair.PairTableIndex,
                pair.CenterSiteId,
                pair.CenterP,
                pair.PartnerSiteId,
                pair.PartnerP,
                pair.Offset,
                pair.DistanceAngstrom,
                pair.IsChiral,
                pair.ChiralPartnerGeometryId))
            .ToImmutableArray();
        var clusters = compiled.Energy.ClusterTables
            .Select(static cluster => new ViewerClusterSnapshot(
                cluster.Index,
                cluster.ClusterEnergyId,
                cluster.ClusterId,
                cluster.CenterSiteIndex,
                cluster.CenterP,
                cluster.SitePIndices.IsDefault ? [] : cluster.SitePIndices,
                cluster.GeometryEncodings.IsDefault ? [] : cluster.GeometryEncodings)
            {
                Occupations = cluster.Occupations.IsDefault
                    ? []
                    : cluster.Occupations.Select(static occupation => new ViewerClusterOccupationSnapshot(
                        occupation.CanonicalCode,
                        occupation.CanonicalTuple,
                        occupation.Expansions.IsDefault
                            ? []
                            : occupation.Expansions.Select(static expansion => expansion.OccupationCode).ToImmutableArray())).ToImmutableArray(),
            })
            .ToImmutableArray();
        return new ViewerModelSnapshot(
            project.Metadata.ProjectId,
            ProjectHasher.Compute(project),
            compiled.ModelSignature,
            structure.CellVectors.IsDefault ? [] : structure.CellVectors,
            structure.CellVolumeAngstrom3,
            particles,
            sites,
            positions,
            pairs,
            clusters);
    }

    private static ViewerEnergySnapshot? BuildEnergy(
        Project project,
        CompiledModel compiled,
        Guid? templateId,
        ImmutableArray<Diagnostic>.Builder diagnostics,
        List<string> warnings,
        CancellationToken cancellationToken)
    {
        ParameterizationTemplate? template = null;
        if (templateId is { } id)
        {
            template = project.Parameterizations.FirstOrDefault(candidate => candidate is not null && candidate.Id.Value == id);
            if (template is null)
            {
                diagnostics.Add(new Diagnostic(
                    ProjectDiagnosticCodes.UnknownReference,
                    DiagnosticSeverity.Error,
                    $"Parameterization template '{id:D}' does not exist; energy overlay unavailable.",
                    new ModelPath("parameterization", id, "id")));
                warnings.Add($"Parameterization template '{id:D}' does not exist; energy overlay unavailable.");
                return null;
            }
        }

        var apply = new ParameterizationService().Apply(project, compiled, template, cancellationToken: cancellationToken);
        diagnostics.AddRange(apply.Diagnostics);
        warnings.AddRange(apply.Diagnostics
            .Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Warning)
            .Select(static diagnostic => diagnostic.Message));
        if (!apply.IsSuccess || apply.Model is null)
        {
            warnings.Add("The selected parameterization could not be applied; energy overlay unavailable.");
            return null;
        }

        var values = apply.Model.Values;
        var pairTables = compiled.Energy.PairTables
            .Select(table => new ViewerPairEnergyTable(
                table.Index,
                table.EnergyId,
                table.ParticleCount,
                table.Index < values.PairTables.Length
                    ? values.PairTables[table.Index]
                    : ImmutableArray<double>.Empty))
            .ToImmutableArray();
        var clusterTables = compiled.Energy.ClusterTables
            .Select(table => new ViewerClusterEnergyTable(
                table.Index,
                table.ClusterEnergyId,
                table.ClusterId,
                table.Index < values.GroupSets.Length
                    ? values.GroupSets[table.Index]
                    : ImmutableArray<double>.Empty))
            .ToImmutableArray();
        var energyValues = pairTables
            .SelectMany(static table => table.Values)
            .Concat(clusterTables.SelectMany(static table => table.Values))
            .Concat(values.SiteEnergies.IsDefault ? [] : values.SiteEnergies)
            .Where(static value => double.IsFinite(value))
            .ToArray();
        var minimum = energyValues.Length == 0 ? 0.0 : energyValues.Min();
        var maximum = energyValues.Length == 0 ? 0.0 : energyValues.Max();
        return new ViewerEnergySnapshot(
            template?.Id.Value,
            template?.Name,
            template?.ModelSignature,
            apply.Model.Signature,
            pairTables,
            clusterTables,
            values.SiteEnergies.IsDefault ? [] : values.SiteEnergies,
            values.TransitionRuleFrequencies.IsDefault ? [] : values.TransitionRuleFrequencies,
            minimum,
            maximum);
    }

    private static ViewerLatticeSnapshot? BuildLattice(
        Project project,
        CompiledModel compiled,
        ViewerModelSnapshot snapshot,
        ViewerOccupancyRequest occupancy,
        ImmutableArray<Diagnostic>.Builder diagnostics,
        List<string> warnings,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        switch (occupancy)
        {
            case Default:
                return DefaultLattice(project, compiled, snapshot);
            case JobLattice request:
                return BuildJobLattice(project, compiled, request, diagnostics, warnings, cancellationToken);
            case PreviewLattice request:
                return BuildPreviewLattice(project, compiled, request, diagnostics, warnings, cancellationToken);
            default:
                diagnostics.Add(new Diagnostic(
                    ProjectDiagnosticCodes.InvalidDocument,
                    DiagnosticSeverity.Error,
                    "Unknown viewer occupancy request.",
                    new ModelPath("project", project.Metadata.ProjectId, "latticePreview")));
                return null;
        }
    }

    private static ViewerLatticeSnapshot DefaultLattice(Project project, CompiledModel compiled, ViewerModelSnapshot snapshot)
    {
        var positions = compiled.Structure.Positions;
        var particles = new byte[positions.Length];
        var defaults = project.DefaultBuildingBlock
            .GroupBy(static entry => entry.SiteId)
            .ToDictionary(static group => group.Key, static group => group.First().ParticleId);
        for (var index = 0; index < positions.Length; index++)
        {
            var position = positions[index];
            if (position.Stability == SiteStability.Unstable)
            {
                particles[index] = (byte)CompiledParticleTable.VoidIndex;
                continue;
            }

            if (defaults.TryGetValue(position.SiteId, out var particleId) &&
                compiled.Particles.TryGetIndex(particleId, out var compiledIndex))
            {
                particles[index] = compiledIndex <= byte.MaxValue ? (byte)compiledIndex : (byte)CompiledParticleTable.VoidIndex;
            }
            else
            {
                particles[index] = (byte)CompiledParticleTable.VoidIndex;
            }
        }

        return new ViewerLatticeSnapshot(
            ViewerOccupancyKind.Default,
            1,
            1,
            1,
            positions.Length,
            [.. particles],
            "Default");
    }

    private static ViewerLatticeSnapshot? BuildJobLattice(
        Project project,
        CompiledModel compiled,
        JobLattice request,
        ImmutableArray<Diagnostic>.Builder diagnostics,
        List<string> warnings,
        CancellationToken cancellationToken)
    {
        var template = project.JobTemplates.FirstOrDefault(candidate => candidate is not null && candidate.Id == request.JobTemplateId);
        if (template is null)
        {
            diagnostics.Add(new Diagnostic(
                ProjectDiagnosticCodes.UnknownReference,
                DiagnosticSeverity.Error,
                $"Job template '{request.JobTemplateId.Value:D}' does not exist.",
                new ModelPath("jobTemplate", request.JobTemplateId.Value, "id")));
            warnings.Add("The selected job template does not exist; default occupancy applies.");
            return null;
        }

        var expansion = JobTemplateExpander.Expand(project, compiled, template);
        diagnostics.AddRange(expansion.Diagnostics);
        if (!expansion.IsSuccess)
        {
            warnings.Add("The selected job template could not be expanded; default occupancy applies.");
            return null;
        }

        var descriptor = expansion.Jobs.FirstOrDefault(job =>
            job.CollectionIndex == request.CollectionIndex &&
            job.ConfigIndex == request.ConfigIndex &&
            job.JobIndex == request.JobIndex);
        if (descriptor is null)
        {
            diagnostics.Add(new Diagnostic(
                ProjectDiagnosticCodes.UnknownReference,
                DiagnosticSeverity.Error,
                "The selected collection/config/job index does not exist in the expanded template.",
                new ModelPath("jobTemplate", request.JobTemplateId.Value, "collections")));
            warnings.Add("The selected job does not exist; default occupancy applies.");
            return null;
        }

        var generated = SupercellGenerator.Generate(project, compiled, descriptor, cancellationToken);
        diagnostics.AddRange(generated.Diagnostics);
        if (!generated.IsSuccess || generated.Lattice is null)
        {
            warnings.Add("The selected job lattice could not be generated; default occupancy applies.");
            return null;
        }

        var lattice = generated.Lattice;
        return new ViewerLatticeSnapshot(
            ViewerOccupancyKind.JobLattice,
            lattice.SizeA,
            lattice.SizeB,
            lattice.SizeC,
            lattice.PositionCount,
            lattice.Particles,
            string.Create(
                CultureInfo.InvariantCulture,
                $"{request.JobTemplateId.Value:D}:{request.CollectionIndex}:{request.ConfigIndex}:{request.JobIndex}"));
    }

    private static ViewerLatticeSnapshot? BuildPreviewLattice(
        Project project,
        CompiledModel compiled,
        PreviewLattice request,
        ImmutableArray<Diagnostic>.Builder diagnostics,
        List<string> warnings,
        CancellationToken cancellationToken)
    {
        var dopings = request.Dopings.IsDefault ? ImmutableArray<DopingValue>.Empty : request.Dopings;
        var generated = SupercellGenerator.Generate(
            project,
            compiled,
            request.Request,
            dopings,
            LatticePreviewSeed.Value.AsSpan(),
            new ModelPath("project", project.Metadata.ProjectId, "latticePreview/lattice"),
            new ModelPath("project", project.Metadata.ProjectId, "latticePreview/dopings"),
            cancellationToken);
        diagnostics.AddRange(generated.Diagnostics);
        if (!generated.IsSuccess || generated.Lattice is null)
        {
            warnings.Add("The preview lattice could not be generated; default occupancy applies.");
            return null;
        }

        var lattice = generated.Lattice;
        return new ViewerLatticeSnapshot(
            ViewerOccupancyKind.PreviewLattice,
            lattice.SizeA,
            lattice.SizeB,
            lattice.SizeC,
            lattice.PositionCount,
            lattice.Particles,
            "Preview");
    }

    private static ImmutableArray<Diagnostic> Sorted(ImmutableArray<Diagnostic>.Builder diagnostics) =>
        [.. diagnostics
            .Distinct()
            .OrderByDescending(static diagnostic => diagnostic.Severity)
            .ThenBy(static diagnostic => diagnostic.Code, StringComparer.Ordinal)
            .ThenBy(static diagnostic => diagnostic.Path?.ToString(), StringComparer.Ordinal)
            .ThenBy(static diagnostic => diagnostic.Message, StringComparer.Ordinal)];
}
