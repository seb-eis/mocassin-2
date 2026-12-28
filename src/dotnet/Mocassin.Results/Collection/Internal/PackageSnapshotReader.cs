// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Security.Cryptography;
using Mocassin.Contracts.Packages;
using Mocassin.Results.Context;
using Mocassin.Results.Diagnostics;
using Mocassin.Results.Packages;
using Mocassin.Results.Packages.Internal;

namespace Mocassin.Results.Collection.Internal;

/// <summary>
/// Lightweight read of package jobs and decoded models for collection.
/// </summary>
internal static class PackageSnapshotReader
{
    public static async Task<PackageSnapshot> ReadAsync(
        string packagePath,
        CancellationToken cancellationToken)
    {
        var header = await PackageHeaderReader.ReadAsync(packagePath, cancellationToken).ConfigureAwait(false);
        var sha = await ComputeHashAsync(packagePath, cancellationToken).ConfigureAwait(false);
        await using var connection = PackageSchemaReader.OpenReadOnly(packagePath);
        var models = new Dictionary<int, ParameterizedModel>();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT model_id, signature, format_version, payload FROM models ORDER BY model_id;";
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var modelId = reader.GetInt32(0);
                var signature = reader.GetString(1);
                var formatVersion = reader.GetInt32(2);
                var payload = (byte[])reader[3];
                var options = new PackageVerificationOptions();
                var decoded = PackagePayloadDecoder.TryDecodeModel(
                    payload,
                    options.MaxModelPayloadBytes,
                    options.MaxClusterExpansionBytes,
                    out var error);
                if (decoded is null)
                {
                    throw new ResultsException(
                        PackageDiagnosticCodes.InvalidPayload,
                        $"Model '{signature}' cannot be decoded: {error}",
                        path: packagePath);
                }

                models[modelId] = ParameterizedModel.Create(signature, formatVersion, decoded);
            }
        }

        var jobs = ImmutableArray.CreateBuilder<PackageJobDescriptor>();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT job_id, model_id, kind, lattice_a, lattice_b, lattice_c, flags, temperature_k,
                       electric_field_vm, target_mcsp, write_out_count, pre_run_mcsp, time_limit_s,
                       min_success_rate, collection_name, config_name
                FROM jobs ORDER BY job_id;
                """;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var jobId = reader.GetInt32(0);
                var modelId = reader.GetInt32(1);
                if (!models.TryGetValue(modelId, out var model))
                {
                    throw new ResultsException(
                        PackageDiagnosticCodes.InvalidReference,
                        $"Job {jobId} references missing model {modelId}.",
                        jobId,
                        packagePath);
                }

                jobs.Add(new PackageJobDescriptor(
                    jobId,
                    reader.GetString(2),
                    model,
                    reader.GetInt32(3),
                    reader.GetInt32(4),
                    reader.GetInt32(5),
                    checked((uint)reader.GetInt64(6))));
            }
        }

        return new PackageSnapshot(
            packagePath,
            sha,
            header.Schema.FormatVersion,
            header.MaxJobId,
            jobs.ToImmutable());
    }

    private static async Task<string> ComputeHashAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[81920];
            while (true)
            {
                var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                hash.AppendData(buffer, 0, read);
            }

            return Convert.ToHexStringLower(hash.GetHashAndReset());
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new ResultsException(
                PackageDiagnosticCodes.UnreadableDatabase,
                $"The package '{path}' could not be read: {exception.Message}",
                path: path,
                innerException: exception);
        }
    }
}

internal sealed record PackageJobDescriptor(
    int JobId,
    string Kind,
    ParameterizedModel Model,
    int LatticeA,
    int LatticeB,
    int LatticeC,
    uint Flags)
{
    public bool NoSaving => (Flags & 1u) != 0;
}

internal sealed record PackageSnapshot(
    string PackagePath,
    string Sha256,
    int FormatVersion,
    int MaxJobId,
    ImmutableArray<PackageJobDescriptor> Jobs);
