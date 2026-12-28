// SPDX-License-Identifier: MIT

using System.Globalization;
using MessagePack;
using Microsoft.Data.Sqlite;
using Mocassin.Contracts.State;
using Mocassin.Results.Context;
using Mocassin.Results.Packages;
using Mocassin.Results.Store;
using Mocassin.Results.Tests.Packages.TestSupport;

namespace Mocassin.Results.Tests.Evaluation.TestSupport;

internal sealed class MmcfeDbFixture
{
    private const string Ddl = """
        CREATE TABLE schema_info (key TEXT PRIMARY KEY, value TEXT NOT NULL);
        CREATE TABLE mmcfe_runs (
            run_id INTEGER PRIMARY KEY,
            job_id INTEGER NOT NULL,
            variant TEXT NOT NULL DEFAULT 'total',
            alpha_count INTEGER NOT NULL,
            alpha_min REAL NOT NULL,
            alpha_max REAL NOT NULL,
            cycles_per_alpha INTEGER NOT NULL,
            relax_cycles INTEGER NOT NULL,
            seed_hash TEXT NOT NULL,
            status TEXT NOT NULL CHECK (status IN ('running','completed','failed','cancelled')),
            started_utc TEXT NOT NULL,
            completed_utc TEXT,
            error_message TEXT,
            UNIQUE (job_id, variant)
        );
        CREATE TABLE mmcfe_alpha (
            run_id INTEGER NOT NULL REFERENCES mmcfe_runs(run_id),
            alpha_index INTEGER NOT NULL,
            alpha REAL NOT NULL,
            cycles INTEGER NOT NULL,
            accepted INTEGER NOT NULL,
            energy_min_ev REAL NOT NULL,
            energy_max_ev REAL NOT NULL,
            bin_count INTEGER NOT NULL,
            histogram BLOB NOT NULL,
            log_dos BLOB NOT NULL,
            underflow INTEGER NOT NULL,
            overflow INTEGER NOT NULL,
            updated_utc TEXT NOT NULL,
            PRIMARY KEY (run_id, alpha_index)
        );
        CREATE TABLE mmcfe_resume (
            run_id INTEGER PRIMARY KEY REFERENCES mmcfe_runs(run_id),
            state BLOB NOT NULL,
            state_sha256 TEXT NOT NULL,
            updated_utc TEXT NOT NULL
        );
        """;

    public static string DatabasePath(string jobsRoot, int jobId, int packageMaxJobId)
    {
        var directory = Path.Combine(
            jobsRoot,
            Mocassin.Results.Collection.JobFolderLayout.ShardName(jobId, packageMaxJobId));
        Directory.CreateDirectory(directory);
        return Path.Combine(directory, Mocassin.Results.Collection.JobFolderLayout.JobPrefix(jobId, packageMaxJobId) + "-mmcfe.db");
    }

    public static Task WriteAsync(
        string path,
        int jobId,
        string variant,
        IReadOnlyList<MmcfeAlphaRow> rows,
        double alphaMin,
        double alphaMax,
        int alphaCount,
        string status = "completed") =>
        WriteRunsAsync(
            path,
            jobId,
            [new MmcfeRunSpec(variant, rows, alphaMin, alphaMax, alphaCount, status)]);

    public static async Task WriteRunsAsync(
        string path,
        int jobId,
        IReadOnlyList<MmcfeRunSpec> runs,
        string seedHash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Pooling = false,
        }.ToString());
        await connection.OpenAsync();
        await using (var create = connection.CreateCommand())
        {
            create.CommandText = Ddl;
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
                         ("app_version", "19.0.0"),
                         ("generator", "mocassin test"),
                     })
            {
                key.Value = pair.Item1;
                value.Value = pair.Item2;
                await info.ExecuteNonQueryAsync();
            }
        }

        long runId = 1;
        foreach (var spec in runs)
        {
            await using (var run = connection.CreateCommand())
            {
                run.CommandText = """
                    INSERT INTO mmcfe_runs (
                        run_id, job_id, variant, alpha_count, alpha_min, alpha_max, cycles_per_alpha,
                        relax_cycles, seed_hash, status, started_utc, completed_utc, error_message)
                    VALUES (
                        $run_id, $job_id, $variant, $alpha_count, $alpha_min, $alpha_max, $cycles,
                        $relax, $seed, $status, $started, $completed, $error);
                    """;
                run.Parameters.AddWithValue("$run_id", runId);
                run.Parameters.AddWithValue("$job_id", jobId);
                run.Parameters.AddWithValue("$variant", spec.Variant);
                run.Parameters.AddWithValue("$alpha_count", spec.AlphaCount);
                run.Parameters.AddWithValue("$alpha_min", spec.AlphaMin);
                run.Parameters.AddWithValue("$alpha_max", spec.AlphaMax);
                run.Parameters.AddWithValue("$cycles", spec.Rows.Count == 0 ? 0 : spec.Rows.Max(static row => row.Histogram.Aggregate(0UL, static (sum, value) => sum + value)));
                run.Parameters.AddWithValue("$relax", 0);
                run.Parameters.AddWithValue("$seed", seedHash);
                run.Parameters.AddWithValue("$status", spec.Status);
                run.Parameters.AddWithValue("$started", "2026-11-15T12:00:00Z");
                run.Parameters.AddWithValue("$completed", "2026-11-15T12:00:01Z");
                run.Parameters.AddWithValue("$error", spec.ErrorMessage ?? (object)DBNull.Value);
                await run.ExecuteNonQueryAsync();
            }

            foreach (var row in spec.Rows)
            {
                await using var alpha = connection.CreateCommand();
                alpha.CommandText = """
                    INSERT INTO mmcfe_alpha (
                        run_id, alpha_index, alpha, cycles, accepted, energy_min_ev, energy_max_ev,
                        bin_count, histogram, log_dos, underflow, overflow, updated_utc)
                    VALUES (
                        $run_id, $alpha_index, $alpha, $cycles, $accepted, $emin, $emax,
                        $bins, $hist, $logdos, $under, $over, $updated);
                    """;
                var cycles = checked((long)row.Histogram.Aggregate(row.Underflow + row.Overflow, static (sum, value) => sum + value));
                alpha.Parameters.AddWithValue("$run_id", runId);
                alpha.Parameters.AddWithValue("$alpha_index", row.AlphaIndex);
                alpha.Parameters.AddWithValue("$alpha", row.Alpha);
                alpha.Parameters.AddWithValue("$cycles", cycles);
                alpha.Parameters.AddWithValue("$accepted", cycles);
                alpha.Parameters.AddWithValue("$emin", row.EnergyMinEv);
                alpha.Parameters.AddWithValue("$emax", row.EnergyMaxEv);
                alpha.Parameters.AddWithValue("$bins", row.Histogram.Length);
                alpha.Parameters.AddWithValue("$hist", MessagePackSerializer.Serialize(row.Histogram));
                alpha.Parameters.AddWithValue("$logdos", MessagePackSerializer.Serialize(row.LogDos));
                alpha.Parameters.AddWithValue("$under", checked((long)row.Underflow));
                alpha.Parameters.AddWithValue("$over", checked((long)row.Overflow));
                alpha.Parameters.AddWithValue("$updated", "2026-11-15T12:00:01Z");
                await alpha.ExecuteNonQueryAsync();
            }

            runId++;
        }
    }
}
