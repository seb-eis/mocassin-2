// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Contracts.Results;
using Mocassin.Core.Geometry;
using Mocassin.Results.Context;
using Mocassin.Results.Diagnostics;
using Mocassin.Results.Packages;

namespace Mocassin.Results.Evaluation;

/// <summary>Coordination averaged per reference site and center particle.</summary>
public sealed class CellSiteCoordinationEvaluation : JobEvaluation<CoordinationResult>
{
    /// <summary>Initializes the cell-site coordination evaluation.</summary>
    public CellSiteCoordinationEvaluation(ResultPackage package, JobQuery query, EvaluationOptions? options = null)
        : base(package, query, options)
    {
    }

    /// <inheritdoc />
    protected override CoordinationResult Evaluate(JobContext job) =>
        CoordinationEngine.Evaluate(job, Options, CoordinationAggregation.CellSite);
}

/// <summary>Coordination reported per supercell center position.</summary>
public sealed class LocalSiteCoordinationEvaluation : JobEvaluation<CoordinationResult>
{
    /// <summary>Initializes the local-site coordination evaluation.</summary>
    public LocalSiteCoordinationEvaluation(ResultPackage package, JobQuery query, EvaluationOptions? options = null)
        : base(package, query, options)
    {
    }

    /// <inheritdoc />
    protected override CoordinationResult Evaluate(JobContext job) =>
        CoordinationEngine.Evaluate(job, Options, CoordinationAggregation.Local);
}

internal static class CoordinationEngine
{
    private sealed record Neighbor(double Distance, int TargetParticle);

    private sealed record CenterKey(int? SiteIndex, int? CellA, int? CellB, int? CellC, int? Position, int CenterParticle);

    private sealed class CenterAccumulator(long numberOfCenters, int centerParticle, string symbol)
    {
        public long NumberOfCenters { get; } = numberOfCenters;
        public int CenterParticle { get; } = centerParticle;
        public string Symbol { get; } = symbol;
        public List<Neighbor> Neighbors { get; } = [];
    }

    public static CoordinationResult Evaluate(
        JobContext job,
        EvaluationOptions options,
        CoordinationAggregation mode)
    {
        var state = EvaluationPhysics.RequirePrimaryState(job);
        var geometry = job.Geometry;
        if (!geometry.HasFractionalPositions)
        {
            throw new ResultsException(
                ResultsDiagnosticCodes.MmcfeData,
                $"Job {job.Info.JobId} model has no P1 fractional coordinates; rebuild the package.",
                job.Info.JobId,
                path: null);
        }

        var inverse = geometry.InverseMatrix ?? throw new ResultsException(
            ResultsDiagnosticCodes.MmcfeData,
            $"Job {job.Info.JobId} has an invalid cell matrix.",
            job.Info.JobId,
            path: null);
        var radius = options.Coordination.MaxDistanceAngstrom;
        var tolerance = options.Coordination.DistanceToleranceAngstrom;
        var bounds = new int[3];
        for (var axis = 0; axis < 3; axis++)
        {
            var sum = inverse[0][axis] * inverse[0][axis] +
                      inverse[1][axis] * inverse[1][axis] +
                      inverse[2][axis] * inverse[2][axis];
            var bound = radius * Math.Sqrt(sum);
            if (!double.IsFinite(bound) || bound > int.MaxValue / 4.0)
            {
                throw new ResultsException(
                    ResultsDiagnosticCodes.MmcfeData,
                    $"Job {job.Info.JobId} coordination search bound is not finite.",
                    job.Info.JobId,
                    path: null);
            }

            bounds[axis] = (int)Math.Ceiling(bound) + 1;
        }

        var groups = new Dictionary<CenterKey, CenterAccumulator>();
        var model = job.Model;
        var lattice = state.Lattice.Span;
        var a = geometry.LatticeSize[0];
        var b = geometry.LatticeSize[1];
        var c = geometry.LatticeSize[2];
        var particleCount = model.ParticleCount;
        var positions = new Fractional3[geometry.PositionCount];
        for (var position = 0; position < geometry.PositionCount; position++)
        {
            positions[position] = geometry.PositionFractional(position);
        }

        for (var cellA = 0; cellA < a; cellA++)
        {
            for (var cellB = 0; cellB < b; cellB++)
            {
                for (var cellC = 0; cellC < c; cellC++)
                {
                    for (var position = 0; position < geometry.PositionCount; position++)
                    {
                        var linear = geometry.LinearIndex(cellA, cellB, cellC, position);
                        var centerParticle = lattice[linear];
                        if (centerParticle == 0 || centerParticle >= particleCount)
                        {
                            continue;
                        }

                        if (options.SkipVacancies && model.ParticleVacancyFlags[centerParticle])
                        {
                            continue;
                        }

                        var key = mode == CoordinationAggregation.CellSite
                            ? new CenterKey(model.Positions[position].SiteIndex, null, null, null, null, centerParticle)
                            : new CenterKey(null, cellA, cellB, cellC, position, centerParticle);
                        if (!groups.TryGetValue(key, out var accumulator))
                        {
                            accumulator = new CenterAccumulator(1, centerParticle, model.ParticleSymbols[centerParticle]);
                            groups[key] = accumulator;
                        }
                        else
                        {
                            // A cell-site group accumulates multiple centers; local keys are unique.
                            var next = new CenterAccumulator(accumulator.NumberOfCenters + 1, centerParticle, accumulator.Symbol);
                            next.Neighbors.AddRange(accumulator.Neighbors);
                            accumulator = next;
                            groups[key] = accumulator;
                        }

                        var centerFraction = positions[position];
                        for (var targetPosition = 0; targetPosition < geometry.PositionCount; targetPosition++)
                        {
                            var targetFraction = positions[targetPosition];
                            for (var offsetA = -bounds[0]; offsetA <= bounds[0]; offsetA++)
                            {
                                for (var offsetB = -bounds[1]; offsetB <= bounds[1]; offsetB++)
                                {
                                    for (var offsetC = -bounds[2]; offsetC <= bounds[2]; offsetC++)
                                    {
                                        var delta = new Fractional3(
                                            targetFraction.A + offsetA - centerFraction.A,
                                            targetFraction.B + offsetB - centerFraction.B,
                                            targetFraction.C + offsetC - centerFraction.C);
                                        var distance = geometry.ToCartesianAngstrom(delta).Magnitude;
                                        if (!double.IsFinite(distance) || distance <= 0 || distance > radius)
                                        {
                                            continue;
                                        }

                                        var targetCellA = Mod(cellA + offsetA, a);
                                        var targetCellB = Mod(cellB + offsetB, b);
                                        var targetCellC = Mod(cellC + offsetC, c);
                                        var targetLinear = geometry.LinearIndex(targetCellA, targetCellB, targetCellC, targetPosition);
                                        var targetParticle = lattice[targetLinear];
                                        if (targetParticle == 0 || targetParticle >= particleCount)
                                        {
                                            continue;
                                        }

                                        if (options.SkipVacancies && model.ParticleVacancyFlags[targetParticle])
                                        {
                                            continue;
                                        }

                                        accumulator.Neighbors.Add(new Neighbor(distance, targetParticle));
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }

        var entries = new List<CoordinationEntry>();
        foreach (var pair in groups.OrderBy(static item => item.Key.SiteIndex)
                     .ThenBy(static item => item.Key.CellA)
                     .ThenBy(static item => item.Key.CellB)
                     .ThenBy(static item => item.Key.CellC)
                     .ThenBy(static item => item.Key.Position)
                     .ThenBy(static item => item.Key.CenterParticle))
        {
            if (entries.Count >= options.MaxEntriesPerJob)
            {
                throw new ResultsException(
                    ResultsDiagnosticCodes.EvaluationLimit,
                    $"Job {job.Info.JobId} coordination has more than {options.MaxEntriesPerJob} entries.",
                    job.Info.JobId,
                    path: null);
            }

            entries.Add(BuildEntry(job, pair.Key, pair.Value, tolerance));
        }

        return new CoordinationResult(job.Info.JobId, [.. entries]);
    }

    private static CoordinationEntry BuildEntry(
        JobContext job,
        CenterKey key,
        CenterAccumulator accumulator,
        double tolerance)
    {
        var ordered = accumulator.Neighbors.OrderBy(static neighbor => neighbor.Distance).ToList();
        var shells = new List<CoordinationShell>();
        var speciesTotals = new Dictionary<int, int>();
        foreach (var neighbor in ordered)
        {
            speciesTotals[neighbor.TargetParticle] = speciesTotals.GetValueOrDefault(neighbor.TargetParticle) + 1;
        }

        var index = 0;
        while (index < ordered.Count)
        {
            var anchor = ordered[index].Distance;
            var end = index;
            while (end + 1 < ordered.Count && ordered[end + 1].Distance - anchor <= tolerance)
            {
                end++;
            }

            var slice = ordered.GetRange(index, end - index + 1);
            var meanDistance = slice.Average(static item => item.Distance) / 1.0;
            var species = new Dictionary<int, int>();
            foreach (var item in slice)
            {
                species[item.TargetParticle] = species.GetValueOrDefault(item.TargetParticle) + 1;
            }

            var centerDivisor = (double)accumulator.NumberOfCenters;
            var speciesCounts = species.OrderBy(static item => item.Key)
                .Select(item => new CoordinationSpeciesCount(
                    item.Key,
                    job.Model.ParticleSymbols[item.Key],
                    item.Value / centerDivisor))
                .ToImmutableArray();
            shells.Add(new CoordinationShell(
                index == 0 ? 0 : shells.Count,
                meanDistance,
                slice.Count / centerDivisor,
                speciesCounts));
            index = end + 1;
        }

        var totalSpecies = speciesTotals.OrderBy(static item => item.Key)
            .Select(item => new CoordinationSpeciesCount(
                item.Key,
                job.Model.ParticleSymbols[item.Key],
                item.Value / (double)accumulator.NumberOfCenters))
            .ToImmutableArray();
        return new CoordinationEntry(
            key.SiteIndex,
            key.CellA,
            key.CellB,
            key.CellC,
            key.Position,
            accumulator.CenterParticle,
            accumulator.Symbol,
            accumulator.NumberOfCenters,
            ordered.Count / (double)accumulator.NumberOfCenters,
            [.. shells],
            totalSpecies);
    }

    private static int Mod(int value, int modulus)
    {
        var result = value % modulus;
        return result < 0 ? result + modulus : result;
    }
}
