// SPDX-License-Identifier: MIT

using Microsoft.Data.Sqlite;
using MessagePack;
using Mocassin.Results.Store.Internal;

namespace Mocassin.Results.Evaluation;

internal sealed record MmcfeRow(
    int AlphaIndex,
    double Alpha,
    double MinEv,
    double MaxEv,
    int BinCount,
    ulong[] Histogram,
    double[] LogDos,
    ulong Underflow,
    ulong Overflow);

internal sealed record MmcfeRun(string Variant, MmcfeRow[] Rows);

internal static class MmcfeDatabase
{
    private static readonly string[] requiredRunColumns =
    [
        "run_id", "job_id", "variant", "alpha_count", "alpha_min", "alpha_max", "cycles_per_alpha",
        "relax_cycles", "seed_hash", "status",
    ];

    private static readonly string[] requiredAlphaColumns =
    [
        "run_id", "alpha_index", "alpha", "cycles", "accepted", "energy_min_ev", "energy_max_ev",
        "bin_count", "histogram", "log_dos", "underflow", "overflow",
    ];

    public static bool TryRead(
        string path,
        int jobId,
        double temperatureK,
        out List<MmcfeRun> runs,
        out string? error)
    {
        runs = [];
        error = null;
        try
        {
            if (File.Exists(path + "-wal") || File.Exists(path + "-shm"))
            {
                error = "The MMCFE database has a -wal/-shm sidecar.";
                return false;
            }

            if (File.Exists(path + "-journal"))
            {
                error = "The MMCFE database has a -journal sidecar (non-DELETE journal mode).";
                return false;
            }

            if (SqliteFileProbe.HasWalHeader(path))
            {
                error = "The MMCFE database journal_mode is WAL; published databases use DELETE mode.";
                return false;
            }

            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = path,
                Mode = SqliteOpenMode.ReadOnly,
                Cache = SqliteCacheMode.Private,
                Pooling = false,
                DefaultTimeout = 5,
            }.ToString());
            connection.Open();
            using (var pragma = connection.CreateCommand())
            {
                pragma.CommandText = "PRAGMA query_only = ON; PRAGMA foreign_keys = ON;";
                pragma.ExecuteNonQuery();
            }

            using (var journal = connection.CreateCommand())
            {
                journal.CommandText = "PRAGMA journal_mode;";
                var journalMode = Convert.ToString(journal.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
                if (!string.Equals(journalMode, "delete", StringComparison.OrdinalIgnoreCase))
                {
                    error = $"The MMCFE database journal_mode is '{journalMode}'; published databases use DELETE mode.";
                    return false;
                }
            }

            if (!HasRequiredSchema(connection, out error))
            {
                return false;
            }

            using (var info = connection.CreateCommand())
            {
                info.CommandText = "SELECT key, value FROM schema_info;";
                var values = new Dictionary<string, string>(StringComparer.Ordinal);
                using var reader = info.ExecuteReader();
                while (reader.Read())
                {
                    values[reader.GetString(0)] = reader.GetString(1);
                }

                if (!values.TryGetValue("format_version", out var version) || version != "1" ||
                    !values.TryGetValue("app_version", out var app) || string.IsNullOrWhiteSpace(app) ||
                    !values.TryGetValue("generator", out var generator) || string.IsNullOrWhiteSpace(generator))
                {
                    error = "The MMCFE database schema_info is missing required rows or has an unsupported version.";
                    return false;
                }
            }

            using (var runsCommand = connection.CreateCommand())
            {
                runsCommand.CommandText = """
                    SELECT run_id, variant, alpha_count, alpha_min, alpha_max, status, seed_hash
                    FROM mmcfe_runs WHERE job_id = $job ORDER BY variant;
                    """;
                runsCommand.Parameters.AddWithValue("$job", jobId);
                using var reader = runsCommand.ExecuteReader();
                var runDescriptions = new List<(long Id, string Variant, int AlphaCount, double AlphaMin, double AlphaMax)>();
                var variants = new HashSet<string>(StringComparer.Ordinal);
                while (reader.Read())
                {
                    var status = reader.GetString(5);
                    if (status != "completed")
                    {
                        error = $"The MMCFE run for job {jobId} is not completed (status '{status}').";
                        return false;
                    }

                    var variant = reader.GetString(1);
                    var alphaCount = reader.GetInt32(2);
                    var alphaMin = reader.GetDouble(3);
                    var alphaMax = reader.GetDouble(4);
                    var seedHash = reader.GetString(6);
                    if (string.IsNullOrWhiteSpace(variant) || !variants.Add(variant) ||
                        seedHash.Length != 64 ||
                        !seedHash.All(static character => character is >= '0' and <= '9' or >= 'a' and <= 'f') ||
                        alphaCount is < 1 or > 1000 ||
                        !double.IsFinite(alphaMin) || !double.IsFinite(alphaMax) ||
                        alphaMin < 0 || alphaMax > 1 || alphaMin >= alphaMax)
                    {
                        error = $"The MMCFE run for job {jobId} has invalid schedule bounds or identity.";
                        return false;
                    }

                    runDescriptions.Add((reader.GetInt64(0), variant, alphaCount, alphaMin, alphaMax));
                }

                if (runDescriptions.Count == 0)
                {
                    error = $"The MMCFE database has no completed run for job {jobId}.";
                    return false;
                }

                reader.Close();
                foreach (var description in runDescriptions)
                {
                    if (!ReadRun(connection, description.Id, description.Variant, description.AlphaCount,
                            description.AlphaMin, description.AlphaMax, jobId, temperatureK, out var run, out error))
                    {
                        return false;
                    }

                    runs.Add(run!);
                }
            }

            return true;
        }
        catch (Exception exception) when (
            exception is SqliteException or IOException or UnauthorizedAccessException or
                MessagePackSerializationException or EndOfStreamException or OverflowException or
                InvalidOperationException or InvalidCastException or FormatException or ArgumentException)
        {
            error = $"The MMCFE database cannot be read: {exception.Message}";
            return false;
        }
    }

    private static bool HasRequiredSchema(SqliteConnection connection, out string? error)
    {
        error = null;
        var tables = new HashSet<string>(StringComparer.Ordinal);
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%';";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                tables.Add(reader.GetString(0));
            }
        }

        if (!tables.Contains("schema_info") || !tables.Contains("mmcfe_runs") ||
            !tables.Contains("mmcfe_alpha") || !tables.Contains("mmcfe_resume"))
        {
            error = "The MMCFE database is missing required tables.";
            return false;
        }

        if (!CheckColumns(connection, "mmcfe_runs", requiredRunColumns) ||
            !CheckColumns(connection, "mmcfe_alpha", requiredAlphaColumns) ||
            !CheckColumns(connection, "mmcfe_resume", ["run_id", "state", "state_sha256", "updated_utc"]) ||
            !CheckColumns(connection, "schema_info", ["key", "value"]))
        {
            error = "The MMCFE database is missing required columns.";
            return false;
        }

        return true;
    }

    private static bool CheckColumns(SqliteConnection connection, string table, string[] required)
    {
        var columns = new HashSet<string>(StringComparer.Ordinal);
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info({table});";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            columns.Add(reader.GetString(1));
        }

        return required.All(columns.Contains);
    }

    private static bool ReadRun(
        SqliteConnection connection,
        long runId,
        string variant,
        int alphaCount,
        double alphaMin,
        double alphaMax,
        int jobId,
        double temperatureK,
        out MmcfeRun? run,
        out string? error)
    {
        run = null;
        error = null;
        var rows = new List<MmcfeRow>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT alpha_index, alpha, cycles, accepted, energy_min_ev, energy_max_ev, bin_count,
                       histogram, log_dos, underflow, overflow
                FROM mmcfe_alpha WHERE run_id = $run ORDER BY alpha_index;
                """;
            command.Parameters.AddWithValue("$run", runId);
            using var reader = command.ExecuteReader();
            var expectedIndex = 0;
            while (reader.Read())
            {
                var alphaIndex = reader.GetInt32(0);
                if (alphaIndex != expectedIndex || alphaIndex < 0 || alphaIndex > alphaCount)
                {
                    error = $"MMCFE variant '{variant}' alpha rows are not contiguous.";
                    return false;
                }

                expectedIndex++;
                var alpha = reader.GetDouble(1);
                var cycles = reader.GetInt64(2);
                var accepted = reader.GetInt64(3);
                var minEv = reader.GetDouble(4);
                var maxEv = reader.GetDouble(5);
                var binCount = reader.GetInt32(6);
                var histogramBytes = (byte[])reader[7];
                var logDosBytes = (byte[])reader[8];
                var underflow = checked((ulong)reader.GetInt64(9));
                var overflow = checked((ulong)reader.GetInt64(10));
                if (binCount is < 1 or > 100000 || (alphaCount + 1L) * binCount > 10_000_000 ||
                    !double.IsFinite(alpha) || !double.IsFinite(minEv) || !double.IsFinite(maxEv) ||
                    maxEv <= minEv || cycles < 0 || accepted < 0 || accepted > cycles)
                {
                    error = $"MMCFE variant '{variant}' alpha row {alphaIndex} has invalid scalars.";
                    return false;
                }

                var expectedAlpha = alphaIndex == alphaCount
                    ? alphaMax
                    : alphaMin + alphaIndex * (alphaMax - alphaMin) / alphaCount;
                if (Math.Abs(alpha - expectedAlpha) > 1e-12 * (1 + Math.Abs(expectedAlpha)))
                {
                    error = $"MMCFE variant '{variant}' alpha row {alphaIndex} does not match the schedule.";
                    return false;
                }

                if (binCount * 9L + 8 < histogramBytes.Length ||
                    binCount * 9L + 8 < logDosBytes.Length)
                {
                    error = $"MMCFE variant '{variant}' alpha row {alphaIndex} blob exceeds its bounded length.";
                    return false;
                }

                var histogram = DecodeUInt64Array(histogramBytes, binCount);
                var logDos = DecodeDoubleArray(logDosBytes, binCount);
                if (histogram is null || logDos is null)
                {
                    error = $"MMCFE variant '{variant}' alpha row {alphaIndex} has a malformed MessagePack array.";
                    return false;
                }

                ulong totalEvents = underflow + overflow;
                foreach (var count in histogram)
                {
                    totalEvents = checked(totalEvents + count);
                }

                if (totalEvents != checked((ulong)cycles))
                {
                    error = $"MMCFE variant '{variant}' alpha row {alphaIndex} cycles disagree with histogram totals.";
                    return false;
                }

                var kt = EvaluationPhysics.BoltzmannEvPerK * temperatureK;
                var width = (maxEv - minEv) / binCount;
                var recomputed = new double[binCount];
                for (var index = 0; index < binCount; index++)
                {
                    var energy = minEv + index * width;
                    if (histogram[index] == 0)
                    {
                        if (!double.IsNegativeInfinity(logDos[index]))
                        {
                            error = $"MMCFE variant '{variant}' alpha row {alphaIndex} log_dos[{index}] must be -inf for an empty bin.";
                            return false;
                        }

                        recomputed[index] = double.NegativeInfinity;
                    }
                    else
                    {
                        var expected = Math.Log(histogram[index]) + alpha * energy / kt;
                        var stored = logDos[index];
                        if (!double.IsFinite(expected) || !double.IsFinite(stored) ||
                            Math.Abs(stored - expected) > 1e-9 * (1 + Math.Abs(expected)))
                        {
                            error = $"MMCFE variant '{variant}' alpha row {alphaIndex} log_dos[{index}] does not match its histogram.";
                            return false;
                        }

                        recomputed[index] = expected;
                    }
                }

                rows.Add(new MmcfeRow(alphaIndex, alpha, minEv, maxEv, binCount, histogram, recomputed, underflow, overflow));
            }
        }

        if (rows.Count != alphaCount + 1)
        {
            error = $"MMCFE variant '{variant}' has {rows.Count} alpha rows; expected {alphaCount + 1}.";
            return false;
        }

        run = new MmcfeRun(variant, [.. rows]);
        return true;
    }

    private static ulong[]? DecodeUInt64Array(byte[] bytes, int expectedCount)
    {
        var reader = new MessagePackReader(bytes);
        var count = reader.ReadArrayHeader();
        if (count != expectedCount)
        {
            return null;
        }

        var values = new ulong[count];
        for (var index = 0; index < count; index++)
        {
            values[index] = reader.ReadUInt64();
        }

        return reader.Consumed == bytes.Length ? values : null;
    }

    private static double[]? DecodeDoubleArray(byte[] bytes, int expectedCount)
    {
        var reader = new MessagePackReader(bytes);
        var count = reader.ReadArrayHeader();
        if (count != expectedCount)
        {
            return null;
        }

        var values = new double[count];
        for (var index = 0; index < count; index++)
        {
            values[index] = reader.ReadDouble();
        }

        return reader.Consumed == bytes.Length ? values : null;
    }
}
