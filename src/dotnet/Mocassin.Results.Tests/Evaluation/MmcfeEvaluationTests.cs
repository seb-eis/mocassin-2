// SPDX-License-Identifier: MIT

using Microsoft.Data.Sqlite;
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
    private const double kbEv = 8.617333262e-5;

    [Fact]
    public async Task TwoStateAnalyticFreeEnergyUsesPerCellNormalizationAndOverrideTemperature()
    {
        using var temp = new TemporaryDirectory();
        await using var sample = await EvaluationSample.CreateAsync(temp.Path, state: false);
        var jobTemperature = sample.Info.TemperatureK;
        var alphaMax = 2.0 * Math.Log(2.0) * kbEv * jobTemperature;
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
        var term1 = -ln2 - 1.0 / (kbEv * evaluationTemperature);
        var partition = 1.0 + Math.Exp(term1);
        var expectedF = -kbEv * evaluationTemperature * Math.Log(partition) / cells;
        var expectedU = (Math.Exp(term1) / partition) / cells;
        var expectedS = ((Math.Exp(term1) / partition) - (-kbEv * evaluationTemperature * Math.Log(partition))) /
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
        var alphaMax = 2.0 * Math.Log(2.0) * kbEv * jobTemperature;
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
        var alphaMax = 2.0 * Math.Log(2.0) * kbEv * jobTemperature;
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
        var alphaMax = 2.0 * Math.Log(2.0) * kbEv * jobTemperature;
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

    [Fact]
    public async Task ConstantDosMultiAlphaChainAlignsOffsetsRelativeToReferenceRow()
    {
        using var temp = new TemporaryDirectory();
        await using var sample = await EvaluationSample.CreateAsync(temp.Path, state: false);
        var temperature = sample.Info.TemperatureK;
        var alphaMax = kbEv * temperature * Math.Log(4.0);
        Assert.InRange(alphaMax, 0.0, 1.0);
        var rows = BuildConstantDosRows(temperature, alphaMax);
        var dbPath = MmcfeDbFixture.DatabasePath(
            sample.Package.JobsRoot,
            sample.Info.JobId,
            sample.Package.Package.MaxJobId);
        await MmcfeDbFixture.WriteAsync(dbPath, sample.Info.JobId, "total", rows, 0.0, alphaMax, 2);

        var result = Assert.Single(await new MmcfeEvaluation(sample.Package, JobQuery.All).RunAsync());
        var variant = Assert.Single(result.Variants);
        var cells = checked(sample.Info.LatticeA * sample.Info.LatticeB * sample.Info.LatticeC);
        Assert.Equal(4, variant.EnergyCurve.Length);
        for (var index = 0; index < 4; index++)
        {
            Assert.Equal(index / (double)cells, variant.EnergyCurve[index].EnergyEvPerCell, 12);
            Assert.Equal(0.0, variant.EnergyCurve[index].LogDensityOfStatesPerCell, 9);
        }

        var spread = variant.EnergyCurve.Max(static point => point.LogDensityOfStatesPerCell) -
                     variant.EnergyCurve.Min(static point => point.LogDensityOfStatesPerCell);
        Assert.True(spread < 1e-6, $"Constant-DOS combined log curve spread was {spread}.");
    }

    [Fact]
    public async Task DifferingSupportMultiAlphaChainIncludesAccumulatedOffsets()
    {
        using var temp = new TemporaryDirectory();
        await using var sample = await EvaluationSample.CreateAsync(temp.Path, state: false);
        var temperature = sample.Info.TemperatureK;
        const double alphaMax = 0.1;
        var histogram = new[]
        {
            new ulong[] { 100, 200, 0, 0 },
            new ulong[] { 0, 150, 300, 0 },
            new ulong[] { 0, 0, 500, 700 },
        };
        var alphas = new[] { 0.0, 0.05, 0.1 };
        var rows = new List<MmcfeAlphaRow>();
        for (var index = 0; index < 3; index++)
        {
            var alpha = alphas[index];
            var logDos = new double[4];
            for (var bin = 0; bin < 4; bin++)
            {
                logDos[bin] = histogram[index][bin] == 0
                    ? double.NegativeInfinity
                    : Math.Log(histogram[index][bin]) + alpha * bin / (kbEv * temperature);
            }

            rows.Add(new MmcfeAlphaRow(index, alpha, 0.0, 4.0, histogram[index], logDos));
        }

        var dbPath = MmcfeDbFixture.DatabasePath(
            sample.Package.JobsRoot,
            sample.Info.JobId,
            sample.Package.Package.MaxJobId);
        await MmcfeDbFixture.WriteAsync(dbPath, sample.Info.JobId, "total", rows, 0.0, alphaMax, 2);
        var result = Assert.Single(await new MmcfeEvaluation(sample.Package, JobQuery.All).RunAsync());
        var variant = Assert.Single(result.Variants);
        var cells = checked(sample.Info.LatticeA * sample.Info.LatticeB * sample.Info.LatticeC);
        double LogG(int row, int energy) =>
            Math.Log(histogram[row][energy]) + alphas[row] * energy / (kbEv * temperature);
        var c2 = 0.0;
        var c1 = LogG(2, 2) - LogG(1, 2);
        var c0 = LogG(1, 1) + c1 - LogG(0, 1);
        Assert.True(c0 > c1 && c1 > 0);
        var expected = new[]
        {
            LogG(0, 0) + c0,
            ((200.0 * (LogG(0, 1) + c0)) + (150.0 * (LogG(1, 1) + c1))) / 350.0,
            ((300.0 * (LogG(1, 2) + c1)) + (500.0 * (LogG(2, 2) + c2))) / 800.0,
            LogG(2, 3) + c2,
        };
        var maxLog = expected.Max();
        Assert.Equal(4, variant.EnergyCurve.Length);
        for (var index = 0; index < 4; index++)
        {
            Assert.Equal(index / (double)cells, variant.EnergyCurve[index].EnergyEvPerCell, 12);
            Assert.Equal((expected[index] - maxLog) / cells, variant.EnergyCurve[index].LogDensityOfStatesPerCell, 9);
        }
    }

    private static List<MmcfeAlphaRow> BuildThreeAlphaRows(double jobTemperature, double alphaMax)
    {
        var rows = new List<MmcfeAlphaRow>();
        var kt = kbEv * jobTemperature;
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

    [Fact]
    public async Task MultiAlphaAlignmentUsesInterpolatedTargetHistogramOuterWeight()
    {
        using var temp = new TemporaryDirectory();
        await using var sample = await EvaluationSample.CreateAsync(temp.Path, state: false);
        var temperature = sample.Info.TemperatureK;
        const double alphaMax = 0.08;
        var histogram = new[]
        {
            new ulong[] { 5, 40, 7, 60, 9 },
            new ulong[] { 70, 3, 80, 2, 90 },
        };
        var alphas = new[] { 0.0, alphaMax };
        var rows = new List<MmcfeAlphaRow>();
        for (var index = 0; index < 2; index++)
        {
            var alpha = alphas[index];
            var logDos = new double[5];
            for (var bin = 0; bin < 5; bin++)
            {
                logDos[bin] = Math.Log(histogram[index][bin]) + alpha * bin / (kbEv * temperature);
            }

            rows.Add(new MmcfeAlphaRow(index, alpha, 0.0, 5.0, histogram[index], logDos));
        }

        var dbPath = MmcfeDbFixture.DatabasePath(
            sample.Package.JobsRoot,
            sample.Info.JobId,
            sample.Package.Package.MaxJobId);
        await MmcfeDbFixture.WriteAsync(dbPath, sample.Info.JobId, "total", rows, 0.0, alphaMax, 1);
        var result = Assert.Single(await new MmcfeEvaluation(sample.Package, JobQuery.All).RunAsync());
        var variant = Assert.Single(result.Variants);
        var cells = checked(sample.Info.LatticeA * sample.Info.LatticeB * sample.Info.LatticeC);
        double LogG(int row, int bin) => Math.Log(histogram[row][bin]) + alphas[row] * bin / (kbEv * temperature);
        var weights0 = histogram[0].Select(static count => (double)count).ToArray();
        var weights1 = histogram[1].Select(static count => (double)count).ToArray();
        var offset = Enumerable.Range(0, 5)
            .Sum(bin => weights0[bin] * (LogG(1, bin) - LogG(0, bin))) / weights0.Sum();
        var flatOffset = Enumerable.Range(0, 5)
            .Average(bin => LogG(1, bin) - LogG(0, bin));
        Assert.True(Math.Abs(offset - flatOffset) > 0.1);
        var combined = Enumerable.Range(0, 5)
            .Select(bin =>
                ((weights0[bin] * (LogG(0, bin) + offset)) + (weights1[bin] * LogG(1, bin))) /
                (weights0[bin] + weights1[bin]))
            .ToArray();
        var maxLog = combined.Max();
        Assert.Equal(5, variant.EnergyCurve.Length);
        for (var bin = 0; bin < 5; bin++)
        {
            Assert.Equal(bin / (double)cells, variant.EnergyCurve[bin].EnergyEvPerCell, 12);
            Assert.Equal((combined[bin] - maxLog) / cells, variant.EnergyCurve[bin].LogDensityOfStatesPerCell, 9);
        }
    }

    [Theory]
    [InlineData("TRUNCATE")]
    [InlineData("PERSIST")]
    public async Task NonDeleteJournalMmcfeDatabaseIsRejectedWithoutMutation(string mode)
    {
        using var temp = new TemporaryDirectory();
        await using var sample = await EvaluationSample.CreateAsync(temp.Path, state: false);
        var jobTemperature = sample.Info.TemperatureK;
        var alphaMax = 2.0 * Math.Log(2.0) * kbEv * jobTemperature;
        var dbPath = MmcfeDbFixture.DatabasePath(
            sample.Package.JobsRoot,
            sample.Info.JobId,
            sample.Package.Package.MaxJobId);
        await MmcfeDbFixture.WriteAsync(
            dbPath,
            sample.Info.JobId,
            "total",
            BuildThreeAlphaRows(jobTemperature, alphaMax),
            0.0,
            alphaMax,
            2);
        await ResultsTestSupport.PutNonDeleteJournalModeAsync(dbPath, mode);
        var journalPath = dbPath + "-journal";
        Assert.True(File.Exists(journalPath));
        var bytesBefore = await File.ReadAllBytesAsync(dbPath);
        var journalBefore = await File.ReadAllBytesAsync(journalPath);
        var directory = Path.GetDirectoryName(dbPath)!;
        var entriesBefore = Directory.EnumerateFileSystemEntries(directory).Order(StringComparer.Ordinal).ToArray();

        var run = await new MmcfeEvaluation(sample.Package, JobQuery.All).RunWithOutcomesAsync();
        Assert.Equal("RES012", Assert.Single(run.Failures).Error.Code);
        Assert.Equal(bytesBefore, await File.ReadAllBytesAsync(dbPath));
        Assert.Equal(journalBefore, await File.ReadAllBytesAsync(journalPath));
        Assert.Equal(
            entriesBefore,
            Directory.EnumerateFileSystemEntries(directory).Order(StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public async Task WalModeMmcfeDatabaseIsRejectedWithoutCreatingSidecars()
    {
        using var temp = new TemporaryDirectory();
        await using var sample = await EvaluationSample.CreateAsync(temp.Path, state: false);
        var jobTemperature = sample.Info.TemperatureK;
        var alphaMax = 2.0 * Math.Log(2.0) * kbEv * jobTemperature;
        var dbPath = MmcfeDbFixture.DatabasePath(
            sample.Package.JobsRoot,
            sample.Info.JobId,
            sample.Package.Package.MaxJobId);
        await MmcfeDbFixture.WriteAsync(
            dbPath,
            sample.Info.JobId,
            "total",
            BuildThreeAlphaRows(jobTemperature, alphaMax),
            0.0,
            alphaMax,
            2);
        await using (var connection = await PackageTestSupport.OpenReadWriteAsync(dbPath))
        {
            await PackageTestSupport.ExecuteAsync(connection, "PRAGMA journal_mode = WAL;");
            await PackageTestSupport.ExecuteAsync(connection, "PRAGMA wal_checkpoint(TRUNCATE);");
        }

        Assert.False(File.Exists(dbPath + "-wal"));
        Assert.False(File.Exists(dbPath + "-shm"));
        var bytesBefore = await File.ReadAllBytesAsync(dbPath);
        var run = await new MmcfeEvaluation(sample.Package, JobQuery.All).RunWithOutcomesAsync();
        Assert.Equal("RES012", Assert.Single(run.Failures).Error.Code);
        Assert.False(File.Exists(dbPath + "-wal"));
        Assert.False(File.Exists(dbPath + "-shm"));
        Assert.Equal(bytesBefore, await File.ReadAllBytesAsync(dbPath));
    }

    [Fact]
    public async Task MalformedNullableMmcfeColumnsFailClosedWithRes012()
    {
        using var temp = new TemporaryDirectory();
        await using var sample = await EvaluationSample.CreateAsync(temp.Path, state: false);
        var dbPath = MmcfeDbFixture.DatabasePath(
            sample.Package.JobsRoot,
            sample.Info.JobId,
            sample.Package.Package.MaxJobId);
        if (File.Exists(dbPath))
        {
            File.Delete(dbPath);
        }

        await using (var connection = new SqliteConnection(
                         new SqliteConnectionStringBuilder { DataSource = dbPath, Pooling = false }.ToString()))
        {
            await connection.OpenAsync();
            await using var create = connection.CreateCommand();
            create.CommandText = """
                CREATE TABLE schema_info (key TEXT, value TEXT);
                CREATE TABLE mmcfe_runs (
                    run_id INTEGER, job_id INTEGER, variant TEXT, alpha_count INTEGER, alpha_min REAL,
                    alpha_max REAL, cycles_per_alpha INTEGER, relax_cycles INTEGER, seed_hash TEXT, status TEXT);
                CREATE TABLE mmcfe_alpha (
                    run_id INTEGER, alpha_index INTEGER, alpha REAL, cycles INTEGER, accepted INTEGER,
                    energy_min_ev REAL, energy_max_ev REAL, bin_count INTEGER, histogram BLOB,
                    log_dos BLOB, underflow INTEGER, overflow INTEGER);
                CREATE TABLE mmcfe_resume (run_id INTEGER, state BLOB, state_sha256 TEXT, updated_utc TEXT);
                INSERT INTO schema_info VALUES ('format_version', '1');
                INSERT INTO schema_info VALUES ('app_version', '19.0.0');
                INSERT INTO schema_info VALUES ('generator', 'malformed test');
                """;
            await create.ExecuteNonQueryAsync();
            await using var run = connection.CreateCommand();
            run.CommandText = """
                INSERT INTO mmcfe_runs (
                    run_id, job_id, variant, alpha_count, alpha_min, alpha_max, cycles_per_alpha,
                    relax_cycles, seed_hash, status)
                VALUES (1, $job, 'total', 1, 0.0, 0.1, 0, 0, $seed, NULL);
                """;
            run.Parameters.AddWithValue("$job", sample.Info.JobId);
            run.Parameters.AddWithValue("$seed", new string('a', 64));
            await run.ExecuteNonQueryAsync();
        }

        var runResult = await new MmcfeEvaluation(sample.Package, JobQuery.All).RunWithOutcomesAsync();
        Assert.Equal("RES012", Assert.Single(runResult.Failures).Error.Code);
    }

    private static List<MmcfeAlphaRow> BuildConstantDosRows(double temperature, double alphaMax)
    {
        var normalizations = new ulong[] { 100000, 200000, 400000 };
        var rows = new List<MmcfeAlphaRow>();
        for (var index = 0; index < 3; index++)
        {
            var alpha = index == 2 ? alphaMax : alphaMax * index / 2.0;
            var kt = kbEv * temperature;
            var histogram = new ulong[4];
            var logDos = new double[4];
            for (var bin = 0; bin < 4; bin++)
            {
                var probability = Math.Exp(-alpha * bin / kt);
                histogram[bin] = checked((ulong)Math.Round(normalizations[index] * probability));
                logDos[bin] = Math.Log(histogram[bin]) + alpha * bin / kt;
            }

            rows.Add(new MmcfeAlphaRow(index, alpha, 0.0, 4.0, histogram, logDos));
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
