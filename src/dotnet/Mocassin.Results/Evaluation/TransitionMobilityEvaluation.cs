// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Results.Context;
using Mocassin.Results.Packages;

namespace Mocassin.Results.Evaluation;

/// <summary>Per-global-tracker transition contribution mobility.</summary>
public sealed class TransitionMobilityEvaluation : JobEvaluation<TransitionMobilityResult>
{
    /// <summary>Initializes the transition-mobility evaluation.</summary>
    public TransitionMobilityEvaluation(ResultPackage package, JobQuery query, EvaluationOptions? options = null)
        : base(package, query, options)
    {
    }

    /// <inheritdoc />
    protected override TransitionMobilityResult Evaluate(JobContext job)
    {
        var tracked = EvaluationPhysics.BuildTracked(job);
        var state = EvaluationPhysics.RequirePrimaryState(job);
        var model = job.Model;
        var field = state.Metadata.ElectricFieldVm;
        var time = state.Metadata.SimulatedTimeS;
        var direction = EvaluationPhysics.FieldDirection(state);
        var volume = job.Geometry.SupercellVolumeM3;
        var entries = ImmutableArray.CreateBuilder<TransitionMobilityEntry>();
        var trackerMap = new Dictionary<int, (int Transition, int Particle)>();
        var transitions = model.Transitions;
        for (var collection = 0; collection < transitions.JumpCollections.Length; collection++)
        {
            for (var particle = 0; particle < model.ParticleCount; particle++)
            {
                var index = transitions.GlobalTrackerMapping[collection * model.ParticleCount + particle];
                if (index >= 0 && !trackerMap.ContainsKey(index))
                {
                    trackerMap[index] = (collection, particle);
                }
            }
        }

        foreach (var jump in state.JumpStatistics)
        {
            var trackerIndex = checked((int)jump.GlobalTrackerIndex);
            if (!trackerMap.ContainsKey(trackerIndex))
            {
                trackerMap[trackerIndex] = (checked((int)jump.TransitionIndex), checked((int)jump.ParticleIndex));
            }
        }

        var globalTrackers = state.GlobalTrackers;
        for (var index = 0; index < globalTrackers.Count; index++)
        {
            if (!trackerMap.TryGetValue(index, out var mapping))
            {
                continue;
            }

            var particle = mapping.Particle;
            if (particle <= 0 || particle >= model.ParticleCount)
            {
                continue;
            }

            var vector = globalTrackers[index];
            var cartesian = job.Geometry.ToCartesianMeters(
                new Mocassin.Core.Geometry.Fractional3(vector.X, vector.Y, vector.Z));
            var count = tracked.Counts[particle];
            var mean = count > 0 ? EvaluationPhysics.SafeMultiply(cartesian, count) : null;
            var carrier = EvaluationPhysics.IsCarrier(model, particle);
            var charge = model.ParticleCharges[particle];
            var mobility = carrier ? EvaluationPhysics.MobilityFromMean(mean, direction, field, time, count) : null;
            var density = EvaluationPhysics.Density(count, volume);
            var conductivity = carrier ? MobilityEvaluation.Conductivity(mobility, charge, density) : null;
            entries.Add(new TransitionMobilityEntry(
                index,
                mapping.Transition,
                particle,
                model.ParticleSymbols[particle],
                charge,
                model.ParticleVacancyFlags[particle],
                count,
                EvaluationPhysics.SafeVector(cartesian),
                EvaluationPhysics.NormalizeZero(cartesian.Magnitude),
                mean,
                mobility,
                conductivity));
        }

        return new TransitionMobilityResult(job.Info.JobId, entries.ToImmutable());
    }
}
