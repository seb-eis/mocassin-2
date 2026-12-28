// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Results.Context;
using Mocassin.Results.Packages;

namespace Mocassin.Results.Evaluation;

/// <summary>Full symmetric correlation matrix over mobile-tracker ensembles.</summary>
public sealed class CorrelationEvaluation : JobEvaluation<CorrelationResult>
{
    /// <summary>Initializes the correlation evaluation.</summary>
    public CorrelationEvaluation(ResultPackage package, JobQuery query, EvaluationOptions? options = null)
        : base(package, query, options)
    {
    }

    /// <inheritdoc />
    protected override CorrelationResult Evaluate(JobContext job)
    {
        var tracked = EvaluationPhysics.BuildTracked(job);
        var selected = EvaluationPhysics.SelectedSpecies(job, tracked, Options);
        var data = CorrelationMath.Build(job, tracked, selected);
        var count = selected.Count;
        var selfSq = ImmutableArray.CreateBuilder<double?>(count);
        var selfMean = ImmutableArray.CreateBuilder<double?>(count);
        var pairSums = new double?[count, count];
        var pairMeans = new double?[count, count];
        for (var i = 0; i < count; i++)
        {
            selfSq.Add(EvaluationPhysics.NormalizeZero(data.SelfSquared[i]));
            selfMean.Add(data.Counts[i] > 0 ? EvaluationPhysics.SafeDivide(data.SelfSquared[i], data.Counts[i]) : null);
            pairSums[i, i] = EvaluationPhysics.NormalizeZero(data.Distinct[i]);
            pairMeans[i, i] = data.Counts[i] >= 2
                ? EvaluationPhysics.SafeDivide(data.Distinct[i], data.Counts[i] * (data.Counts[i] - 1.0))
                : null;
            for (var j = i + 1; j < count; j++)
            {
                var sum = EvaluationPhysics.NormalizeZero(data.Cross[i, j]);
                var mean = data.Counts[i] > 0 && data.Counts[j] > 0
                    ? EvaluationPhysics.SafeDivide(data.Cross[i, j], data.Counts[i] * (double)data.Counts[j])
                    : null;
                pairSums[i, j] = sum;
                pairSums[j, i] = sum;
                pairMeans[i, j] = mean;
                pairMeans[j, i] = mean;
            }
        }

        var pairSumRows = ImmutableArray.CreateBuilder<ImmutableArray<double?>>(count);
        var pairMeanRows = ImmutableArray.CreateBuilder<ImmutableArray<double?>>(count);
        for (var i = 0; i < count; i++)
        {
            var sumsRow = ImmutableArray.CreateBuilder<double?>(count);
            var meansRow = ImmutableArray.CreateBuilder<double?>(count);
            for (var j = 0; j < count; j++)
            {
                sumsRow.Add(pairSums[i, j]);
                meansRow.Add(pairMeans[i, j]);
            }

            pairSumRows.Add(sumsRow.ToImmutable());
            pairMeanRows.Add(meansRow.ToImmutable());
        }

        var ensembles = ImmutableArray.CreateBuilder<CorrelationEnsemble>(count);
        for (var index = 0; index < count; index++)
        {
            var particle = selected[index];
            ensembles.Add(new CorrelationEnsemble(
                particle,
                job.Model.ParticleSymbols[particle],
                job.Model.ParticleCharges[particle],
                job.Model.ParticleVacancyFlags[particle],
                data.Counts[index]));
        }

        return new CorrelationResult(
            job.Info.JobId,
            ensembles.ToImmutable(),
            selfSq.ToImmutable(),
            selfMean.ToImmutable(),
            pairSumRows.ToImmutable(),
            pairMeanRows.ToImmutable());
    }
}

internal sealed class CorrelationMathData
{
    public required ImmutableArray<int> Particles { get; init; }
    public required int[] Counts { get; init; }
    public required Vector3D[] Sums { get; init; }
    public required double[] SelfSquared { get; init; }
    public required double[] Distinct { get; init; }
    public required double[,] Cross { get; init; }
}

internal static class CorrelationMath
{
    public static CorrelationMathData Build(
        JobContext job,
        TrackedEnsembleData tracked,
        IReadOnlyList<int> selected)
    {
        var particles = selected.ToImmutableArray();
        var count = particles.Length;
        var counts = new int[count];
        var sums = new Vector3D[count];
        var self = new double[count];
        var distinct = new double[count];
        var cross = new double[count, count];
        for (var i = 0; i < count; i++)
        {
            var particle = particles[i];
            counts[i] = tracked.Counts[particle];
            sums[i] = tracked.Sums[particle];
            self[i] = tracked.RadialSquaredSums[particle];
            distinct[i] = DistinctPairSum(tracked, particle, sums[i], self[i], counts[i]);
        }

        for (var i = 0; i < count; i++)
        {
            for (var j = i + 1; j < count; j++)
            {
                var value = Vector3D.Dot(sums[i], sums[j]);
                cross[i, j] = value;
                cross[j, i] = value;
            }
        }

        return new CorrelationMathData
        {
            Particles = particles,
            Counts = counts,
            Sums = sums,
            SelfSquared = self,
            Distinct = distinct,
            Cross = cross,
        };
    }

    private static double DistinctPairSum(
        TrackedEnsembleData tracked,
        int particle,
        Vector3D sum,
        double self,
        int count)
    {
        if (count <= 1024)
        {
            var values = new List<Vector3D>(count);
            foreach (var sample in tracked.Samples)
            {
                if (sample.ParticleIndex == particle)
                {
                    values.Add(sample.Displacement);
                }
            }

            var direct = 0.0;
            for (var i = 0; i < values.Count; i++)
            {
                for (var j = 0; j < values.Count; j++)
                {
                    if (i != j)
                    {
                        direct += Vector3D.Dot(values[i], values[j]);
                    }
                }
            }

            return direct;
        }

        return Vector3D.Dot(sum, sum) - self;
    }
}
