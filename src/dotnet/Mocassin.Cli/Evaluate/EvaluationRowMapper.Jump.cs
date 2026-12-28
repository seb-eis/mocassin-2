// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Results.Context;
using Mocassin.Results.Evaluation;
using Mocassin.Results.Packages;

namespace Mocassin.Cli.Evaluate;

internal static partial class EvaluationRowMapper
{
    private static void MapJumpStatistics(
        List<EvaluationRow> rows,
        IDictionary<string, string> units,
        JobInfo job,
        ParameterizedModel model,
        JumpStatisticsResult result)
    {
        foreach (var tracker in result.Trackers)
        {
            var ensemble = $"species:{tracker.ParticleIndex}";
            void AddValue(string quantity, double? value, string? histogram = null, int? bin = null, double? energyEv = null)
            {
                var row = Add(rows, units, job, quantity);
                row.Tracker = tracker.GlobalTrackerIndex;
                row.Particle = tracker.ParticleIndex;
                row.Transition = tracker.TransitionIndex;
                row.Ensemble = ensemble;
                SetSpecies(row, model, tracker.ParticleIndex);
                row.Direction = "total";
                row.Value = value;
                row.Histogram = histogram;
                row.Bin = bin;
                row.EnergyEv = energyEv;
            }

            AddValue("accepted_count", tracker.AcceptedCount);
            AddValue("attempt_count", tracker.AttemptCount);
            AddValue("estimated_jump_count", tracker.EstimatedJumpCount);
            AddValue("migration_rate_accepted", tracker.MigrationRateAcceptedHz);
            AddValue("migration_rate_estimated", tracker.MigrationRateEstimatedHz);

            MapHistogram("edge", tracker.Edge, AddValue);
            MapHistogram("positive_configuration", tracker.PositiveConfiguration, AddValue);
            MapHistogram("negative_configuration", tracker.NegativeConfiguration, AddValue);
            MapHistogram("total", tracker.TotalBarrier, AddValue);
        }
    }

    private static void MapHistogram(
        string name,
        JumpBarrierHistogram histogram,
        Action<string, double?, string?, int?, double?> add)
    {
        add("histogram_min_ev", histogram.MinEv, name, null, null);
        add("histogram_max_ev", histogram.MaxEv, name, null, null);
        add("histogram_bin_width_ev", histogram.BinWidthEv, name, null, null);
        add("histogram_length", histogram.Bins.Length, name, null, null);
        add("histogram_underflow", histogram.Underflow, name, null, null);
        add("histogram_overflow", histogram.Overflow, name, null, null);
        var entries = histogram.GetEntries();
        for (var index = 0; index < entries.Length; index++)
        {
            add("histogram_bin_count", entries[index].Count, name, index, entries[index].EnergyEv);
        }
    }
}
