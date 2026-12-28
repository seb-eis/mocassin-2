// SPDX-License-Identifier: MIT

using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Mocassin.Contracts.State;
using Mocassin.Results.Context;
using Mocassin.Results.Packages;
using Mocassin.Results.Store;
using MessagePack;

namespace Mocassin.Cli.Tests.TestSupport;

/// <summary>
/// Creates synthetic collector/evaluation job folders and <c>.msr</c> stores for CLI tests.
/// </summary>
internal static class EvaluationCliFixture
{
    public const string FixturePackage = "tests/contracts/packages/msl-v1/ceria-temperature-sweep.msl";
    private static readonly MessagePackSerializerOptions Options =
        MessagePackSerializerOptions.Standard.WithSecurity(MessagePackSecurity.UntrustedData);

    public static string FixturePath => RepositoryPaths.Combine(FixturePackage);

    public static string Hash(string path) =>
        Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

    public static async Task<(ParameterizedModel Model, JobInfo Info, int MaxJobId)> ReadModelAndJobAsync(
        string packagePath,
        int jobId)
    {
        var probeDirectory = Path.Combine(Path.GetTempPath(), "mocassin-cli-probe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(probeDirectory);
        try
        {
            var probeStore = Path.Combine(probeDirectory, "probe.msr");
            await CreateStoreAsync(
                probeStore,
                Hash(packagePath),
                rows: [new CliStoreRow(jobId, ResultStatus.Completed, ExitCode: 0)]);
            await using var package = await ResultPackage.OpenAsync(packagePath, probeStore);
            var context = await package.LoadJobAsync(jobId);
            var result = (context.Model, context.Info, package.Package.MaxJobId);
            await context.DisposeAsync();
            return result;
        }
        finally
        {
            try
            {
                Directory.Delete(probeDirectory, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    public static async Task<McsDocument> BuildRichStateAsync(string packagePath, int jobId)
    {
        var (model, info, _) = await ReadModelAndJobAsync(packagePath, jobId);
        var particles = Enumerable.Range(1, model.ParticleCount - 1)
            .Where(index => !model.ParticleVacancyFlags[index] && model.ParticleCharges[index] != 0)
            .Take(2)
            .ToArray();
        var center = particles[0];
        var target = particles.Length > 1 ? particles[1] : center;
        var totalEnvironments = checked(info.LatticeA * info.LatticeB * info.LatticeC * model.PositionCount);
        var lattice = new byte[totalEnvironments];
        lattice[0] = (byte)center;
        if (totalEnvironments > 1)
        {
            lattice[1] = (byte)target;
        }

        var mapping = new List<uint> { 0 };
        if (totalEnvironments > 1)
        {
            mapping.Add(1);
        }

        var document = new McsDocument
        {
            Format = "mocassin.mcs",
            FormatVersion = 1,
            Metadata = new McsMetadata
            {
                SolverVersion = "fixture",
                ModelSignature = model.Signature,
                JobId = (uint)jobId,
                Kind = info.Kind == Mocassin.Core.Model.Simulations.SimulationKind.Mmc ? "mmc" : "kmc",
                Phase = "run",
                CreatedUtc = "2026-11-15T12:00:00Z",
                LatticeSize = [(uint)info.LatticeA, (uint)info.LatticeB, (uint)info.LatticeC],
                PositionCount = (uint)model.PositionCount,
                ParticleCount = (uint)model.ParticleCount,
                CellVectorsAngstrom = model.CellVectorsAngstrom.Select(static v => new[] { v.X, v.Y, v.Z }).ToArray(),
                ParticleCharges = [.. model.ParticleCharges],
                ParticleSymbols = [.. model.ParticleSymbols],
                ParticleVacancyFlags = [.. model.ParticleVacancyFlags],
                TemperatureK = info.TemperatureK,
                ElectricFieldVm = info.ElectricFieldVm,
                ElectricFieldDirection = info.ElectricFieldVm > 0 ? [1.0, 0.0, 0.0] : [0.0, 0.0, 0.0],
                TrackerCounts = new McsTrackerCounts(),
                CycleCount = 14,
                McsCount = 14,
                TargetMcsp = info.TargetMcsp,
                SimulatedTimeS = 2.0,
                WallTimeS = 1.0,
                NormalizationFactor = 1.0,
                FixedNormalizationFactor = 1.0,
                RawMaxJumpProbability = 0.0,
                PrerunGoal = 0,
                TotalGoal = info.TargetMcsp,
                LatticeEnergyEv = 0.0,
                Flags = 0,
                RngAlgorithm = "chacha12-v1",
                RngState = RngState(),
                AbortReason = "completed",
                SeedHash = new string('a', 64),
                Units = new McsUnits { Energy = "eV", Time = "s", Length = "angstrom", Tracker = "fractional" },
            },
            Lattice = lattice,
            Counters = Enumerable.Range(0, model.ParticleCount)
                .Select(static index => new McsCycleCounter { ParticleIndex = (uint)index })
                .ToList(),
            GlobalTrackers = [],
            MobileTrackers = [],
            StaticTrackers = [],
            MobileMapping = [],
            JumpStatistics = [],
        };
        document.Counters[center].Success = 10;
        document.MobileMapping = mapping;
        document.MobileTrackers = [.. mapping.Select((_, index) => new McsVector3(index == 0 ? 0.2 : 0.0, 0, 0))];
        document.Metadata.TrackerCounts.Mobile = (uint)mapping.Count;

        // Preserve a valid jump-logging set when the model has a global tracker mapping.
        var globalIndex = -1;
        var globalParticle = center;
        var transitionIndex = 0;
        for (var collection = 0; collection < model.Transitions.JumpCollections.Length && globalIndex < 0; collection++)
        {
            for (var particle = 1; particle < model.ParticleCount; particle++)
            {
                var index = model.Transitions.GlobalTrackerMapping[collection * model.ParticleCount + particle];
                if (index >= 0)
                {
                    globalIndex = index;
                    globalParticle = particle;
                    transitionIndex = collection;
                    break;
                }
            }
        }

        if (globalIndex >= 0)
        {
            document.Metadata.TrackerCounts.Global = (uint)(globalIndex + 1);
            var globals = new McsVector3[globalIndex + 1];
            for (var index = 0; index < globals.Length; index++)
            {
                globals[index] = new McsVector3(0, 0, 0);
            }

            globals[globalIndex] = new McsVector3(0.2, 0, 0);
            document.GlobalTrackers = [.. globals];
            document.JumpStatistics =
            [
                .. Enumerable.Range(0, globalIndex + 1).Select(index =>
                    new McsJumpStatistics
                    {
                        GlobalTrackerIndex = (uint)index,
                        ParticleIndex = (uint)globalParticle,
                        TransitionIndex = (uint)transitionIndex,
                        AcceptedCount = 5,
                        Edge = Histogram(5),
                        PositiveConfiguration = Histogram(0),
                        NegativeConfiguration = Histogram(0),
                        Total = Histogram(5),
                    }),
            ];
        }

        // Keep a valid static tracker array up to the first mapped static tracker.
        var staticOffset = -1;
        var staticParticle = center;
        var staticPosition = 0;
        for (var position = 0; position < model.PositionCount && staticOffset < 0; position++)
        {
            for (var particle = 1; particle < model.ParticleCount; particle++)
            {
                var offset = model.Transitions.StaticTrackerMapping[position * model.ParticleCount + particle];
                if (offset >= 0)
                {
                    staticOffset = offset;
                    staticParticle = particle;
                    staticPosition = position;
                    break;
                }
            }
        }

        if (staticOffset >= 0)
        {
            document.Metadata.TrackerCounts.Static = (uint)(staticOffset + 1);
            var staticTrackers = new McsVector3[staticOffset + 1];
            for (var index = 0; index < staticTrackers.Length; index++)
            {
                staticTrackers[index] = new McsVector3(0, 0, 0);
            }

            staticTrackers[staticOffset] = new McsVector3(0.1, 0.1, 0);
            document.StaticTrackers = [.. staticTrackers];
            _ = staticParticle;
            _ = staticPosition;
        }

        return document;
    }

    public static byte[] Serialize(McsDocument document) => MessagePackSerializer.Serialize(document, Options);

    public static async Task CreateStateStoreAsync(string packagePath, string resultsPath, int jobId) =>
        await CreateMultiStateStoreAsync(packagePath, resultsPath, [jobId]);

    public static async Task CreateMultiStateStoreAsync(
        string packagePath,
        string resultsPath,
        IReadOnlyList<int> jobIds)
    {
        var rows = new List<CliStoreRow>();
        foreach (var jobId in jobIds)
        {
            var document = await BuildRichStateAsync(packagePath, jobId);
            var bytes = Serialize(document);
            rows.Add(new CliStoreRow(
                jobId,
                ResultStatus.Completed,
                ExitCode: 0,
                RunState: bytes,
                RunStateSha256: Convert.ToHexStringLower(SHA256.HashData(bytes))));
        }

        await CreateStoreAsync(resultsPath, Hash(packagePath), rows: [.. rows]);
    }

    public static async Task CreateStoreAsync(
        string resultsPath,
        string packageSignature,
        int packageFormatVersion = 1,
        params CliStoreRow[] rows)
    {
        if (File.Exists(resultsPath))
        {
            File.Delete(resultsPath);
        }

        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = resultsPath,
            Pooling = false,
        }.ToString());
        await connection.OpenAsync();
        await using (var create = connection.CreateCommand())
        {
            create.CommandText = """
                PRAGMA journal_mode = DELETE;
                PRAGMA foreign_keys = ON;
                CREATE TABLE schema_info (key TEXT PRIMARY KEY, value TEXT NOT NULL);
                CREATE TABLE results (
                    job_id INTEGER PRIMARY KEY,
                    status TEXT NOT NULL CHECK (status IN ('pending','running','completed','failed','cancelled','aborted')),
                    exit_code INTEGER,
                    started_utc TEXT,
                    completed_utc TEXT,
                    wall_time_s REAL,
                    stdout TEXT,
                    run_state_storage TEXT NOT NULL DEFAULT 'embedded' CHECK (run_state_storage IN ('embedded','external')),
                    run_state BLOB,
                    run_state_path TEXT,
                    prerun_state_storage TEXT NOT NULL DEFAULT 'embedded' CHECK (prerun_state_storage IN ('embedded','external')),
                    prerun_state BLOB,
                    prerun_state_path TEXT,
                    run_state_sha256 TEXT,
                    prerun_state_sha256 TEXT,
                    error_message TEXT,
                    updated_utc TEXT NOT NULL
                );
                CREATE INDEX ix_results_status ON results(status);
                """;
            await create.ExecuteNonQueryAsync();
        }

        await using (var info = connection.CreateCommand())
        {
            info.CommandText = "INSERT INTO schema_info (key, value) VALUES ($key, $value);";
            var key = info.Parameters.Add("$key", SqliteType.Text);
            var value = info.Parameters.Add("$value", SqliteType.Text);
            foreach (var pair in new[]
                     {
                         ("format_version", "1"),
                         ("app_version", "0.0.0"),
                         ("created_utc", "2026-11-15T12:00:00+00:00"),
                         ("last_collected_utc", "2026-11-15T12:00:00+00:00"),
                         ("generator", "mocassin test"),
                         ("package_signature", packageSignature),
                         ("package_format_version", packageFormatVersion.ToString(CultureInfo.InvariantCulture)),
                     })
            {
                key.Value = pair.Item1;
                value.Value = pair.Item2;
                await info.ExecuteNonQueryAsync();
            }
        }

        foreach (var row in rows)
        {
            await using var insert = connection.CreateCommand();
            insert.CommandText = """
                INSERT INTO results (
                    job_id, status, exit_code, completed_utc, wall_time_s, stdout,
                    run_state_storage, run_state, run_state_sha256, updated_utc)
                VALUES ($job, $status, $exit, $completed, 1.0, '', 'embedded', $state, $hash, '2026-11-15T12:00:00+00:00');
                """;
            insert.Parameters.AddWithValue("$job", row.JobId);
            insert.Parameters.AddWithValue("$status", ResultStatusValues.ToWire(row.Status));
            insert.Parameters.AddWithValue("$exit", row.ExitCode ?? (object)DBNull.Value);
            insert.Parameters.AddWithValue("$completed", "2026-11-15T12:00:00+00:00");
            insert.Parameters.AddWithValue("$state", row.RunState is null ? DBNull.Value : row.RunState);
            insert.Parameters.AddWithValue("$hash", row.RunStateSha256 ?? (object)DBNull.Value);
            await insert.ExecuteNonQueryAsync();
        }
    }

    public static async Task<string> CreateMmcfeDatabaseAsync(
        string jobsRoot,
        int jobId,
        int packageMaxJobId,
        double jobTemperatureK)
    {
        var shard = ShardName(jobId, packageMaxJobId);
        var prefix = Prefix(jobId, packageMaxJobId);
        var directory = Path.Combine(jobsRoot, shard);
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, prefix + "-mmcfe.db");
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        var alphaMax = 2.0 * Math.Log(2.0) * 8.617333262e-5 * jobTemperatureK;
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Pooling = false,
        }.ToString());
        await connection.OpenAsync();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                CREATE TABLE schema_info (key TEXT PRIMARY KEY, value TEXT NOT NULL);
                CREATE TABLE mmcfe_runs (
                    run_id INTEGER PRIMARY KEY, job_id INTEGER NOT NULL, variant TEXT NOT NULL DEFAULT 'total',
                    alpha_count INTEGER NOT NULL, alpha_min REAL NOT NULL, alpha_max REAL NOT NULL,
                    cycles_per_alpha INTEGER NOT NULL, relax_cycles INTEGER NOT NULL, seed_hash TEXT NOT NULL,
                    status TEXT NOT NULL CHECK (status IN ('running','completed','failed','cancelled')),
                    started_utc TEXT NOT NULL, completed_utc TEXT, error_message TEXT,
                    UNIQUE (job_id, variant));
                CREATE TABLE mmcfe_alpha (
                    run_id INTEGER NOT NULL REFERENCES mmcfe_runs(run_id), alpha_index INTEGER NOT NULL,
                    alpha REAL NOT NULL, cycles INTEGER NOT NULL, accepted INTEGER NOT NULL,
                    energy_min_ev REAL NOT NULL, energy_max_ev REAL NOT NULL, bin_count INTEGER NOT NULL,
                    histogram BLOB NOT NULL, log_dos BLOB NOT NULL, underflow INTEGER NOT NULL,
                    overflow INTEGER NOT NULL, updated_utc TEXT NOT NULL, PRIMARY KEY (run_id, alpha_index));
                CREATE TABLE mmcfe_resume (
                    run_id INTEGER PRIMARY KEY REFERENCES mmcfe_runs(run_id), state BLOB NOT NULL,
                    state_sha256 TEXT NOT NULL, updated_utc TEXT NOT NULL);
                INSERT INTO schema_info (key, value) VALUES
                    ('format_version', '1'), ('app_version', '19.0.0'), ('generator', 'mocassin test');
                """;
            await command.ExecuteNonQueryAsync();
        }

        await using (var run = connection.CreateCommand())
        {
            run.CommandText = """
                INSERT INTO mmcfe_runs (run_id, job_id, variant, alpha_count, alpha_min, alpha_max,
                    cycles_per_alpha, relax_cycles, seed_hash, status, started_utc, completed_utc)
                VALUES (1, $job, 'total', 2, 0.0, $max, 1, 0, $seed, 'completed',
                    '2026-11-15T12:00:00Z', '2026-11-15T12:00:01Z');
                """;
            run.Parameters.AddWithValue("$job", jobId);
            run.Parameters.AddWithValue("$max", alphaMax);
            run.Parameters.AddWithValue("$seed", new string('a', 64));
            await run.ExecuteNonQueryAsync();
        }

        var kt = 8.617333262e-5 * jobTemperatureK;
        for (var index = 0; index <= 2; index++)
        {
            var alpha = index == 2 ? alphaMax : alphaMax * index / 2.0;
            var histogram = new ulong[] { 200, (ulong)(100 / (1 << index)) };
            var logDos = histogram.Select((count, bin) => Math.Log(count) + alpha * bin / kt).ToArray();
            await using var alphaCommand = connection.CreateCommand();
            alphaCommand.CommandText = """
                INSERT INTO mmcfe_alpha (run_id, alpha_index, alpha, cycles, accepted,
                    energy_min_ev, energy_max_ev, bin_count, histogram, log_dos,
                    underflow, overflow, updated_utc)
                VALUES (1, $index, $alpha, $cycles, $cycles, 0.0, 2.0, 2, $hist, $logdos, 0, 0,
                    '2026-11-15T12:00:01Z');
                """;
            alphaCommand.Parameters.AddWithValue("$index", index);
            alphaCommand.Parameters.AddWithValue("$alpha", alpha);
            alphaCommand.Parameters.AddWithValue("$cycles", (long)histogram.Sum(static value => (long)value));
            alphaCommand.Parameters.AddWithValue("$hist", MessagePackSerializer.Serialize(histogram));
            alphaCommand.Parameters.AddWithValue("$logdos", MessagePackSerializer.Serialize(logDos));
            await alphaCommand.ExecuteNonQueryAsync();
        }

        return path;
    }

    public static async Task WriteJobFolderAsync(
        string jobsRoot,
        int jobId,
        int packageMaxJobId,
        McsDocument document,
        string? extension = null)
    {
        var shard = ShardName(jobId, packageMaxJobId);
        var prefix = Prefix(jobId, packageMaxJobId);
        var directory = Path.Combine(jobsRoot, shard);
        Directory.CreateDirectory(directory);
        var statePath = Path.Combine(directory, prefix + "-run.mcs");
        await File.WriteAllBytesAsync(statePath, Serialize(document));
        var summary = new Dictionary<string, object?>
        {
            ["format"] = "mocassin.solver",
            ["formatVersion"] = 1,
            ["jobId"] = jobId,
            ["exitCode"] = 0,
            ["abortReason"] = "completed",
            ["wallTimeS"] = 1.0,
            ["simulatedTimeS"] = document.Metadata.SimulatedTimeS,
            ["state"] = new Dictionary<string, object?> { ["run"] = prefix + "-run.mcs", ["prerun"] = null },
            ["seedHash"] = document.Metadata.SeedHash,
            ["createdUtc"] = "2026-11-15T12:00:00Z",
        };
        _ = extension;
        await File.WriteAllTextAsync(
            Path.Combine(directory, prefix + "-solver.json"),
            System.Text.Json.JsonSerializer.Serialize(summary));
    }

    private static string ShardName(int jobId, int packageMaxJobId)
    {
        var width = Math.Max(4, packageMaxJobId.ToString(CultureInfo.InvariantCulture).Length);
        var bucket = jobId / 1000;
        var start = bucket * 1000;
        var end = start + 999;
        return start.ToString($"D{width}", CultureInfo.InvariantCulture) + "-" +
               end.ToString($"D{width}", CultureInfo.InvariantCulture);
    }

    private static string Prefix(int jobId, int packageMaxJobId)
    {
        var width = Math.Max(4, packageMaxJobId.ToString(CultureInfo.InvariantCulture).Length);
        return jobId.ToString($"D{width}", CultureInfo.InvariantCulture);
    }

    private static McsHistogram Histogram(ulong count)
    {
        var bins = new ulong[1000];
        bins[0] = count;
        return new McsHistogram { MinEv = 0, MaxEv = 1, Bins = bins };
    }

    private static byte[] RngState()
    {
        var bytes = new byte[64];
        bytes[0] = (byte)'M';
        bytes[1] = (byte)'C';
        bytes[2] = (byte)'R';
        bytes[3] = (byte)'1';
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4, 4), 1);
        return bytes;
    }
}

internal sealed record CliStoreRow(
    int JobId,
    ResultStatus Status,
    int? ExitCode,
    byte[]? RunState = null,
    string? RunStateSha256 = null);
