// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Microsoft.Data.Sqlite;
using MessagePack;
using Mocassin.Contracts.Results;
using Mocassin.Results.Collection;
using Mocassin.Results.Context;
using Mocassin.Results.Diagnostics;
using Mocassin.Results.Packages;
using Mocassin.Results.Store;

namespace Mocassin.Results.Evaluation;

/// <summary>MMCFE Wang-Landau/Valleau-Card free-energy evaluation.</summary>
public sealed class MmcfeEvaluation : JobEvaluation<MmcfeResult>
{
    /// <summary>Initializes the MMCFE evaluation.</summary>
    public MmcfeEvaluation(ResultPackage package, JobQuery query, EvaluationOptions? options = null)
        : base(package, query, options)
    {
    }

    /// <inheritdoc />
    protected override MmcfeResult Evaluate(JobContext job)
    {
        if (job.Info.Result is null)
        {
            throw new ResultsException(
                ResultsDiagnosticCodes.MissingResult,
                $"Job {job.Info.JobId} has no collected result row.",
                job.Info.JobId,
                path: null);
        }

        if (job.Info.Result.Status != ResultStatus.Completed)
        {
            throw new ResultsException(
                ResultsDiagnosticCodes.MmcfeData,
                $"Job {job.Info.JobId} is not completed ({job.Info.Result.Status}); MMCFE data cannot be evaluated.",
                job.Info.JobId,
                path: null);
        }

        var folder = JobFolderLayout.Resolve(
            Package.JobsRoot,
            job.Info.JobId,
            Package.Package.MaxJobId,
            out var ambiguity);
        if (ambiguity is not null)
        {
            throw Error(job.Info.JobId, ambiguity);
        }

        if (folder is null)
        {
            throw Error(job.Info.JobId, $"Job {job.Info.JobId} has no MMCFE shard folder under '{Package.JobsRoot}'.");
        }

        var databasePath = JobFolderLayout.ExpectedFile(folder, "-mmcfe.db");
        if (!File.Exists(databasePath))
        {
            throw Error(job.Info.JobId, $"Job {job.Info.JobId} has no MMCFE database '{databasePath}'.");
        }

        if (!MmcfeDatabase.TryRead(
                databasePath,
                job.Info.JobId,
                job.Info.TemperatureK,
                out var runs,
                out var databaseError))
        {
            throw Error(job.Info.JobId, databaseError ?? "The MMCFE database is invalid.");
        }

        var temperature = Options.Mmcfe.TemperatureK ?? job.Info.TemperatureK;
        if (!double.IsFinite(temperature) || temperature <= 0)
        {
            throw Error(job.Info.JobId, "MMCFE evaluation temperature must be finite and positive.");
        }

        var unitCells = checked(job.Info.LatticeA * job.Info.LatticeB * job.Info.LatticeC);
        var variants = ImmutableArray.CreateBuilder<MmcfeVariantResult>();
        foreach (var run in runs)
        {
            variants.Add(EvaluateRun(job, run, temperature, unitCells));
        }

        if (variants.Count == 0)
        {
            throw Error(job.Info.JobId, "The MMCFE database contains no completed variant.");
        }

        return new MmcfeResult(job.Info.JobId, variants.ToImmutable());
    }

    /// <summary>Computes mean and SEM across variant samples grouped by model signature/variant/temperature/cells.</summary>
    public static ImmutableArray<MmcfeSampleSummary> SummarizeSamples(IEnumerable<MmcfeVariantResult> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        var groups = new Dictionary<(string Model, string Variant, double Temperature, int Cells), List<MmcfeVariantResult>>();
        foreach (var result in results)
        {
            ArgumentNullException.ThrowIfNull(result);
            if (result.FreeEnergyEvPerCell is { } f && !double.IsFinite(f) ||
                result.MeanEnergyEvPerCell is { } u && !double.IsFinite(u) ||
                result.EntropyEvPerKPerCell is { } s && !double.IsFinite(s))
            {
                throw new ArgumentException("MMCFE sample contains a non-finite metric.", nameof(results));
            }

            var key = (result.ModelSignature, result.Variant, result.TemperatureK, result.UnitCellCount);
            if (!groups.TryGetValue(key, out var list))
            {
                list = [];
                groups[key] = list;
            }

            list.Add(result);
        }

        var summaries = ImmutableArray.CreateBuilder<MmcfeSampleSummary>();
        foreach (var pair in groups.OrderBy(static item => item.Key.Model, StringComparer.Ordinal)
                     .ThenBy(static item => item.Key.Variant, StringComparer.Ordinal)
                     .ThenBy(static item => item.Key.Temperature)
                     .ThenBy(static item => item.Key.Cells))
        {
            var fValues = pair.Value.Select(static item => item.FreeEnergyEvPerCell).Where(static value => value is not null).Select(static value => value!.Value).ToArray();
            var uValues = pair.Value.Select(static item => item.MeanEnergyEvPerCell).Where(static value => value is not null).Select(static value => value!.Value).ToArray();
            var sValues = pair.Value.Select(static item => item.EntropyEvPerKPerCell).Where(static value => value is not null).Select(static value => value!.Value).ToArray();
            var fStats = MeanSem(fValues);
            var uStats = MeanSem(uValues);
            var sStats = MeanSem(sValues);
            summaries.Add(new MmcfeSampleSummary(
                pair.Key.Model,
                pair.Key.Variant,
                pair.Key.Temperature,
                pair.Key.Cells,
                pair.Value.Count,
                fValues.Length,
                uValues.Length,
                sValues.Length,
                fStats.Mean,
                fStats.Sem,
                uStats.Mean,
                uStats.Sem,
                sStats.Mean,
                sStats.Sem));
        }

        return summaries.ToImmutable();
    }

    private static (double? Mean, double? Sem) MeanSem(double[] values)
    {
        if (values.Length == 0)
        {
            return (null, null);
        }

        var mean = values.Average();
        if (values.Length < 2)
        {
            return (EvaluationPhysics.NormalizeZero(mean), null);
        }

        var sumSq = 0.0;
        foreach (var value in values)
        {
            var delta = value - mean;
            sumSq += delta * delta;
        }

        var variance = sumSq / (values.Length - 1);
        var sem = Math.Sqrt(variance / values.Length);
        return (EvaluationPhysics.NormalizeZero(mean), EvaluationPhysics.NormalizeZero(sem));
    }

    private static MmcfeVariantResult EvaluateRun(
        JobContext job,
        MmcfeRun run,
        double temperature,
        int unitCells)
    {
        var rows = run.Rows;
        var rowPoints = new List<List<(double Energy, double LogG, ulong Count)>>(rows.Length);
        foreach (var row in rows)
        {
            var width = (row.MaxEv - row.MinEv) / row.BinCount;
            var points = new List<(double Energy, double LogG, ulong Count)>();
            for (var index = 0; index < row.BinCount; index++)
            {
                if (row.Histogram[index] == 0)
                {
                    continue;
                }

                var energy = row.MinEv + index * width;
                var logG = row.LogDos[index];
                points.Add((energy, logG, row.Histogram[index]));
            }

            if (points.Count == 0)
            {
                throw Error(job.Info.JobId, $"MMCFE variant '{run.Variant}' row {row.AlphaIndex} has no occupied bins.");
            }

            rowPoints.Add(points);
        }

        var reference = 0;
        for (var index = 1; index < rowPoints.Count; index++)
        {
            if (rowPoints[index].Count > rowPoints[reference].Count ||
                rowPoints[index].Count == rowPoints[reference].Count &&
                rows[index].Alpha > rows[reference].Alpha)
            {
                reference = index;
            }
        }

        var adjacency = new List<int>[rows.Length];
        for (var i = 0; i < rows.Length; i++)
        {
            adjacency[i] = [];
        }

        for (var i = 0; i < rows.Length; i++)
        {
            var iMin = rowPoints[i][0].Energy;
            var iMax = rowPoints[i][^1].Energy;
            for (var j = i + 1; j < rows.Length; j++)
            {
                var jMin = rowPoints[j][0].Energy;
                var jMax = rowPoints[j][^1].Energy;
                if (Math.Max(iMin, jMin) <= Math.Min(iMax, jMax))
                {
                    adjacency[i].Add(j);
                    adjacency[j].Add(i);
                }
            }
        }

        var offsets = new double?[rows.Length];
        offsets[reference] = 0;
        var aligned = new List<int> { reference };
        var queue = new Queue<int>();
        queue.Enqueue(reference);
        while (queue.Count > 0)
        {
            var parent = queue.Dequeue();
            foreach (var neighbor in adjacency[parent].Order())
            {
                if (offsets[neighbor] is not null)
                {
                    continue;
                }

                var offset = AlignOffset(rowPoints, aligned, neighbor, job.Info.JobId, run.Variant);
                offsets[neighbor] = offset;
                aligned.Add(neighbor);
                queue.Enqueue(neighbor);
            }
        }

        if (aligned.Count != rows.Length || offsets.Any(static value => value is null))
        {
            throw Error(job.Info.JobId, $"MMCFE variant '{run.Variant}' alpha histograms have disconnected support.");
        }

        var energies = new List<double>();
        foreach (var points in rowPoints)
        {
            energies.AddRange(points.Select(static point => point.Energy));
        }

        energies.Sort();
        var merged = new List<double>();
        foreach (var energy in energies)
        {
            if (merged.Count == 0 || energy - merged[^1] > 1e-9)
            {
                merged.Add(energy);
            }
        }

        var combined = new List<(double Energy, double LogG)>(merged.Count);
        foreach (var energy in merged)
        {
            var weighted = 0.0;
            var weightSum = 0.0;
            for (var index = 0; index < rowPoints.Count; index++)
            {
                var interpolated = Interpolate(rowPoints[index], energy);
                if (interpolated is not { } value)
                {
                    continue;
                }

                var weight = Math.Max(1.0, value.Count);
                weighted += weight * (value.LogG + offsets[index]!.Value);
                weightSum += weight;
            }

            if (weightSum > 0 && double.IsFinite(weighted) && double.IsFinite(weightSum))
            {
                combined.Add((energy, weighted / weightSum));
            }
        }

        if (combined.Count == 0)
        {
            throw Error(job.Info.JobId, $"MMCFE variant '{run.Variant}' produced an empty density of states.");
        }

        var maxLog = combined.Max(static point => point.LogG);
        if (!double.IsFinite(maxLog))
        {
            throw Error(job.Info.JobId, $"MMCFE variant '{run.Variant}' has a non-finite density of states.");
        }

        var shifted = combined.Select(point => (point.Energy, LogG: point.LogG - maxLog)).ToList();
        var terms = shifted.Select(point => point.LogG - point.Energy / (EvaluationPhysics.BoltzmannEvPerK * temperature)).ToList();
        var maxTerm = terms.Max();
        if (!double.IsFinite(maxTerm))
        {
            throw Error(job.Info.JobId, $"MMCFE variant '{run.Variant}' partition function is non-finite.");
        }

        double sumExp = 0;
        foreach (var term in terms)
        {
            var value = Math.Exp(term - maxTerm);
            if (!double.IsFinite(value))
            {
                throw Error(job.Info.JobId, $"MMCFE variant '{run.Variant}' partition function overflowed.");
            }

            sumExp += value;
        }

        var lnZ = maxTerm + Math.Log(sumExp);
        if (!double.IsFinite(lnZ))
        {
            throw Error(job.Info.JobId, $"MMCFE variant '{run.Variant}' partition function is non-finite.");
        }

        var fSuper = -EvaluationPhysics.BoltzmannEvPerK * temperature * lnZ;
        var uSuper = 0.0;
        for (var index = 0; index < shifted.Count; index++)
        {
            var probability = Math.Exp(terms[index] - lnZ);
            uSuper += probability * shifted[index].Energy;
        }

        var sSuper = (uSuper - fSuper) / temperature;
        if (!double.IsFinite(fSuper) || !double.IsFinite(uSuper) || !double.IsFinite(sSuper))
        {
            throw Error(job.Info.JobId, $"MMCFE variant '{run.Variant}' produced a non-finite free energy.");
        }

        var curve = shifted.Select(point => new MmcfeEnergyPoint(
            point.Energy / unitCells,
            point.LogG / unitCells)).ToImmutableArray();
        return new MmcfeVariantResult(
            job.Model.Signature,
            run.Variant,
            temperature,
            unitCells,
            rows.Length,
            EvaluationPhysics.NormalizeZero(fSuper / unitCells),
            EvaluationPhysics.NormalizeZero(uSuper / unitCells),
            EvaluationPhysics.NormalizeZero(sSuper / unitCells),
            curve);
    }

    private static double AlignOffset(
        List<List<(double Energy, double LogG, ulong Count)>> rowPoints,
        List<int> aligned,
        int target,
        int jobId,
        string variant)
    {
        var targetPoints = rowPoints[target];
        var energies = new SortedSet<double>(targetPoints.Select(static point => point.Energy));
        foreach (var index in aligned)
        {
            foreach (var point in rowPoints[index])
            {
                energies.Add(point.Energy);
            }
        }

        var weighted = 0.0;
        var weightSum = 0.0;
        foreach (var energy in energies)
        {
            var targetValue = Interpolate(targetPoints, energy);
            if (targetValue is not { } t)
            {
                continue;
            }

            var combinedWeight = 0.0;
            var combinedValue = 0.0;
            double combinedCount = 0;
            foreach (var index in aligned)
            {
                var value = Interpolate(rowPoints[index], energy);
                if (value is not { } v)
                {
                    continue;
                }

                var weight = Math.Max(1.0, v.Count);
                combinedValue += weight * v.LogG;
                combinedWeight += weight;
                combinedCount += v.Count;
            }

            if (combinedWeight <= 0)
            {
                continue;
            }

            var weightForOffset = Math.Max(1.0, Math.Sqrt(Math.Max(1.0, t.Count * Math.Max(1.0, combinedCount))));
            weighted += weightForOffset * (combinedValue / combinedWeight - t.LogG);
            weightSum += weightForOffset;
        }

        if (weightSum <= 0 || !double.IsFinite(weighted) || !double.IsFinite(weightSum))
        {
            throw Error(jobId, $"MMCFE variant '{variant}' alpha rows have no usable overlap.");
        }

        return weighted / weightSum;
    }

    private static (double LogG, double Count)? Interpolate(
        List<(double Energy, double LogG, ulong Count)> points,
        double energy)
    {
        if (points.Count == 0 || energy < points[0].Energy || energy > points[^1].Energy)
        {
            return null;
        }

        var low = 0;
        var high = points.Count - 1;
        while (low <= high)
        {
            var middle = (low + high) / 2;
            if (points[middle].Energy < energy)
            {
                low = middle + 1;
            }
            else if (points[middle].Energy > energy)
            {
                high = middle - 1;
            }
            else
            {
                return (points[middle].LogG, points[middle].Count);
            }
        }

        var left = points[high];
        var right = points[low];
        var fraction = (energy - left.Energy) / (right.Energy - left.Energy);
        return (
            left.LogG + fraction * (right.LogG - left.LogG),
            left.Count + fraction * (right.Count - left.Count));
    }

    private static ResultsException Error(int jobId, string message) =>
        new(ResultsDiagnosticCodes.MmcfeData, message, jobId, path: null);
}
