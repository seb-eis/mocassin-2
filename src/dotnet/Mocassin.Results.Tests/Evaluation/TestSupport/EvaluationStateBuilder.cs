// SPDX-License-Identifier: MIT

using Mocassin.Contracts.State;
using Mocassin.Results.Context;
using Mocassin.Results.Evaluation;
using Mocassin.Results.Packages;

namespace Mocassin.Results.Tests.Evaluation.TestSupport;

internal static class EvaluationStateBuilder
{
    public static int FindParticle(ParameterizedModel model, Func<int, bool> predicate)
    {
        for (var index = 1; index < model.ParticleCount; index++)
        {
            if (predicate(index))
            {
                return index;
            }
        }

        throw new InvalidOperationException("The model has no matching particle.");
    }

    public static void SetParticles(
        McsDocument document,
        ParameterizedModel model,
        JobInfo info,
        IReadOnlyList<(int Particle, Vector3D Displacement, ulong Mcs)> particles)
    {
        var totalEnvironments = checked(info.LatticeA * info.LatticeB * info.LatticeC * model.PositionCount);
        if (document.Lattice.Length != totalEnvironments)
        {
            document.Lattice = new byte[totalEnvironments];
        }

        Array.Clear(document.Lattice);
        var mapping = new List<uint>(particles.Count);
        var trackers = new List<McsVector3>(particles.Count);
        for (var index = 0; index < particles.Count; index++)
        {
            var particle = particles[index];
            if ((uint)particle.Particle >= model.ParticleCount)
            {
                throw new ArgumentOutOfRangeException(nameof(particles));
            }

            var environment = checked((uint)index);
            document.Lattice[environment] = (byte)particle.Particle;
            mapping.Add(environment);
            trackers.Add(new McsVector3(particle.Displacement.X, particle.Displacement.Y, particle.Displacement.Z));
            document.Counters[particle.Particle].Success = particle.Mcs;
        }

        document.MobileMapping = mapping;
        document.MobileTrackers = trackers;
        document.GlobalTrackers = [];
        document.StaticTrackers = [];
        document.JumpStatistics = [];
        document.Metadata.TrackerCounts.Global = 0;
        document.Metadata.TrackerCounts.Mobile = (uint)particles.Count;
        document.Metadata.TrackerCounts.Static = 0;
    }

    public static void SetLatticeEntries(
        McsDocument document,
        ParameterizedModel model,
        JobInfo info,
        IReadOnlyList<(int CellA, int CellB, int CellC, int Position, int Particle)> entries)
    {
        var totalEnvironments = checked(info.LatticeA * info.LatticeB * info.LatticeC * model.PositionCount);
        if (document.Lattice.Length != totalEnvironments)
        {
            document.Lattice = new byte[totalEnvironments];
        }

        Array.Clear(document.Lattice);
        var mapping = new List<uint>();
        foreach (var entry in entries)
        {
            var linear = checked(
                ((entry.CellA * info.LatticeB + entry.CellB) * info.LatticeC + entry.CellC) * model.PositionCount +
                entry.Position);
            document.Lattice[linear] = (byte)entry.Particle;
            mapping.Add((uint)linear);
        }

        document.MobileMapping = mapping;
        document.MobileTrackers = [.. mapping.Select(static _ => new McsVector3(0, 0, 0))];
        document.GlobalTrackers = [];
        document.StaticTrackers = [];
        document.JumpStatistics = [];
        document.Metadata.TrackerCounts.Global = 0;
        document.Metadata.TrackerCounts.Mobile = (uint)mapping.Count;
        document.Metadata.TrackerCounts.Static = 0;
    }

    public static void SetSingleParticle(
        McsDocument document,
        ParameterizedModel model,
        JobInfo info,
        int particle,
        Vector3D displacement,
        ulong mcs = 0)
    {
        SetParticles(document, model, info, [(particle, displacement, mcs)]);
    }

    public static void SetGlobalTrackers(
        McsDocument document,
        IReadOnlyList<(int TrackerIndex, Vector3D Displacement)> trackers)
    {
        var count = trackers.Count == 0 ? 0 : trackers.Max(static tracker => tracker.TrackerIndex) + 1;
        var values = new McsVector3[count];
        for (var index = 0; index < values.Length; index++)
        {
            values[index] = new McsVector3(0, 0, 0);
        }

        foreach (var (trackerIndex, displacement) in trackers)
        {
            if (trackerIndex < 0 || trackerIndex >= count)
            {
                throw new ArgumentOutOfRangeException(nameof(trackers));
            }

            values[trackerIndex] = new McsVector3(displacement.X, displacement.Y, displacement.Z);
        }

        document.GlobalTrackers = [.. values];
        document.Metadata.TrackerCounts.Global = (uint)count;
        document.JumpStatistics = [];
    }

    public static int[] GlobalTrackerIndexes(ParameterizedModel model, int particle)
    {
        var result = new List<int>();
        var mapping = model.Transitions.GlobalTrackerMapping;
        var particleCount = model.ParticleCount;
        for (var collection = 0; collection < model.Transitions.JumpCollections.Length; collection++)
        {
            var index = mapping[collection * particleCount + particle];
            if (index >= 0)
            {
                result.Add(index);
            }
        }

        return [.. result];
    }

    public static int GlobalTrackerIndex(ParameterizedModel model, int particle) =>
        GlobalTrackerIndexes(model, particle).First();

    public static McsHistogram Histogram(
        double minEv,
        double maxEv,
        ulong underflow,
        ulong overflow,
        params ulong[] bins)
    {
        var values = new ulong[1000];
        for (var index = 0; index < bins.Length && index < values.Length; index++)
        {
            values[index] = bins[index];
        }

        return new McsHistogram
        {
            MinEv = minEv,
            MaxEv = maxEv,
            Bins = values,
            Underflow = underflow,
            Overflow = overflow,
        };
    }

    public static Vector3D ToCartesian(ParameterizedModel model, Vector3D fractional)
    {
        var a = model.CellVectorsAngstrom[0];
        var b = model.CellVectorsAngstrom[1];
        var c = model.CellVectorsAngstrom[2];
        return new Vector3D(
            fractional.X * a.X + fractional.Y * b.X + fractional.Z * c.X,
            fractional.X * a.Y + fractional.Y * b.Y + fractional.Z * c.Y,
            fractional.X * a.Z + fractional.Y * b.Z + fractional.Z * c.Z);
    }
}
