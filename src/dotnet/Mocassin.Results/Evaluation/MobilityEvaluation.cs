// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Results.Context;
using Mocassin.Results.Packages;

namespace Mocassin.Results.Evaluation;

/// <summary>Mobility, conductivity, Nernst-Einstein, Haven, sigma_norm, and migration rate evaluation.</summary>
public sealed class MobilityEvaluation : JobEvaluation<MobilityResult>
{
    /// <summary>Initializes the mobility evaluation.</summary>
    public MobilityEvaluation(ResultPackage package, JobQuery query, EvaluationOptions? options = null)
        : base(package, query, options)
    {
    }

    /// <inheritdoc />
    protected override MobilityResult Evaluate(JobContext job)
    {
        var tracked = EvaluationPhysics.BuildTracked(job);
        var state = EvaluationPhysics.RequirePrimaryState(job);
        var global = EvaluationPhysics.BuildGlobalDisplacement(job, state, tracked);
        var field = state.Metadata.ElectricFieldVm;
        var time = state.Metadata.SimulatedTimeS;
        var temperature = state.Metadata.TemperatureK;
        var direction = EvaluationPhysics.FieldDirection(state);
        var model = job.Model;
        var volume = job.Geometry.SupercellVolumeM3;
        var all = new Dictionary<int, MobilityEntry>();
        for (var particle = 1; particle < model.ParticleCount; particle++)
        {
            if (model.ParticleVacancyFlags[particle] && !EvaluationPhysics.IsCarrier(model, particle))
            {
                // Vacancies are still computed for selected rows; compute all non-void species for total guards.
            }

            all[particle] = ComputeSpecies(job, tracked, global, particle, volume, field, time, temperature, direction);
        }

        var selected = EvaluationPhysics.SelectedSpecies(job, tracked, Options);
        var species = ImmutableArray.CreateBuilder<MobilityEntry>(selected.Count);
        foreach (var particle in selected)
        {
            species.Add(all[particle]);
        }

        var total = ComputeTotal(job, tracked, global, all, volume, field, time, temperature, direction);
        return new MobilityResult(job.Info.JobId, species.ToImmutable(), total);
    }

    private static MobilityEntry ComputeSpecies(
        JobContext job,
        TrackedEnsembleData tracked,
        GlobalDisplacementData global,
        int particle,
        double? volume,
        double field,
        double time,
        double temperature,
        Vector3D direction)
    {
        var model = job.Model;
        var count = tracked.Counts[particle];
        var density = EvaluationPhysics.Density(count, volume);
        var mean = count > 0 ? EvaluationPhysics.SafeMultiply(global.Sums[particle], count) : null;
        var carrier = EvaluationPhysics.IsCarrier(model, particle);
        var charge = model.ParticleCharges[particle];
        var mobility = carrier
            ? EvaluationPhysics.MobilityFromMean(mean, direction, field, time, count)
            : null;
        var conductivity = carrier ? Conductivity(mobility, charge, density) : null;
        var dSigma = carrier ? NernstEinstein(conductivity, charge, density, temperature) : null;
        var tracer = NernstEinsteinTracer(tracked, particle, time);
        var haven = Haven(tracer, dSigma);
        var sigmaNorm = carrier ? NormalizedConductivity(mobility, density) : null;
        var migration = count > 0 && time > 0 && double.IsFinite(time)
            ? EvaluationPhysics.SafeDivide(tracked.Mcs[particle], time * count)
            : null;
        return new MobilityEntry(
            EvaluationPhysics.SpeciesEnsemble(particle),
            particle,
            model.ParticleSymbols[particle],
            charge,
            model.ParticleVacancyFlags[particle],
            count,
            density,
            mobility,
            conductivity,
            dSigma,
            haven,
            sigmaNorm,
            migration);
    }

    private static MobilityEntry ComputeTotal(
        JobContext job,
        TrackedEnsembleData tracked,
        GlobalDisplacementData global,
        Dictionary<int, MobilityEntry> species,
        double? volume,
        double field,
        double time,
        double temperature,
        Vector3D direction)
    {
        var model = job.Model;
        var count = tracked.TotalCount;
        var density = EvaluationPhysics.Density(count, volume);
        var mean = count > 0 ? EvaluationPhysics.SafeMultiply(global.TotalSum, count) : null;
        var mobility = EvaluationPhysics.MobilityFromMean(mean, direction, field, time, count);
        var carriers = new List<MobilityEntry>();
        for (var particle = 1; particle < model.ParticleCount; particle++)
        {
            if (EvaluationPhysics.IsCarrier(model, particle))
            {
                carriers.Add(species[particle]);
            }
        }

        double? sigmaTotal = null;
        var trackedCarriers = carriers.Where(entry => entry.N_s > 0).ToList();
        if (trackedCarriers.Count > 0 && double.IsFinite(field) && field > 0 &&
            double.IsFinite(time) && time > 0)
        {
            var sum = 0.0;
            var valid = true;
            foreach (var entry in trackedCarriers)
            {
                if (entry.ConductivitySPerM is { } value && double.IsFinite(value))
                {
                    sum += value;
                }
                else
                {
                    valid = false;
                    break;
                }
            }

            sigmaTotal = valid ? EvaluationPhysics.NormalizeZero(sum) : null;
        }

        double? dSigmaTotal = null;
        if (sigmaTotal is { } totalSigma && temperature > 0 && double.IsFinite(temperature) &&
            volume is { } cellVolume && cellVolume > 0)
        {
            var denominator = 0.0;
            var valid = true;
            foreach (var entry in carriers)
            {
                if (entry.DensityM3 is not { } carrierDensity || !double.IsFinite(carrierDensity))
                {
                    valid = false;
                    break;
                }

                var charge = entry.Charge ?? 0.0;
                var zE = charge * EvaluationPhysics.ElementaryChargeC;
                denominator += carrierDensity * zE * zE;
                if (!double.IsFinite(denominator))
                {
                    valid = false;
                    break;
                }
            }

            if (valid && denominator > 0)
            {
                var kt = EvaluationPhysics.BoltzmannJPerK * temperature;
                dSigmaTotal = EvaluationPhysics.SafeDivide(totalSigma * kt, denominator);
            }
        }

        double? tracerTotal = null;
        if (count > 0 && time > 0 && double.IsFinite(time))
        {
            tracerTotal = EvaluationPhysics.SafeDivide(tracked.TotalRadialSquaredSum / count, 6 * time);
        }

        double? havenTotal = Haven(tracerTotal, dSigmaTotal);
        double? sigmaNormTotal = null;
        if (trackedCarriers.Count > 0 && double.IsFinite(field) && field > 0 &&
            double.IsFinite(time) && time > 0)
        {
            var sum = 0.0;
            var valid = true;
            foreach (var entry in trackedCarriers)
            {
                if (entry.SigmaNormSPerM is { } value && double.IsFinite(value))
                {
                    sum += value;
                }
                else
                {
                    valid = false;
                    break;
                }
            }

            sigmaNormTotal = valid ? EvaluationPhysics.NormalizeZero(sum) : null;
        }

        var migration = count > 0 && time > 0 && double.IsFinite(time)
            ? EvaluationPhysics.SafeDivide(tracked.TotalMcs, time * count)
            : null;
        return new MobilityEntry(
            "total",
            null,
            null,
            null,
            null,
            count,
            density,
            mobility,
            sigmaTotal,
            dSigmaTotal,
            havenTotal,
            sigmaNormTotal,
            migration);
    }

    internal static double? Conductivity(double? mobility, double charge, double? density)
    {
        if (mobility is not { } u || density is not { } n ||
            !double.IsFinite(u) || !double.IsFinite(charge) || charge == 0.0 ||
            !double.IsFinite(n) || n <= 0.0)
        {
            return null;
        }

        return EvaluationPhysics.NormalizeZero(u * charge * n * EvaluationPhysics.ElementaryChargeC);
    }

    internal static double? NernstEinstein(
        double? conductivity,
        double charge,
        double? density,
        double temperature)
    {
        if (conductivity is not { } sigma || density is not { } n ||
            !double.IsFinite(sigma) || !double.IsFinite(charge) || charge == 0.0 ||
            !double.IsFinite(n) || n <= 0.0 || !double.IsFinite(temperature) || temperature <= 0.0)
        {
            return null;
        }

        var zE = charge * EvaluationPhysics.ElementaryChargeC;
        var denominator = n * zE * zE;
        var kt = EvaluationPhysics.BoltzmannJPerK * temperature;
        if (!double.IsFinite(denominator) || denominator <= 0.0 || !double.IsFinite(kt) || kt <= 0.0)
        {
            return null;
        }

        return EvaluationPhysics.SafeDivide(sigma * kt, denominator);
    }

    internal static double? NernstEinsteinTracer(
        TrackedEnsembleData tracked,
        int particle,
        double time)
    {
        if (tracked.Counts[particle] <= 0 || !double.IsFinite(time) || time <= 0.0)
        {
            return null;
        }

        var msd = tracked.RadialSquaredSums[particle] / tracked.Counts[particle];
        return EvaluationPhysics.SafeDivide(msd, 6 * time);
    }

    internal static double? NormalizedConductivity(double? mobility, double? density)
    {
        if (mobility is not { } u || density is not { } n ||
            !double.IsFinite(u) || !double.IsFinite(n) || n <= 0.0)
        {
            return null;
        }

        return EvaluationPhysics.NormalizeZero(u * 1.0 * n * EvaluationPhysics.ElementaryChargeC);
    }

    internal static double? Haven(double? tracer, double? dSigma)
    {
        if (tracer is not { } d || dSigma is not { } ds ||
            !double.IsFinite(d) || !double.IsFinite(ds) || ds == 0.0)
        {
            return null;
        }

        return EvaluationPhysics.SafeDivide(d, ds);
    }
}
