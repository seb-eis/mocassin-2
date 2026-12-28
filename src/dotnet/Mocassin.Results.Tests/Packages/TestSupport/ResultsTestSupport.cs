// SPDX-License-Identifier: MIT

using System.Buffers.Binary;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Mocassin.Contracts.State;
using Mocassin.Results.Packages;
using Mocassin.Results.Store;
using Mocassin.Results.Store.Internal;
using MessagePack;

namespace Mocassin.Results.Tests.Packages.TestSupport;

internal static class ResultsTestSupport
{
    private static readonly MessagePackSerializerOptions options =
        MessagePackSerializerOptions.Standard.WithSecurity(MessagePackSecurity.UntrustedData);

    public static async Task CreateStoreAsync(
        string resultsPath,
        string packageSignature,
        int packageFormatVersion = 1,
        params StoreRow[] rows)
    {
        if (File.Exists(resultsPath))
        {
            File.Delete(resultsPath);
        }

        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = resultsPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        };
        await using var connection = new SqliteConnection(builder.ToString());
        await connection.OpenAsync();
        await using (var create = connection.CreateCommand())
        {
            create.CommandText = ResultsStoreSchema.CreateSql;
            await create.ExecuteNonQueryAsync();
        }

        await using (var info = connection.CreateCommand())
        {
            info.CommandText = "INSERT INTO schema_info (key, value) VALUES ($key, $value);";
            var key = info.Parameters.Add("$key", SqliteType.Text);
            var value = info.Parameters.Add("$value", SqliteType.Text);
            foreach (var (entryKey, entryValue) in new[]
                     {
                         ("format_version", "1"),
                         ("app_version", "0.0.0"),
                         ("created_utc", "2026-11-15T12:00:00.0000000+00:00"),
                         ("last_collected_utc", "2026-11-15T12:00:00.0000000+00:00"),
                         ("generator", "mocassin test"),
                         ("package_signature", packageSignature),
                         ("package_format_version", packageFormatVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                     })
            {
                key.Value = entryKey;
                value.Value = entryValue;
                await info.ExecuteNonQueryAsync();
            }
        }

        foreach (var row in rows)
        {
            await using var insert = connection.CreateCommand();
            insert.CommandText = """
                INSERT INTO results (
                    job_id, status, exit_code, started_utc, completed_utc, wall_time_s, stdout,
                    run_state_storage, run_state, run_state_path,
                    prerun_state_storage, prerun_state, prerun_state_path,
                    run_state_sha256, prerun_state_sha256, error_message, updated_utc)
                VALUES (
                    $job_id, $status, $exit_code, $started_utc, $completed_utc, $wall_time_s, $stdout,
                    $run_state_storage, $run_state, $run_state_path,
                    $prerun_state_storage, $prerun_state, $prerun_state_path,
                    $run_state_sha256, $prerun_state_sha256, $error_message, $updated_utc);
                """;
            insert.Parameters.AddWithValue("$job_id", row.JobId);
            insert.Parameters.AddWithValue("$status", ResultStatusValues.ToWire(row.Status));
            insert.Parameters.AddWithValue("$exit_code", row.ExitCode ?? (object)DBNull.Value);
            insert.Parameters.AddWithValue("$started_utc", row.StartedUtc?.ToString("O") ?? (object)DBNull.Value);
            insert.Parameters.AddWithValue("$completed_utc", row.CompletedUtc?.ToString("O") ?? (object)DBNull.Value);
            insert.Parameters.AddWithValue("$wall_time_s", row.WallTimeS ?? (object)DBNull.Value);
            insert.Parameters.AddWithValue("$stdout", row.Stdout ?? (object)DBNull.Value);
            insert.Parameters.AddWithValue("$run_state_storage", row.RunStateStorage);
            insert.Parameters.AddWithValue("$run_state",
                row.RunStateStorage == "embedded" && row.RunState is not null ? row.RunState : DBNull.Value);
            insert.Parameters.AddWithValue("$run_state_path", row.RunStatePath ?? (object)DBNull.Value);
            insert.Parameters.AddWithValue("$prerun_state_storage", row.PreRunStateStorage);
            insert.Parameters.AddWithValue("$prerun_state",
                row.PreRunStateStorage == "embedded" && row.PreRunState is not null ? row.PreRunState : DBNull.Value);
            insert.Parameters.AddWithValue("$prerun_state_path", row.PreRunStatePath ?? (object)DBNull.Value);
            insert.Parameters.AddWithValue("$run_state_sha256", row.RunStateSha256 ?? (object)DBNull.Value);
            insert.Parameters.AddWithValue("$prerun_state_sha256", row.PreRunStateSha256 ?? (object)DBNull.Value);
            insert.Parameters.AddWithValue("$error_message", row.ErrorMessage ?? (object)DBNull.Value);
            insert.Parameters.AddWithValue("$updated_utc", "2026-11-15T12:00:00.0000000+00:00");
            await insert.ExecuteNonQueryAsync();
        }
    }

    public static async Task PutNonDeleteJournalModeAsync(string databasePath, string mode)
    {
        if (mode is not ("TRUNCATE" or "PERSIST"))
        {
            throw new ArgumentOutOfRangeException(nameof(mode), mode, "Expected TRUNCATE or PERSIST.");
        }

        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Pooling = false,
        }.ToString());
        await connection.OpenAsync();
        await using (var pragma = connection.CreateCommand())
        {
            pragma.CommandText = $"PRAGMA journal_mode = {mode};";
            var applied = Convert.ToString(
                await pragma.ExecuteScalarAsync(),
                System.Globalization.CultureInfo.InvariantCulture);
            if (!string.Equals(applied, mode, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"SQLite did not enter {mode} journal mode (got '{applied}').");
            }
        }

        await using (var write = connection.CreateCommand())
        {
            write.CommandText = "CREATE TABLE _journal_probe (x TEXT); DROP TABLE _journal_probe;";
            await write.ExecuteNonQueryAsync();
        }
    }

    public static async Task DuplicateJobRowsAsync(string packagePath, int jobCount)
    {
        if (jobCount <= 1)
        {
            return;
        }

        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = packagePath,
            Pooling = false,
        }.ToString());
        await connection.OpenAsync();
        for (var jobId = 2; jobId <= jobCount; jobId++)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO jobs (
                    job_id, model_id, lattice_id, kind, collection_name, config_name, collection_index,
                    config_index, job_index, temperature_k, electric_field_vm, target_mcsp, write_out_count,
                    pre_run_mcsp, time_limit_s, min_success_rate, lattice_a, lattice_b, lattice_c, doping_info,
                    flags, seed, payload, created_utc)
                SELECT
                    $job, model_id, lattice_id, kind, collection_name, config_name, collection_index,
                    config_index, job_index + $offset, temperature_k, electric_field_vm, target_mcsp,
                    write_out_count, pre_run_mcsp, time_limit_s, min_success_rate, lattice_a, lattice_b,
                    lattice_c, doping_info, flags, seed, payload, created_utc
                FROM jobs WHERE job_id = 1;
                """;
            command.Parameters.AddWithValue("$job", jobId);
            command.Parameters.AddWithValue("$offset", jobId - 1);
            await command.ExecuteNonQueryAsync();
        }
    }

    public static async Task<byte[]> ReadPackageHashAsync(string packagePath) =>
        await Task.FromResult(SHA256.HashData(await File.ReadAllBytesAsync(packagePath)));

    public static string Hex(byte[] bytes) => Convert.ToHexStringLower(bytes);

    public static string HexSha256(byte[] bytes) => Hex(SHA256.HashData(bytes));

    public static McsDocument MakeKmcState(
        JobInfo info,
        Mocassin.Results.Context.ParameterizedModel model,
        string phase = "run",
        string? seedHash = null,
        string? modelSignature = null,
        uint? jobId = null,
        uint[]? latticeSize = null,
        bool mmc = false,
        Action<McsDocument>? configure = null)
    {
        var state = new McsDocument
        {
            Format = "mocassin.mcs",
            FormatVersion = 1,
            Metadata = new McsMetadata
            {
                SolverVersion = "test",
                ModelSignature = modelSignature ?? model.Signature,
                JobId = jobId ?? (uint)info.JobId,
                Kind = mmc ? "mmc" : "kmc",
                Phase = phase,
                CreatedUtc = "2026-11-15T12:00:00Z",
                LatticeSize = latticeSize ?? [(uint)info.LatticeA, (uint)info.LatticeB, (uint)info.LatticeC],
                PositionCount = (uint)model.PositionCount,
                ParticleCount = (uint)model.ParticleCount,
                CellVectorsAngstrom = model.CellVectorsAngstrom
                    .Select(static vector => new[] { vector.X, vector.Y, vector.Z })
                    .ToArray(),
                ParticleCharges = [.. model.ParticleCharges],
                ParticleSymbols = [.. model.ParticleSymbols],
                ParticleVacancyFlags = [.. model.ParticleVacancyFlags],
                TemperatureK = info.TemperatureK,
                ElectricFieldVm = info.ElectricFieldVm,
                ElectricFieldDirection = info.ElectricFieldVm > 0 ? [1.0, 0.0, 0.0] : [0.0, 0.0, 0.0],
                TrackerCounts = new McsTrackerCounts(),
                CycleCount = 0,
                McsCount = 0,
                TargetMcsp = info.TargetMcsp,
                SimulatedTimeS = 0.0,
                WallTimeS = 0.0,
                NormalizationFactor = 1.0,
                FixedNormalizationFactor = 1.0,
                RawMaxJumpProbability = 0.0,
                PrerunGoal = 0,
                TotalGoal = mmc ? 0 : info.TargetMcsp,
                LatticeEnergyEv = 0.0,
                Flags = 0,
                RngAlgorithm = "chacha12-v1",
                RngState = MakeRngState(),
                AbortReason = "completed",
                SeedHash = seedHash ?? new string('a', 64),
                Units = new McsUnits { Energy = "eV", Time = "s", Length = "angstrom", Tracker = "fractional" },
            },
            Lattice = new byte[checked((int)(latticeSize ?? [(uint)info.LatticeA, (uint)info.LatticeB, (uint)info.LatticeC])[0]
                * (int)(latticeSize ?? [(uint)info.LatticeA, (uint)info.LatticeB, (uint)info.LatticeC])[1]
                * (int)(latticeSize ?? [(uint)info.LatticeA, (uint)info.LatticeB, (uint)info.LatticeC])[2]
                * model.PositionCount)],
            Counters = Enumerable.Range(0, model.ParticleCount)
                .Select(static index => new McsCycleCounter { ParticleIndex = (uint)index })
                .ToList(),
            GlobalTrackers = mmc ? null : [],
            MobileTrackers = mmc ? null : [],
            StaticTrackers = mmc ? null : [],
            MobileMapping = mmc ? null : [],
            JumpStatistics = mmc ? null : [],
        };
        configure?.Invoke(state);
        return state;
    }

    public static byte[] SerializeDocument(McsDocument document) =>
        MessagePackSerializer.Serialize(document, options);

    public static byte[] MakeRngState()
    {
        var bytes = new byte[64];
        bytes[0] = (byte)'M';
        bytes[1] = (byte)'C';
        bytes[2] = (byte)'R';
        bytes[3] = (byte)'1';
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4, 4), 1);
        return bytes;
    }

    public static async Task<string> WriteStateAsync(string directory, string name, McsDocument document)
    {
        var bytes = SerializeDocument(document);
        var path = Path.Combine(directory, name);
        await File.WriteAllBytesAsync(path, bytes);
        return path;
    }

    public static async Task<(Mocassin.Results.Context.ParameterizedModel Model, List<JobInfo> Jobs)>
        ReadPackageContextAsync(string packagePath, string resultsPath)
    {
        await CreateStoreAsync(resultsPath, await Task.FromResult(HexSha256(await File.ReadAllBytesAsync(packagePath))));
        await using var package = await ResultPackage.OpenAsync(packagePath, resultsPath);
        var jobs = new List<JobInfo>();
        await foreach (var job in package.QueryJobsAsync(JobQuery.All))
        {
            jobs.Add(job);
        }

        var model = await package.LoadModelAsync(jobs[0].ModelSignature);
        return (model, jobs);
    }

    public static string CreateJobFolder(string root, int jobId, int packageMaxJobId, bool shardLayout = true)
    {
        var directory = root;
        if (shardLayout)
        {
            directory = Path.Combine(root, Mocassin.Results.Collection.JobFolderLayout.ShardName(jobId, packageMaxJobId));
        }

        Directory.CreateDirectory(directory);
        return directory;
    }

    public static string Prefix(int jobId, int packageMaxJobId) =>
        Mocassin.Results.Collection.JobFolderLayout.JobPrefix(jobId, packageMaxJobId);

    public static async Task WriteSolverJsonAsync(
        string directory,
        string prefix,
        int jobId,
        int exitCode,
        string abortReason,
        string? runFile,
        string? preRunFile,
        string seedHash,
        double wallTimeS = 1.25,
        double simulatedTimeS = 0.5,
        string? error = null,
        string createdUtc = "2026-11-15T12:00:00Z",
        int formatVersion = 1,
        bool writeState = true)
    {
        var document = new Dictionary<string, object?>
        {
            ["format"] = "mocassin.solver",
            ["formatVersion"] = formatVersion,
            ["jobId"] = jobId,
            ["exitCode"] = exitCode,
            ["abortReason"] = abortReason,
            ["wallTimeS"] = wallTimeS,
            ["simulatedTimeS"] = simulatedTimeS,
            ["state"] = new Dictionary<string, object?>
            {
                ["run"] = runFile,
                ["prerun"] = preRunFile,
            },
            ["seedHash"] = seedHash,
            ["createdUtc"] = createdUtc,
        };
        if (error is not null)
        {
            document["error"] = error;
        }

        if (!writeState)
        {
            document.Remove("state");
        }

        var path = Path.Combine(directory, prefix + "-solver.json");
        await File.WriteAllTextAsync(path, System.Text.Json.JsonSerializer.Serialize(document));
    }
}

internal sealed record StoreRow(
    int JobId,
    ResultStatus Status = ResultStatus.Completed,
    int? ExitCode = 0,
    DateTimeOffset? StartedUtc = null,
    DateTimeOffset? CompletedUtc = null,
    double? WallTimeS = null,
    string? Stdout = null,
    string RunStateStorage = "embedded",
    byte[]? RunState = null,
    string? RunStatePath = null,
    string PreRunStateStorage = "embedded",
    byte[]? PreRunState = null,
    string? PreRunStatePath = null,
    string? RunStateSha256 = null,
    string? PreRunStateSha256 = null,
    string? ErrorMessage = null)
{
    public static StoreRow Completed(int jobId, byte[]? runState = null, byte[]? preRunState = null) =>
        new(
            jobId,
            RunState: runState,
            PreRunState: preRunState,
            RunStateSha256: runState is null ? null : ResultsTestSupport.HexSha256(runState),
            PreRunStateSha256: preRunState is null ? null : ResultsTestSupport.HexSha256(preRunState));
}
