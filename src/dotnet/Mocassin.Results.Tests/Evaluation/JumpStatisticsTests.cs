// SPDX-License-Identifier: MIT

using Mocassin.Contracts.State;
using Mocassin.Results.Evaluation;
using Mocassin.Results.Packages;
using Mocassin.Results.Tests.Evaluation.TestSupport;
using Mocassin.Results.Tests.Packages.TestSupport;

namespace Mocassin.Results.Tests.Evaluation;

/// <summary>
/// Verifies jump histograms, attempt counts, estimated jumps, and mapping-keyed ordering.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class JumpStatisticsTests
{
    private const double KbEv = 8.617333262e-5;

    [Fact]
    public async Task HistogramEntriesAttemptsAndEstimatedJumpsAreExact()
    {
        using var temp = new TemporaryDirectory();
        const double time = 2.0;
        const double temperature = 1000.0;
        const double normalization = 1.0;
        var particle = -1;
        await using var sample = await EvaluationSample.CreateAsync(
            temp.Path,
            (doc, model, info) =>
            {
                particle = EvaluationStateBuilder.FindParticle(model, static p => p >= 0);
                _ = particle;
                var carrier = model.ParticleCharges
                    .Select((charge, index) => (charge, index))
                    .First(item => item.index > 0 && !model.ParticleVacancyFlags[item.index] && item.charge != 0)
                    .index;
                particle = carrier;
                EvaluationStateBuilder.SetSingleParticle(doc, model, info, carrier, new Vector3D(0, 0, 0));
                var total = EvaluationStateBuilder.Histogram(0.0, 1.0, 2, 3);
                total.Bins[0] = 10;
                total.Bins[500] = 5;
                var edge = EvaluationStateBuilder.Histogram(0.0, 1.0, 0, 0, 7);
                var pos = EvaluationStateBuilder.Histogram(0.0, 1.0, 0, 0);
                var neg = EvaluationStateBuilder.Histogram(0.0, 1.0, 0, 0);
                doc.Metadata.NormalizationFactor = normalization;
                doc.Metadata.TrackerCounts.Global = 1;
                doc.GlobalTrackers = [new McsVector3(0, 0, 0)];
                doc.JumpStatistics =
                [
                    new McsJumpStatistics
                    {
                        GlobalTrackerIndex = 0,
                        ParticleIndex = (uint)particle,
                        TransitionIndex = 2,
                        AcceptedCount = 50,
                        Edge = edge,
                        PositiveConfiguration = pos,
                        NegativeConfiguration = neg,
                        Total = total,
                    },
                ];
            },
            temperatureK: temperature,
            simulatedTimeS: time);
        var expectedEstimate = 10 * Weight(0, normalization, temperature) +
                               5 * Weight(0.5, normalization, temperature) +
                               3 * Weight(1.0, normalization, temperature) +
                               2 * Weight(0.0, normalization, temperature);
        var result = Assert.Single(await new JumpStatisticsEvaluation(sample.Package, JobQuery.All).RunAsync());
        var tracker = Assert.Single(result.Trackers);
        Assert.Equal(0, tracker.GlobalTrackerIndex);
        Assert.Equal(particle, tracker.ParticleIndex);
        Assert.Equal(2, tracker.TransitionIndex);
        Assert.Equal(50UL, tracker.AcceptedCount);
        Assert.Equal(20UL, tracker.AttemptCount);
        Assert.NotNull(tracker.EstimatedJumpCount);
        Assert.Equal(expectedEstimate, tracker.EstimatedJumpCount!.Value, 12);
        Assert.Equal(50.0 / (time * 1.0), tracker.MigrationRateAcceptedHz!.Value, 12);
        Assert.Equal(expectedEstimate / (time * 1.0), tracker.MigrationRateEstimatedHz!.Value, 12);
        Assert.Equal(0.0, tracker.TotalBarrier.MinEv);
        Assert.Equal(1.0, tracker.TotalBarrier.MaxEv);
        Assert.Equal(0.001, tracker.TotalBarrier.BinWidthEv, 12);
        Assert.Equal(2UL, tracker.TotalBarrier.Underflow);
        Assert.Equal(3UL, tracker.TotalBarrier.Overflow);
        var entries = tracker.GetTotalBarrierEntries();
        Assert.Equal(1000, entries.Length);
        Assert.Equal(new HistogramEntry(0.0, 10UL), entries[0]);
        Assert.Equal(0.5, entries[500].EnergyEv, 12);
        Assert.Equal(5UL, entries[500].Count);
        Assert.Equal(7UL, tracker.GetEdgeEntries()[0].Count);
        Assert.Equal(1000, tracker.GetEdgeEntries().Length);
        Assert.All(tracker.GetPositiveConfigurationEntries(), static entry => Assert.Equal(0UL, entry.Count));
        Assert.All(tracker.GetNegativeConfigurationEntries(), static entry => Assert.Equal(0UL, entry.Count));
    }

    [Fact]
    public async Task WireOrderIsKeyedByGlobalTrackerIndexAndEmptyLoggingYieldsNoEntries()
    {
        using var temp = new TemporaryDirectory();
        await using var sample = await EvaluationSample.CreateAsync(temp.Path, (doc, model, info) =>
        {
            var carrier = model.ParticleCharges
                .Select((charge, index) => (charge, index))
                .First(item => item.index > 0 && !model.ParticleVacancyFlags[item.index] && item.charge != 0)
                .index;
            EvaluationStateBuilder.SetSingleParticle(doc, model, info, carrier, new Vector3D(0, 0, 0));
            doc.Metadata.TrackerCounts.Global = 2;
            doc.GlobalTrackers = [new McsVector3(0, 0, 0), new McsVector3(0, 0, 0)];
            var zero = EvaluationStateBuilder.Histogram(0, 1, 0, 0);
            var total0 = EvaluationStateBuilder.Histogram(0, 1, 0, 0);
            total0.Bins[0] = 3;
            var total1 = EvaluationStateBuilder.Histogram(0, 1, 0, 0);
            total1.Bins[0] = 7;
            doc.JumpStatistics =
            [
                new McsJumpStatistics
                {
                    GlobalTrackerIndex = 1,
                    ParticleIndex = (uint)carrier,
                    TransitionIndex = 1,
                    AcceptedCount = 20,
                    Edge = zero,
                    PositiveConfiguration = zero,
                    NegativeConfiguration = zero,
                    Total = total1,
                },
                new McsJumpStatistics
                {
                    GlobalTrackerIndex = 0,
                    ParticleIndex = (uint)carrier,
                    TransitionIndex = 0,
                    AcceptedCount = 10,
                    Edge = zero,
                    PositiveConfiguration = zero,
                    NegativeConfiguration = zero,
                    Total = total0,
                },
            ];
        });
        var result = Assert.Single(await new JumpStatisticsEvaluation(sample.Package, JobQuery.All).RunAsync());
        Assert.Equal([0, 1], result.Trackers.Select(static tracker => tracker.GlobalTrackerIndex));
        Assert.Equal(10UL, result.Trackers[0].AcceptedCount);
        Assert.Equal(20UL, result.Trackers[1].AcceptedCount);
        Assert.Equal(3UL, result.Trackers[0].AttemptCount);
        Assert.Equal(7UL, result.Trackers[1].AttemptCount);

        using var emptyTemp = new TemporaryDirectory();
        await using var empty = await EvaluationSample.CreateAsync(emptyTemp.Path);
        var emptyResult = Assert.Single(await new JumpStatisticsEvaluation(empty.Package, JobQuery.All).RunAsync());
        Assert.Empty(emptyResult.Trackers);
    }

    [Fact]
    public async Task ZeroTimeAndInvalidNormalizationGuardRatesWithoutNaN()
    {
        using var temp = new TemporaryDirectory();
        await using var sample = await EvaluationSample.CreateAsync(
            temp.Path,
            (doc, model, info) =>
            {
                var carrier = model.ParticleCharges
                    .Select((charge, index) => (charge, index))
                    .First(item => item.index > 0 && !model.ParticleVacancyFlags[item.index] && item.charge != 0)
                    .index;
                EvaluationStateBuilder.SetSingleParticle(doc, model, info, carrier, new Vector3D(0, 0, 0));
                doc.Metadata.TrackerCounts.Global = 1;
                doc.GlobalTrackers = [new McsVector3(0, 0, 0)];
                var total = EvaluationStateBuilder.Histogram(0, 1, 0, 0);
                total.Bins[0] = 4;
                doc.JumpStatistics =
                [
                    new McsJumpStatistics
                    {
                        GlobalTrackerIndex = 0,
                        ParticleIndex = (uint)carrier,
                        TransitionIndex = 0,
                        AcceptedCount = 4,
                        Edge = EvaluationStateBuilder.Histogram(0, 1, 0, 0),
                        PositiveConfiguration = EvaluationStateBuilder.Histogram(0, 1, 0, 0),
                        NegativeConfiguration = EvaluationStateBuilder.Histogram(0, 1, 0, 0),
                        Total = total,
                    },
                ];
            },
            simulatedTimeS: 0.0);
        var result = Assert.Single(await new JumpStatisticsEvaluation(sample.Package, JobQuery.All).RunAsync());
        var tracker = Assert.Single(result.Trackers);
        Assert.Null(tracker.MigrationRateAcceptedHz);
        Assert.Null(tracker.MigrationRateEstimatedHz);
        Assert.NotNull(tracker.EstimatedJumpCount);
    }

    private static double Weight(double energyEv, double normalization, double temperature) =>
        Math.Min(1.0, normalization * Math.Exp(-energyEv / (KbEv * temperature)));
}
