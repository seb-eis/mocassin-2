// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Results.Evaluation;
using Mocassin.Results.Packages;
using Mocassin.Results.Tests.Evaluation.TestSupport;
using Mocassin.Results.Tests.Packages.TestSupport;

namespace Mocassin.Results.Tests.Evaluation;

/// <summary>
/// Verifies MMCFE alignment, analytic free energies, variants, corruption errors, and sample summaries.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class MmcfeEvaluationTests
{
    private const double KbEv = 8.617333262e-5;

    [Fact]
    public async Task TwoStateAnalyticFreeEnergyUsesPerCellNormalizationAndOverrideTemperature()
    {
        using var temp = new TemporaryDirectory();
        await using var sample = await EvaluationSample.CreateAsync(temp.Path, state: false);
        var jobTemperature = sample.Info.TemperatureK;
        var alphaMax = 2.0 * Math.Log(2.0) * KbEv * jobTemperature;
        var rows = BuildThreeAlphaRows(jobTemperature, alphaMax);
        var dbPath = MmcfeDbFixture.DatabasePath(
            sample.Package.JobsRoot,
            sample.Info.JobId,
            sample.Package.Package.MaxJobId);
        await MmcfeDbFixture.WriteAsync(dbPath, sample.Info.JobId, "total", rows, 0.0, alphaMax, 2);
        var bytesBefore = await File.ReadAllBytesAsync(dbPath);

        const double evaluationTemperature = 1000.0;
        var result = Assert.Single(await new MmcfeEvaluation(
            sample.Package,
            JobQuery.All,
            new EvaluationOptions { Mmcfe = new MmcfeOptions { TemperatureK = evaluationTemperature } })
            .RunAsync());
        var variant = Assert.Single(result.Variants);
        var cells = checked(sample.Info.LatticeA * sample.Info.LatticeB * sample.Info.LatticeC);
        Assert.NotEqual(sample.Info.LatticeA + sample.Info.LatticeB + sample.Info.LatticeC, cells);
        Assert.Equal(sample.Model.Signature, variant.ModelSignature);
        Assert.Equal("total", variant.Variant);
        Assert.Equal(evaluationTemperature, variant.TemperatureK);
        Assert.Equal(cells, variant.UnitCellCount);
        Assert.Equal(3, variant.AlphaSamples);
        var ln2 = Math.Log(2.0);
        var term1 = -ln2 - 1.0 / (KbEv * evaluationTemperature);
        var partition = 1.0 + Math.Exp(term1);
        var expectedF = -KbEv * evaluationTemperature * Math.Log(partition) / cells;
        var expectedU = (Math.Exp(term1) / partition) / cells;
        var expectedS = ((Math.Exp(term1) / partition) - (-KbEv * evaluationTemperature * Math.Log(partition))) /
                        evaluationTemperature / cells;
        Assert.Equal(expectedF, variant.FreeEnergyEvPerCell!.Value, 12);
        Assert.Equal(expectedU, variant.MeanEnergyEvPerCell!.Value, 12);
        Assert.Equal(expectedS, variant.EntropyEvPerKPerCell!.Value, 12);
        Assert.Equal(2, variant.EnergyCurve.Length);
        Assert.Equal(0.0, variant.EnergyCurve[0].EnergyEvPerCell, 12);
        Assert.Equal(1.0 / cells, variant.EnergyCurve[1].EnergyEvPerCell, 12);
        Assert.Equal(0.0, variant.EnergyCurve[0].LogDensityOfStatesPerCell, 12);
        Assert.Equal(-ln2 / cells, variant.EnergyCurve[1].LogDensityOfStatesPerCell, 12);
        Assert.Equal(bytesBefore, await File.ReadAllBytesAsync(dbPath));
        Assert.False(File.Exists(dbPath + "-wal"));
        Assert.False(File.Exists(dbPath + "-shm"));
    }

    [Fact]
    public async Task ReturnsAllCompletedVariantsInAscendingOrder()
    {
        using var temp = new TemporaryDirectory();
        await using var sample = await EvaluationSample.CreateAsync(temp.Path, state: false);
        var jobTemperature = sample.Info.TemperatureK;
        var alphaMax = 2.0 * Math.Log(2.0) * KbEv * jobTemperature;
        var rows = BuildThreeAlphaRows(jobTemperature, alphaMax);
        var dbPath = MmcfeDbFixture.DatabasePath(
            sample.Package.JobsRoot,
            sample.Info.JobId,
            sample.Package.Package.MaxJobId);
        await MmcfeDbFixture.WriteRunsAsync(
            dbPath,
            sample.Info.JobId,
            [
                new MmcfeRunSpec("total", rows, 0.0, alphaMax, 2),
                new MmcfeRunSpec("defect", rows, 0.0, alphaMax, 2),
            ]);
        var result = Assert.Single(await new MmcfeEvaluation(sample.Package, JobQuery.All).RunAsync());
        Assert.Equal(["defect", "total"], result.Variants.Select(static variant => variant.Variant));
        Assert.All(result.Variants, variant => Assert.Equal(sample.Model.Signature, variant.ModelSignature));
    }

    [Fact]
    public async Task MissingDatabaseNonCompletedRowAndCorruptLogDosFailClosedWithRes012()
    {
        using var temp = new TemporaryDirectory();
        await using var sample = await EvaluationSample.CreateAsync(temp.Path, state: false);
        var jobTemperature = sample.Info.TemperatureK;
        var alphaMax = 2.0 * Math.Log(2.0) * KbEv * jobTemperature;
        var rows = BuildThreeAlphaRows(jobTemperature, alphaMax);
        var dbPath = MmcfeDbFixture.DatabasePath(
            sample.Package.JobsRoot,
            sample.Info.JobId,
            sample.Package.Package.MaxJobId);

        var missing = await new MmcfeEvaluation(sample.Package, JobQuery.All).RunWithOutcomesAsync();
        Assert.Equal("RES012", Assert.Single(missing.Failures).Error.Code);

        await MmcfeDbFixture.WriteRunsAsync(
            dbPath,
            sample.Info.JobId,
            [new MmcfeRunSpec("total", rows, 0.0, alphaMax, 2, Status: "failed", ErrorMessage: "broken")]);
        var failed = await new MmcfeEvaluation(sample.Package, JobQuery.All).RunWithOutcomesAsync();
        Assert.Equal("RES012", Assert.Single(failed.Failures).Error.Code);

        var corrupt = rows.Select(static row => row with
        {
            LogDos = row.LogDos.Select(static (value, index) => index == 0 ? value + 1.0 : value).ToArray(),
        }).ToArray();
        await MmcfeDbFixture.WriteRunsAsync(
            dbPath,
            sample.Info.JobId,
            [new MmcfeRunSpec("total", corrupt, 0.0, alphaMax, 2)]);
        var corruptRun = await new MmcfeEvaluation(sample.Package, JobQuery.All).RunWithOutcomesAsync();
        Assert.Equal("RES012", Assert.Single(corruptRun.Failures).Error.Code);

        await MmcfeDbFixture.WriteRunsAsync(
            dbPath,
            sample.Info.JobId,
            [new MmcfeRunSpec("total", rows, 0.0, alphaMax, 1001)]);
        var oversized = await new MmcfeEvaluation(sample.Package, JobQuery.All).RunWithOutcomesAsync();
        Assert.Equal("RES012", Assert.Single(oversized.Failures).Error.Code);
    }

    [Fact]
    public void SummarizeSamplesGroupsByModelSignatureVariantTemperatureAndCells()
    {
        var r1 = Variant("sig-a", "total", 1000, 24, 1.0, 2.0, 3.0);
        var r2 = Variant("sig-a", "total", 1000, 24, 3.0, 4.0, 5.0);
        var r3 = Variant("sig-b", "total", 1000, 24, 10.0, 20.0, 30.0);
        var r4 = Variant("sig-a", "total", 1000, 24, null, null, null);
        var summaries = MmcfeEvaluation.SummarizeSamples([r1, r2, r3, r4]);
        Assert.Equal(2, summaries.Length);
        var groupA = summaries.Single(static summary => summary.ModelSignature == "sig-a");
        Assert.Equal(3, groupA.SampleCount);
        Assert.Equal(2, groupA.FreeEnergySampleCount);
        Assert.Equal(2.0, groupA.MeanFreeEnergyEvPerCell!.Value, 12);
        Assert.Equal(1.0, groupA.SemFreeEnergyEvPerCell!.Value, 12);
        Assert.Equal(3.0, groupA.MeanEnergyEvPerCell!.Value, 12);
        Assert.Equal(4.0, groupA.MeanEntropyEvPerKPerCell!.Value, 12);
        var groupB = summaries.Single(static summary => summary.ModelSignature == "sig-b");
        Assert.Equal(1, groupB.SampleCount);
        Assert.Equal(10.0, groupB.MeanFreeEnergyEvPerCell!.Value);
        Assert.Null(groupB.SemFreeEnergyEvPerCell);

        var single = MmcfeEvaluation.SummarizeSamples([r1]);
        Assert.Equal(1, single[0].SampleCount);
        Assert.Equal(1.0, single[0].MeanFreeEnergyEvPerCell);
        Assert.Null(single[0].SemFreeEnergyEvPerCell);
        var none = MmcfeEvaluation.SummarizeSamples([]);
        Assert.Empty(none);
        Assert.Throws<ArgumentException>(() => MmcfeEvaluation.SummarizeSamples(
            [Variant("sig-a", "total", 1000, 24, double.NaN, 1.0, 1.0)]));
    }

    [Fact]
    public async Task NonCompletedResultRowFailsWithRes012()
    {
        using var temp = new TemporaryDirectory();
        await using var sample = await EvaluationSample.CreateAsync(temp.Path, state: false, status: Mocassin.Results.Store.ResultStatus.Failed);
        var dbPath = MmcfeDbFixture.DatabasePath(
            sample.Package.JobsRoot,
            sample.Info.JobId,
            sample.Package.Package.MaxJobId);
        var jobTemperature = sample.Info.TemperatureK;
        var alphaMax = 2.0 * Math.Log(2.0) * KbEv * jobTemperature;
        await MmcfeDbFixture.WriteAsync(
            dbPath,
            sample.Info.JobId,
            "total",
            BuildThreeAlphaRows(jobTemperature, alphaMax),
            0.0,
            alphaMax,
            2);
        var run = await new MmcfeEvaluation(sample.Package, JobQuery.All).RunWithOutcomesAsync();
        Assert.Equal("RES012", Assert.Single(run.Failures).Error.Code);
    }

    private static List<MmcfeAlphaRow> BuildThreeAlphaRows(double jobTemperature, double alphaMax)
    {
        var rows = new List<MmcfeAlphaRow>();
        var kt = KbEv * jobTemperature;
        for (var index = 0; index <= 2; index++)
        {
            var alpha = index == 2 ? alphaMax : alphaMax * index / 2.0;
            var histogram = new ulong[] { 200, (ulong)(100 / (1 << index)) };
            var logDos = new double[histogram.Length];
            for (var bin = 0; bin < histogram.Length; bin++)
            {
                var energy = bin;
                logDos[bin] = Math.Log(histogram[bin]) + alpha * energy / kt;
            }

            rows.Add(new MmcfeAlphaRow(index, alpha, 0.0, 2.0, histogram, logDos));
        }

        return rows;
    }

    private static MmcfeVariantResult Variant(
        string signature,
        string variant,
        double temperature,
        int cells,
        double? freeEnergy,
        double? meanEnergy,
        double? entropy) =>
        new(
            signature,
            variant,
            temperature,
            cells,
            2,
            freeEnergy,
            meanEnergy,
            entropy,
            []);
}
