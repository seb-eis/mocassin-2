// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Contracts.State;
using Mocassin.Results.Context;
using Mocassin.Results.Packages;

namespace Mocassin.Results.Evaluation;

/// <summary>Attempt histogram and accepted jump statistics per global tracker.</summary>
public sealed class JumpStatisticsEvaluation : JobEvaluation<JumpStatisticsResult>
{
    /// <summary>Initializes the jump-statistics evaluation.</summary>
    public JumpStatisticsEvaluation(ResultPackage package, JobQuery query, EvaluationOptions? options = null)
        : base(package, query, options)
    {
    }

    /// <inheritdoc />
    protected override JumpStatisticsResult Evaluate(JobContext job)
    {
        var state = EvaluationPhysics.RequirePrimaryState(job);
        var tracked = EvaluationPhysics.BuildTracked(job);
        var time = state.Metadata.SimulatedTimeS;
        var temperature = state.Metadata.TemperatureK;
        var normalization = state.Metadata.NormalizationFactor;
        var entries = ImmutableArray.CreateBuilder<JumpTrackerStatistics>();
        foreach (var item in state.JumpStatistics.OrderBy(static value => value.GlobalTrackerIndex))
        {
            var total = ToView(item.Total);
            var edge = ToView(item.Edge);
            var positive = ToView(item.PositiveConfiguration);
            var negative = ToView(item.NegativeConfiguration);
            var attempts = Sum(total);
            var estimated = Estimate(item.Total, normalization, temperature);
            var count = checked((int)item.ParticleIndex);
            var trackedCount = count >= 0 && count < tracked.Counts.Length ? tracked.Counts[count] : 0;
            double? rateAccepted = trackedCount > 0 && double.IsFinite(time) && time > 0
                ? EvaluationPhysics.SafeDivide(item.AcceptedCount, time * trackedCount)
                : null;
            double? rateEstimated = estimated is not null && trackedCount > 0 && double.IsFinite(time) && time > 0
                ? EvaluationPhysics.SafeDivide(estimated, time * trackedCount)
                : null;
            entries.Add(new JumpTrackerStatistics(
                checked((int)item.GlobalTrackerIndex),
                count,
                checked((int)item.TransitionIndex),
                item.AcceptedCount,
                attempts,
                estimated,
                rateAccepted,
                rateEstimated,
                edge,
                positive,
                negative,
                total));
        }

        return new JumpStatisticsResult(job.Info.JobId, entries.ToImmutable());
    }

    private static JumpBarrierHistogram ToView(McsHistogram histogram)
    {
        var bins = histogram.Bins;
        var width = bins.Length > 0 ? (histogram.MaxEv - histogram.MinEv) / bins.Length : 0.0;
        return new JumpBarrierHistogram(
            histogram.MinEv,
            histogram.MaxEv,
            width,
            [.. bins],
            histogram.Underflow,
            histogram.Overflow);
    }

    private static ulong Sum(JumpBarrierHistogram histogram)
    {
        var sum = histogram.Underflow;
        checked
        {
            sum += histogram.Overflow;
            foreach (var count in histogram.Bins)
            {
                sum += count;
            }
        }

        return sum;
    }

    private static double? Estimate(McsHistogram histogram, double normalization, double temperature)
    {
        if (!double.IsFinite(normalization) || normalization <= 0 ||
            !double.IsFinite(temperature) || temperature <= 0 ||
            histogram.Bins is not { Length: > 0 })
        {
            return null;
        }

        var width = (histogram.MaxEv - histogram.MinEv) / histogram.Bins.Length;
        if (!double.IsFinite(width) || width <= 0)
        {
            return null;
        }

        var kt = EvaluationPhysics.BoltzmannEvPerK * temperature;
        if (!double.IsFinite(kt) || kt <= 0)
        {
            return null;
        }

        double total = 0;
        for (var index = 0; index < histogram.Bins.Length; index++)
        {
            var energy = histogram.MinEv + index * width;
            var weight = Weight(energy, normalization, kt);
            if (weight is null)
            {
                return null;
            }

            total += histogram.Bins[index] * weight.Value;
            if (!double.IsFinite(total))
            {
                return null;
            }
        }

        var under = Weight(histogram.MinEv, normalization, kt);
        var over = Weight(histogram.MaxEv, normalization, kt);
        if (under is null || over is null)
        {
            return null;
        }

        total += histogram.Underflow * under.Value + histogram.Overflow * over.Value;
        return double.IsFinite(total) ? EvaluationPhysics.NormalizeZero(total) : null;
    }

    private static double? Weight(double energyEv, double normalization, double kt)
    {
        var exponent = -energyEv / kt;
        var raw = exponent > 709 ? double.PositiveInfinity : Math.Exp(exponent);
        var value = normalization * raw;
        if (double.IsNaN(value))
        {
            return null;
        }

        return Math.Min(1.0, value);
    }
}
