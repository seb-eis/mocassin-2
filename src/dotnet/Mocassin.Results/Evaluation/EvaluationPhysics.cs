// SPDX-License-Identifier: MIT

using Mocassin.Contracts.Results;
using Mocassin.Core.Geometry;
using Mocassin.Core.Model.Simulations;
using Mocassin.Results.Context;
using Mocassin.Results.Diagnostics;
using Mocassin.Results.State;

namespace Mocassin.Results.Evaluation;

/// <summary>
/// One mobile tracker displacement sample.
/// </summary>
internal sealed record DisplacementSample(int ParticleIndex, Vector3D Displacement);

/// <summary>
/// Tracked ensemble accumulators derived from the live mobile mapping.
/// </summary>
internal sealed class TrackedEnsembleData
{
    public required int ParticleCount { get; init; }
    public required int[] Counts { get; init; }
    public required Vector3D[] Sums { get; init; }
    public required Vector3D[] SquaredSums { get; init; }
    public required double[] RadialSums { get; init; }
    public required double[] RadialSquaredSums { get; init; }
    public required ulong[] Mcs { get; init; }
    public required List<DisplacementSample> Samples { get; init; }
    public required int TotalCount { get; init; }
    public required Vector3D TotalSum { get; init; }
    public required Vector3D TotalSquaredSum { get; init; }
    public required double TotalRadialSum { get; init; }
    public required double TotalRadialSquaredSum { get; init; }
    public required ulong TotalMcs { get; init; }
}

/// <summary>
/// Global-tracker displacement accumulators for each particle species.
/// </summary>
internal sealed class GlobalDisplacementData
{
    public required Vector3D[] Sums { get; init; }
    public required double[] RadialSums { get; init; }
    public required Vector3D TotalSum { get; init; }
    public required double TotalRadialSum { get; init; }
}

/// <summary>
/// Shared constants, tracked-ensemble construction, and guarded scalar physics for evaluations.
/// </summary>
internal static class EvaluationPhysics
{
    public const double ElementaryChargeC = 1.602176634e-19;
    public const double BoltzmannJPerK = 1.380649e-23;
    public const double BoltzmannEvPerK = 8.617333262e-5;
    public const double AngstromToMeter = 1e-10;
    public const double CubicAngstromToM3 = 1e-30;

    public static McsReader RequirePrimaryState(JobContext job)
    {
        return job.PrimaryState ?? throw new ResultsException(
            ResultsDiagnosticCodes.MissingResult,
            $"Job {job.Info.JobId} has no primary state for this evaluation.",
            job.Info.JobId,
            path: null);
    }

    public static bool IsCarrier(ParameterizedModel model, int particle)
    {
        if (particle <= 0 || particle >= model.ParticleCount)
        {
            return false;
        }

        var charge = model.ParticleCharges[particle];
        return !model.ParticleVacancyFlags[particle] && double.IsFinite(charge) && charge != 0.0;
    }

    public static TrackedEnsembleData BuildTracked(JobContext job)
    {
        var state = RequirePrimaryState(job);
        var model = job.Model;
        var particleCount = model.ParticleCount;
        var lattice = state.Lattice.Span;
        var mapping = state.MobileMapping;
        var mobile = state.MobileTrackers;
        var counts = new int[particleCount];
        var sums = new Vector3D[particleCount];
        var squaredSums = new Vector3D[particleCount];
        var radialSums = new double[particleCount];
        var radialSquaredSums = new double[particleCount];
        var mcs = new ulong[particleCount];
        var counters = state.Counters;
        for (var particle = 0; particle < particleCount; particle++)
        {
            mcs[particle] = counters[particle].Success;
        }

        var samples = new List<DisplacementSample>(mapping.Count);
        var totalCount = 0;
        var totalSum = new Vector3D();
        var totalSquaredSum = new Vector3D();
        var totalRadialSum = 0.0;
        var totalRadialSquaredSum = 0.0;
        var sumAcc = new Vector3D[particleCount];
        var sqAcc = new Vector3D[particleCount];
        var radialAcc = new double[particleCount];
        var radialSqAcc = new double[particleCount];
        for (var index = 0; index < mapping.Count; index++)
        {
            var environment = mapping[index];
            if (environment >= lattice.Length)
            {
                continue;
            }

            var particle = lattice[(int)environment];
            if (particle == 0 || particle >= particleCount)
            {
                continue;
            }

            var vector = mobile[index];
            var cartesian = job.Geometry.ToCartesianMeters(new Fractional3(vector.X, vector.Y, vector.Z));
            if (!cartesian.IsFinite)
            {
                continue;
            }

            samples.Add(new DisplacementSample(particle, cartesian));
            counts[particle]++;
            sumAcc[particle] += cartesian;
            sqAcc[particle] += new Vector3D(cartesian.X * cartesian.X, cartesian.Y * cartesian.Y, cartesian.Z * cartesian.Z);
            var length = cartesian.Magnitude;
            radialAcc[particle] += length;
            radialSqAcc[particle] += length * length;
            if (IsCarrier(model, particle))
            {
                totalCount++;
                totalSum += cartesian;
                totalSquaredSum += new Vector3D(cartesian.X * cartesian.X, cartesian.Y * cartesian.Y, cartesian.Z * cartesian.Z);
                totalRadialSum += length;
                totalRadialSquaredSum += length * length;
            }
        }

        for (var particle = 0; particle < particleCount; particle++)
        {
            sums[particle] = sumAcc[particle];
            squaredSums[particle] = sqAcc[particle];
            radialSums[particle] = radialAcc[particle];
            radialSquaredSums[particle] = radialSqAcc[particle];
        }

        var totalMcs = 0UL;
        for (var particle = 1; particle < particleCount; particle++)
        {
            if (IsCarrier(model, particle))
            {
                totalMcs = checked(totalMcs + mcs[particle]);
            }
        }

        return new TrackedEnsembleData
        {
            ParticleCount = particleCount,
            Counts = counts,
            Sums = sums,
            SquaredSums = squaredSums,
            RadialSums = radialSums,
            RadialSquaredSums = radialSquaredSums,
            Mcs = mcs,
            Samples = samples,
            TotalCount = totalCount,
            TotalSum = totalSum,
            TotalSquaredSum = totalSquaredSum,
            TotalRadialSum = totalRadialSum,
            TotalRadialSquaredSum = totalRadialSquaredSum,
            TotalMcs = totalMcs,
        };
    }

    public static GlobalDisplacementData BuildGlobalDisplacement(
        JobContext job,
        McsReader state,
        TrackedEnsembleData tracked)
    {
        var model = job.Model;
        var particleCount = model.ParticleCount;
        var sums = new Vector3D[particleCount];
        var radialSums = new double[particleCount];
        var totalSum = new Vector3D();
        var totalRadialSum = 0.0;
        var trackers = state.GlobalTrackers;
        var trackerParticles = ResolveGlobalTrackerParticles(model, trackers.Count);
        for (var index = 0; index < trackers.Count; index++)
        {
            var particle = trackerParticles[index];
            if (particle <= 0 || particle >= particleCount)
            {
                continue;
            }

            var vector = trackers[index];
            var cartesian = job.Geometry.ToCartesianMeters(new Fractional3(vector.X, vector.Y, vector.Z));
            if (!cartesian.IsFinite)
            {
                continue;
            }

            sums[particle] += cartesian;
            var length = cartesian.Magnitude;
            radialSums[particle] += length;
            if (tracked.Counts[particle] > 0 && IsCarrier(model, particle))
            {
                totalSum += cartesian;
                totalRadialSum += length;
            }
        }

        return new GlobalDisplacementData
        {
            Sums = sums,
            RadialSums = radialSums,
            TotalSum = totalSum,
            TotalRadialSum = totalRadialSum,
        };
    }

    private static int[] ResolveGlobalTrackerParticles(ParameterizedModel model, int trackerCount)
    {
        var particles = new int[trackerCount];
        Array.Fill(particles, -1);
        var transitions = model.Transitions;
        var mapping = transitions.GlobalTrackerMapping;
        var particleCount = model.ParticleCount;
        for (var collection = 0; collection < transitions.JumpCollections.Length; collection++)
        {
            var offset = checked(collection * particleCount);
            if (offset < 0 || offset + particleCount > mapping.Length)
            {
                continue;
            }

            for (var particle = 1; particle < particleCount; particle++)
            {
                var index = mapping[offset + particle];
                if (index < 0 || index >= trackerCount)
                {
                    continue;
                }

                if (particles[index] < 0)
                {
                    particles[index] = particle;
                }
            }
        }

        return particles;
    }

    public static List<int> SelectedSpecies(
        JobContext job,
        TrackedEnsembleData tracked,
        EvaluationOptions options)
    {
        var selected = new List<int>();
        for (var particle = 1; particle < job.Model.ParticleCount; particle++)
        {
            if (options.SkipVacancies && job.Model.ParticleVacancyFlags[particle])
            {
                continue;
            }

            if (!options.YieldImmobile && tracked.Counts[particle] == 0)
            {
                continue;
            }

            selected.Add(particle);
        }

        return selected;
    }

    public static string SpeciesEnsemble(int particle) => $"species:{particle}";

    public static Vector3D? NormalizeZero(Vector3D? value)
    {
        if (value is not { } vector || !vector.IsFinite)
        {
            return null;
        }

        return new Vector3D(
            vector.X == 0.0 ? 0.0 : vector.X,
            vector.Y == 0.0 ? 0.0 : vector.Y,
            vector.Z == 0.0 ? 0.0 : vector.Z);
    }

    public static double? NormalizeZero(double? value) =>
        value is { } number && double.IsFinite(number) ? (number == 0.0 ? 0.0 : number) : null;

    public static Vector3D? SafeMultiply(Vector3D vector, double divisor) =>
        divisor == 0 || !double.IsFinite(divisor) ? null : NormalizeZero(vector * (1.0 / divisor));

    public static Vector3D? SafeVector(Vector3D vector) => NormalizeZero(vector);

    public static double? SafeDivide(double? numerator, double? denominator)
    {
        if (numerator is not { } n || denominator is not { } d || !double.IsFinite(n) || !double.IsFinite(d) || d == 0.0)
        {
            return null;
        }

        return NormalizeZero(n / d);
    }

    public static double? SafeSqrt(double? value) =>
        value is { } number && double.IsFinite(number) && number >= 0 ? NormalizeZero(Math.Sqrt(number)) : null;

    public static double? Dot(Vector3D? left, Vector3D? right) =>
        left is { } l && right is { } r ? NormalizeZero(Vector3D.Dot(l, r)) : null;

    public static double? MobilityFromMean(Vector3D? mean, Vector3D fieldDirection, double field, double time, int count)
    {
        if (count <= 0 || mean is not { } m || !double.IsFinite(field) || field <= 0 ||
            !double.IsFinite(time) || time <= 0 || !fieldDirection.IsFinite)
        {
            return null;
        }

        var dot = Vector3D.Dot(m, fieldDirection);
        var denominator = field * time;
        return double.IsFinite(denominator) && denominator > 0 ? NormalizeZero(dot / denominator) : null;
    }

    public static Vector3D FieldDirection(McsReader state)
    {
        var direction = state.Metadata.ElectricFieldDirection;
        if (direction is not { Length: 3 } || direction.Any(static value => !double.IsFinite(value)))
        {
            return default;
        }

        var vector = new Vector3D(direction[0], direction[1], direction[2]);
        return vector.Normalized();
    }

    public static double? VolumeM3(JobContext job) => job.Geometry.SupercellVolumeM3;

    public static double? Density(long count, double? volume) =>
        volume is { } v && v > 0 && double.IsFinite(v) ? NormalizeZero(count / v) : null;

    public static string StatusName(bool isMmc) => isMmc ? "mmc" : "kmc";

    public static SimulationKind Kind(JobContext job) => job.Info.Kind;
}
