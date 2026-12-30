// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Microsoft.Data.Sqlite;
using Mocassin.Contracts.Packages;
using Mocassin.Contracts.Parameterization;
using Mocassin.Results.Packages;
using Mocassin.Results.Packages.Internal;
using Mocassin.Results.Tests.Packages.TestSupport;

namespace Mocassin.Results.Tests.Packages.Verification;

/// <summary>
/// Covers v1 model-row policy, lattice-to-referenced-model checks, and job reference identity.
/// </summary>
[Trait("Tier", "PR-medium")]
public sealed class ModelLinkageTests
{
    [Fact]
    public async Task MultipleModelRowsAreRejectedByTheV1Policy()
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path);
        await MutateAsync(
            built.Path,
            $"""
            PRAGMA foreign_keys = OFF;
            INSERT INTO models (model_id, signature, format_version, payload)
            SELECT 2, '{new string('d', 64)}', format_version, payload FROM models WHERE model_id = 1;
            """);

        var report = await VerifyAsync(built.Path);

        Assert.False(report.IsValid);
        Assert.Contains(
            report.Diagnostics,
            diagnostic => diagnostic.Code == "PKG006" &&
                          diagnostic.Message.Contains("model row", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CrossLinkedJobModelIsRejectedAgainstTheStoredLatticeSignature()
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path, jobCount: 1);
        var original = PackageTestSupport.DecodePayload<ModelPayload>(
            await PackageTestSupport.ReadModelPayloadAsync(built.Path));
        var differentModelSignature = new string('b', 64);
        var differentParameterizationSignature = ParameterizationSignatureV1.Compute(
            differentModelSignature,
            PackageVerificationChecks.ValuesFrom(original));
        var secondModel = original with
        {
            ModelSignature = differentModelSignature,
            Signature = differentParameterizationSignature,
        };
        await using (var connection = await PackageTestSupport.OpenReadWriteAsync(built.Path))
        {
            await using (var insert = connection.CreateCommand())
            {
                insert.CommandText = """
                    INSERT INTO models (model_id, signature, format_version, payload)
                    VALUES (2, $signature, 1, $payload);
                    """;
                insert.Parameters.Add("$signature", SqliteType.Text).Value = differentParameterizationSignature;
                insert.Parameters.Add("$payload", SqliteType.Blob).Value = PackageTestSupport.Encode(secondModel);
                await insert.ExecuteNonQueryAsync();
            }

            await using var update = connection.CreateCommand();
            update.CommandText = "UPDATE jobs SET model_id = 2 WHERE job_id = 1;";
            await update.ExecuteNonQueryAsync();
        }

        var report = await VerifyAsync(built.Path);

        Assert.False(report.IsValid);
        Assert.Contains(report.Diagnostics, static diagnostic => diagnostic.Code == "PKG006");
        Assert.Contains(
            report.Diagnostics,
            static diagnostic => diagnostic.Code == "PKG005" &&
                                 diagnostic.Message.Contains("lattice projection", StringComparison.Ordinal));
    }

    [Fact]
    public async Task LatticePositionCountMustMatchTheReferencedModel()
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path, jobCount: 1);
        var model = PackageTestSupport.DecodePayload<ModelPayload>(
            await PackageTestSupport.ReadModelPayloadAsync(built.Path));
        var lattice = PackageTestSupport.DecodePayload<LatticePayload>(
            await PackageTestSupport.ReadLatticePayloadAsync(built.Path));
        var oldPositionCount = lattice.PositionCount;
        var newPositionCount = 1u;
        var newSize = ImmutableArray.Create(
            lattice.LatticeSize[0] * oldPositionCount,
            lattice.LatticeSize[1],
            lattice.LatticeSize[2]);
        var mutated = lattice with
        {
            PositionCount = newPositionCount,
            LatticeSize = newSize,
        };
        var signature = LatticeSignatureV1.Compute(built.Applied.ModelSignature, mutated);
        await using (var connection = await PackageTestSupport.OpenReadWriteAsync(built.Path))
        {
            await using (var update = connection.CreateCommand())
            {
                update.CommandText = """
                    UPDATE lattices
                    SET payload = $payload, signature = $signature
                    WHERE lattice_id = (SELECT MIN(lattice_id) FROM lattices);
                    """;
                update.Parameters.Add("$payload", SqliteType.Blob).Value = PackageTestSupport.Encode(mutated);
                update.Parameters.Add("$signature", SqliteType.Text).Value = signature;
                await update.ExecuteNonQueryAsync();
            }

            await using (var updateJobs = connection.CreateCommand())
            {
                updateJobs.CommandText = """
                    UPDATE jobs SET lattice_a = $a, lattice_b = $b, lattice_c = $c WHERE job_id = 1;
                    """;
                updateJobs.Parameters.Add("$a", SqliteType.Integer).Value = (int)newSize[0];
                updateJobs.Parameters.Add("$b", SqliteType.Integer).Value = (int)newSize[1];
                updateJobs.Parameters.Add("$c", SqliteType.Integer).Value = (int)newSize[2];
                await updateJobs.ExecuteNonQueryAsync();
            }
        }

        var report = await VerifyAsync(built.Path);

        Assert.False(report.IsValid);
        Assert.Contains(
            report.Diagnostics,
            static diagnostic => diagnostic.Code == "PKG005" &&
                                 diagnostic.Message.Contains("position_count", StringComparison.Ordinal));
        Assert.NotEqual(newPositionCount, model.Structure.PositionCount);
    }

    [Fact]
    public async Task DuplicateModelIdRowsReturnValidationDiagnosticInsteadOfThrowing()
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path, jobCount: 1);
        await MutateAsync(
            built.Path,
            $"""
            PRAGMA foreign_keys = OFF;
            CREATE TABLE models_backup AS SELECT * FROM models;
            DROP TABLE models;
            CREATE TABLE models (
                model_id INTEGER,
                signature TEXT NOT NULL UNIQUE,
                format_version INTEGER NOT NULL,
                payload BLOB NOT NULL
            );
            INSERT INTO models (model_id, signature, format_version, payload)
            SELECT model_id, signature, format_version, payload FROM models_backup;
            INSERT INTO models (model_id, signature, format_version, payload)
            SELECT model_id, '{new string('c', 64)}', format_version, payload FROM models_backup;
            DROP TABLE models_backup;
            """);

        var report = await VerifyAsync(built.Path);

        Assert.False(report.IsValid);
        Assert.Contains(
            report.Diagnostics,
            static diagnostic => diagnostic.Message.Contains("duplicated", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task MissingJobModelOrLatticeReferenceIsPkg006()
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path, jobCount: 1);
        await MutateAsync(
            built.Path,
            "PRAGMA foreign_keys = OFF; UPDATE jobs SET lattice_id = 999 WHERE job_id = 1;");

        var report = await VerifyAsync(built.Path);

        Assert.False(report.IsValid);
        Assert.Contains(
            report.Diagnostics,
            static diagnostic => diagnostic.Code == "PKG006" &&
                                 diagnostic.Message.Contains("missing lattice", StringComparison.Ordinal));
    }

    [Fact]
    public async Task JobKindMustMatchTheReferencedSimulationKind()
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path, jobCount: 1);
        var payload = PackageTestSupport.DecodePayload<JobPayload>(
            await PackageTestSupport.ReadJobPayloadAsync(built.Path));
        var oppositeKind = payload.Kind == "kmc" ? "mmc" : "kmc";
        var mutated = payload with
        {
            Kind = oppositeKind,
            PreRunMcsp = oppositeKind == "mmc" ? 0UL : payload.PreRunMcsp,
            Flags = MutatedFlags(payload.Flags, oppositeKind),
        };
        await PackageTestSupport.WriteJobPayloadAsync(built.Path, 1, PackageTestSupport.Encode(mutated));
        await using (var connection = await PackageTestSupport.OpenReadWriteAsync(built.Path))
        {
            await using var update = connection.CreateCommand();
            update.CommandText = """
                UPDATE jobs
                SET kind = $kind, pre_run_mcsp = $pre_run, flags = $flags
                WHERE job_id = 1;
                """;
            update.Parameters.Add("$kind", SqliteType.Text).Value = mutated.Kind;
            update.Parameters.Add("$pre_run", SqliteType.Integer).Value = (long)mutated.PreRunMcsp;
            update.Parameters.Add("$flags", SqliteType.Integer).Value = (long)mutated.Flags;
            await update.ExecuteNonQueryAsync();
        }

        var report = await VerifyAsync(built.Path);

        Assert.False(report.IsValid);
        Assert.DoesNotContain(report.Diagnostics, static diagnostic => diagnostic.Code == "PKG007");
        Assert.Contains(
            report.Diagnostics,
            static diagnostic => diagnostic.Code == "PKG010" &&
                                 diagnostic.Message.Contains("referenced simulation", StringComparison.Ordinal));
    }

    private static uint MutatedFlags(uint flags, string kind)
    {
        var authored = flags & 0x0Fu;
        if (kind == "mmc")
        {
            return authored | 0x80u;
        }

        return authored | 0x40u;
    }

    private static async Task MutateAsync(string path, string sql)
    {
        await using var connection = await PackageTestSupport.OpenReadWriteAsync(path);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static Task<PackageVerificationReport> VerifyAsync(string path) =>
        new PackageVerifier().VerifyAsync(path, new PackageVerificationOptions());
}
