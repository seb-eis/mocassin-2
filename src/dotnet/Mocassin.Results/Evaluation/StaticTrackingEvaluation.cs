// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Contracts.Results;
using Mocassin.Results.Context;
using Mocassin.Results.Diagnostics;
using Mocassin.Results.Packages;

namespace Mocassin.Results.Evaluation;

/// <summary>Local velocity from static trackers.</summary>
public sealed class StaticTrackingEvaluation : JobEvaluation<StaticTrackingResult>
{
    /// <summary>Initializes the static-tracking evaluation.</summary>
    public StaticTrackingEvaluation(ResultPackage package, JobQuery query, EvaluationOptions? options = null)
        : base(package, query, options)
    {
    }

    /// <inheritdoc />
    protected override StaticTrackingResult Evaluate(JobContext job)
    {
        var state = EvaluationPhysics.RequirePrimaryState(job);
        var model = job.Model;
        var transitions = model.Transitions;
        var geometry = job.Geometry;
        var particleCount = model.ParticleCount;
        var staticPerCell = checked(geometry.PositionCount * (particleCount - 1));
        var cells = checked(geometry.LatticeSize[0] * geometry.LatticeSize[1] * geometry.LatticeSize[2]);
        var time = state.Metadata.SimulatedTimeS;
        var trackers = state.StaticTrackers;
        var entries = ImmutableArray.CreateBuilder<StaticTrackerEntry>();
        var count = 0L;
        for (var cell = 0; cell < cells; cell++)
        {
            var cellC = cell % geometry.LatticeSize[2];
            var cellRest = cell / geometry.LatticeSize[2];
            var cellB = cellRest % geometry.LatticeSize[1];
            var cellA = cellRest / geometry.LatticeSize[1];
            for (var position = 0; position < geometry.PositionCount; position++)
            {
                for (var particle = 1; particle < particleCount; particle++)
                {
                    var mappingIndex = position * particleCount + particle;
                    if (mappingIndex < 0 || mappingIndex >= transitions.StaticTrackerMapping.Length)
                    {
                        continue;
                    }

                    var offset = transitions.StaticTrackerMapping[mappingIndex];
                    if (offset < 0)
                    {
                        continue;
                    }

                    var trackerIndex = cell * staticPerCell + offset;
                    if (trackerIndex < 0 || trackerIndex >= trackers.Count)
                    {
                        continue;
                    }

                    if (++count > Options.MaxEntriesPerJob)
                    {
                        throw new ResultsException(
                            ResultsDiagnosticCodes.EvaluationLimit,
                            $"Job {job.Info.JobId} static tracking has more than {Options.MaxEntriesPerJob} entries.",
                            job.Info.JobId,
                            path: null);
                    }

                    var vector = trackers[trackerIndex];
                    var fractional = EvaluationPhysics.NormalizeZero(new Vector3D(vector.X, vector.Y, vector.Z)) ?? default;
                    Vector3D? velocity = null;
                    double? speed = null;
                    if (double.IsFinite(time) && time > 0)
                    {
                        var cartesian = geometry.ToCartesianMeters(
                            new Mocassin.Core.Geometry.Fractional3(vector.X, vector.Y, vector.Z));
                        var v = new Vector3D(cartesian.X / time, cartesian.Y / time, cartesian.Z / time);
                        velocity = EvaluationPhysics.NormalizeZero(v);
                        speed = EvaluationPhysics.NormalizeZero(v.Magnitude);
                    }

                    entries.Add(new StaticTrackerEntry(
                        trackerIndex,
                        cellA,
                        cellB,
                        cellC,
                        position,
                        particle,
                        model.ParticleSymbols[particle],
                        model.ParticleCharges[particle],
                        model.ParticleVacancyFlags[particle],
                        fractional,
                        velocity,
                        speed));
                }
            }
        }

        entries.Sort(static (left, right) => left.TrackerIndex.CompareTo(right.TrackerIndex));
        return new StaticTrackingResult(job.Info.JobId, entries.ToImmutable());
    }
}
