// SPDX-License-Identifier: MIT

using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Mocassin.Contracts.Packages;
using Mocassin.Contracts.Results;
using Mocassin.Core.Model.Simulations;
using Mocassin.Results.Context;
using Mocassin.Results.Diagnostics;
using Mocassin.Results.Packages.Internal;
using Mocassin.Results.State;
using Mocassin.Results.Store;
using Mocassin.Results.Store.Internal;

namespace Mocassin.Results.Packages;

/// <summary>
/// Read-only access to an immutable <c>.msl</c> package paired with its <c>.msr</c> results store.
/// </summary>
public sealed class ResultPackage : IAsyncDisposable
{
    private readonly ConcurrentDictionary<string, Lazy<Task<ParameterizedModel>>> models = new(StringComparer.Ordinal);
    private bool disposed;

    private ResultPackage(
        string packagePath,
        string resultsPath,
        string jobsRoot,
        PackageInfo package,
        ResultsInfo results,
        ResultPackageOptions options)
    {
        PackagePath = packagePath;
        ResultsPath = resultsPath;
        JobsRoot = jobsRoot;
        Package = package;
        Results = results;
        Options = options;
        StateReaderOptions = options.StateReaderOptions;
    }

    /// <summary>Gets the resolved package path.</summary>
    public string PackagePath { get; }

    /// <summary>Gets the resolved results path.</summary>
    public string ResultsPath { get; }

    /// <summary>Gets the resolved jobs/shard root.</summary>
    public string JobsRoot { get; }

    /// <summary>Gets the validated package header.</summary>
    public PackageInfo Package { get; }

    /// <summary>Gets the validated results header.</summary>
    public ResultsInfo Results { get; }

    internal ResultPackageOptions Options { get; }

    internal McsReaderOptions StateReaderOptions { get; }

    /// <summary>Opens a package and its bound results store read-only.</summary>
    public static Task<ResultPackage> OpenAsync(
        string packagePath,
        string? resultsPath = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packagePath);
        return OpenInternalAsync(
            packagePath,
            new ResultPackageOptions { ResultsPath = resultsPath },
            cancellationToken);
    }

    /// <summary>Opens a package and its bound results store read-only.</summary>
    public static Task<ResultPackage> OpenAsync(
        ResultPackageOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.PackagePath);
        return OpenInternalAsync(options.PackagePath, options, cancellationToken);
    }

    internal static async Task<ResultPackage> OpenInternalAsync(
        string packagePath,
        ResultPackageOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        var fullPackage = Path.GetFullPath(packagePath);
        var header = await PackageHeaderReader.ReadAsync(fullPackage, cancellationToken).ConfigureAwait(false);
        var sha = await ComputeFileHashAsync(fullPackage, cancellationToken).ConfigureAwait(false);
        var fullResults = Path.GetFullPath(
            options.ResultsPath ?? Path.ChangeExtension(fullPackage, ".msr"));
        var jobsRoot = Path.GetFullPath(options.JobsRoot ?? Path.GetDirectoryName(fullPackage) ?? ".");
        var resultsHeader = await ResultsStoreAccess.ValidateBindingAsync(
            fullResults,
            fullPackage,
            sha,
            header.Schema.FormatVersion,
            cancellationToken).ConfigureAwait(false);
        var packageInfo = new PackageInfo(
            fullPackage,
            sha,
            header.Schema.FormatVersion,
            header.Schema.AppVersion,
            header.Schema.CreatedUtc,
            header.Schema.ProjectId,
            header.Schema.Generator,
            header.Schema.JobSelection,
            header.Schema.SymmetryContractVersion,
            header.Schema.SpaceGroupDataVersion,
            header.Schema.SpaceGroupDataSha256,
            header.ModelCount,
            header.LatticeCount,
            header.JobCount,
            header.MaxJobId);
        var resultsInfo = new ResultsInfo(
            fullResults,
            resultsHeader.FormatVersion,
            resultsHeader.AppVersion,
            resultsHeader.CreatedUtc,
            resultsHeader.LastCollectedUtc,
            resultsHeader.Generator,
            resultsHeader.PackageSignature,
            resultsHeader.PackageFormatVersion,
            resultsHeader.ResultCount);
        return new ResultPackage(fullPackage, fullResults, jobsRoot, packageInfo, resultsInfo, options);
    }

    /// <summary>Streams metadata-first job rows joined with scalar result metadata.</summary>
    public async IAsyncEnumerable<JobInfo> QueryJobsAsync(
        JobQuery query,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ThrowIfDisposed();
        if (query.MinTemperatureK is { } minT && query.MaxTemperatureK is { } maxT && minT > maxT)
        {
            throw new ArgumentException("MinTemperatureK must not exceed MaxTemperatureK.", nameof(query));
        }

        if (query.MinElectricFieldVm is { } minE && query.MaxElectricFieldVm is { } maxE && minE > maxE)
        {
            throw new ArgumentException("MinElectricFieldVm must not exceed MaxElectricFieldVm.", nameof(query));
        }

        if (query.MinTargetMcsp is { } minM && query.MaxTargetMcsp is { } maxM && minM > maxM)
        {
            throw new ArgumentException("MinTargetMcsp must not exceed MaxTargetMcsp.", nameof(query));
        }

        var jobIds = query.JobIds?.ToHashSet();
        var results = await ResultsStoreAccess.ReadMetadataRowsAsync(ResultsPath, cancellationToken)
            .ConfigureAwait(false);
        await using var connection = PackageSchemaReader.OpenReadOnly(PackagePath);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT j.job_id, j.kind, j.collection_name, j.config_name, j.collection_index, j.config_index,
                   j.job_index, j.temperature_k, j.electric_field_vm, j.target_mcsp, j.write_out_count,
                   j.pre_run_mcsp, j.time_limit_s, j.min_success_rate, j.lattice_a, j.lattice_b, j.lattice_c,
                   j.doping_info, j.flags, m.signature, l.signature
            FROM jobs j
            JOIN models m ON m.model_id = j.model_id
            JOIN lattices l ON l.lattice_id = j.lattice_id
            ORDER BY j.job_id;
            """;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var jobId = reader.GetInt32(0);
            if (jobIds is not null && !jobIds.Contains(jobId))
            {
                continue;
            }

            var kind = reader.GetString(1) == "mmc" ? SimulationKind.Mmc : SimulationKind.Kmc;
            var temperature = reader.GetDouble(7);
            var field = reader.GetDouble(8);
            var targetMcsp = checked((ulong)reader.GetInt64(9));
            if (query.Kind is { } kindFilter && kind != kindFilter)
            {
                continue;
            }

            if (query.CollectionName is not null &&
                !string.Equals(reader.GetString(2), query.CollectionName, StringComparison.Ordinal))
            {
                continue;
            }

            if (query.ConfigName is not null &&
                !string.Equals(reader.GetString(3), query.ConfigName, StringComparison.Ordinal))
            {
                continue;
            }

            if (query.MinTemperatureK is { } minTemperature && temperature < minTemperature ||
                query.MaxTemperatureK is { } maxTemperature && temperature > maxTemperature ||
                query.MinElectricFieldVm is { } minField && field < minField ||
                query.MaxElectricFieldVm is { } maxField && field > maxField ||
                query.MinTargetMcsp is { } minTarget && targetMcsp < minTarget ||
                query.MaxTargetMcsp is { } maxTarget && targetMcsp > maxTarget)
            {
                continue;
            }

            results.TryGetValue(jobId, out var resultRow);
            if (query.Status is { } statusFilter && (resultRow is null || resultRow.Status != statusFilter))
            {
                continue;
            }

            yield return new JobInfo(
                jobId,
                kind,
                reader.GetString(2),
                reader.GetString(3),
                reader.GetInt32(4),
                reader.GetInt32(5),
                reader.GetInt32(6),
                temperature,
                field,
                targetMcsp,
                reader.GetInt32(10),
                checked((ulong)reader.GetInt64(11)),
                reader.IsDBNull(12) ? null : checked((ulong)reader.GetInt64(12)),
                reader.IsDBNull(13) ? null : reader.GetDouble(13),
                reader.GetInt32(14),
                reader.GetInt32(15),
                reader.GetInt32(16),
                reader.GetString(17),
                checked((uint)reader.GetInt64(18)),
                reader.GetString(19),
                reader.GetString(20),
                resultRow?.ToInfo());
        }
    }

    /// <summary>Loads and caches a decoded evaluation model by signature.</summary>
    public Task<ParameterizedModel> LoadModelAsync(
        string signature,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(signature);
        var lazy = models.GetOrAdd(
            signature,
            static (key, package) => new Lazy<Task<ParameterizedModel>>(
                () => package.DecodeModelAsync(key, CancellationToken.None),
                LazyThreadSafetyMode.ExecutionAndPublication),
            this);
        return lazy.Value.WaitAsync(cancellationToken);
    }

    /// <summary>Loads one job context and its optional collected states.</summary>
    public async Task<JobContext> LoadJobAsync(int jobId, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await using var packageConnection = PackageSchemaReader.OpenReadOnly(PackagePath);
        var row = await ReadJobRowAsync(packageConnection, jobId, cancellationToken).ConfigureAwait(false);
        await using var resultsConnection = ResultsStoreSchema.OpenReadOnly(ResultsPath);
        var resultRow = await ResultsStoreAccess.ReadMetadataRowAsync(
            resultsConnection,
            ResultsPath,
            jobId,
            cancellationToken).ConfigureAwait(false)
            ?? throw new ResultsException(
                ResultsDiagnosticCodes.MissingResult,
                $"Job {jobId} has no collected result row in '{ResultsPath}'.",
                jobId,
                ResultsPath);
        var model = await LoadModelAsync(row.ModelSignature, cancellationToken).ConfigureAwait(false);
        var payload = DecodeJobPayload(row.Payload, jobId);
        if (!string.Equals(payload.Kind, row.Kind, StringComparison.Ordinal))
        {
            throw new ResultsException(
                PackageDiagnosticCodes.ColumnMismatch,
                $"Job {jobId} payload kind disagrees with its row.",
                jobId,
                PackagePath);
        }

        var simulation = model.GetSimulation(checked((int)payload.SimulationIndex), payload);
        var geometry = new LatticeGeometry(model, row.LatticeA, row.LatticeB, row.LatticeC);
        McsReader? primary = null;
        McsReader? preRun = null;
        try
        {
            primary = await ResultsStoreAccess.LoadStateAsync(
                resultsConnection,
                ResultsPath,
                jobId,
                preRun: false,
                StateReaderOptions,
                cancellationToken).ConfigureAwait(false);
            preRun = await ResultsStoreAccess.LoadStateAsync(
                resultsConnection,
                ResultsPath,
                jobId,
                preRun: true,
                StateReaderOptions,
                cancellationToken).ConfigureAwait(false);
            if (row.Kind == "mmc" && preRun is not null)
            {
                throw new ResultsException(
                    ResultsDiagnosticCodes.BindingMismatch,
                    $"MMC job {jobId} must not carry a pre-run state.",
                    jobId,
                    ResultsPath);
            }

            var info = row.ToInfo(resultRow.ToInfo());
            if (primary is not null)
            {
                ValidateStateBinding(primary, info, model, payload, primaryState: true);
            }

            if (preRun is not null)
            {
                ValidateStateBinding(preRun, info, model, payload, primaryState: false);
            }

            if (primary is not null && preRun is not null &&
                !string.Equals(primary.Metadata.SeedHash, preRun.Metadata.SeedHash, StringComparison.Ordinal))
            {
                throw new ResultsException(
                    ResultsDiagnosticCodes.BindingMismatch,
                    $"Job {jobId} pre-run and run states have different seed hashes.",
                    jobId,
                    ResultsPath);
            }

            return new JobContext(info, model, simulation, geometry, payload, primary, preRun);
        }
        catch
        {
            primary?.Dispose();
            preRun?.Dispose();
            throw;
        }
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        if (disposed)
        {
            return ValueTask.CompletedTask;
        }

        disposed = true;
        models.Clear();
        return ValueTask.CompletedTask;
    }

    private async Task<ParameterizedModel> DecodeModelAsync(string signature, CancellationToken cancellationToken)
    {
        await using var connection = PackageSchemaReader.OpenReadOnly(PackagePath);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT format_version, payload FROM models WHERE signature = $signature;";
        command.Parameters.AddWithValue("$signature", signature);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new ResultsException(
                PackageDiagnosticCodes.InvalidReference,
                $"The package has no model with signature '{signature}'.",
                path: PackagePath);
        }

        var formatVersion = reader.GetInt32(0);
        var payloadBytes = (byte[])reader[1];
        var options = new PackageVerificationOptions();
        var payload = PackagePayloadDecoder.TryDecodeModel(
            payloadBytes,
            options.MaxModelPayloadBytes,
            options.MaxClusterExpansionBytes,
            out var error);
        if (payload is null)
        {
            throw new ResultsException(
                PackageDiagnosticCodes.InvalidPayload,
                $"The model payload '{signature}' cannot be decoded: {error}",
                path: PackagePath);
        }

        return ParameterizedModel.Create(signature, formatVersion, payload);
    }

    private async Task<PackageJobRow> ReadJobRowAsync(
        SqliteConnection connection,
        int jobId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT j.kind, j.collection_name, j.config_name, j.collection_index, j.config_index, j.job_index,
                   j.temperature_k, j.electric_field_vm, j.target_mcsp, j.write_out_count, j.pre_run_mcsp,
                   j.time_limit_s, j.min_success_rate, j.lattice_a, j.lattice_b, j.lattice_c, j.doping_info,
                   j.flags, m.signature, l.signature, j.payload
            FROM jobs j
            JOIN models m ON m.model_id = j.model_id
            JOIN lattices l ON l.lattice_id = j.lattice_id
            WHERE j.job_id = $job;
            """;
        command.Parameters.AddWithValue("$job", jobId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new ResultsException(
                ResultsDiagnosticCodes.MissingResult,
                $"Job {jobId} is not present in the package.",
                jobId,
                PackagePath);
        }

        return new PackageJobRow(
            jobId,
            reader.GetString(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetInt32(3),
            reader.GetInt32(4),
            reader.GetInt32(5),
            reader.GetDouble(6),
            reader.GetDouble(7),
            checked((ulong)reader.GetInt64(8)),
            reader.GetInt32(9),
            checked((ulong)reader.GetInt64(10)),
            reader.IsDBNull(11) ? null : checked((ulong)reader.GetInt64(11)),
            reader.IsDBNull(12) ? null : reader.GetDouble(12),
            reader.GetInt32(13),
            reader.GetInt32(14),
            reader.GetInt32(15),
            reader.GetString(16),
            checked((uint)reader.GetInt64(17)),
            reader.GetString(18),
            reader.GetString(19),
            (byte[])reader[20]);
    }

    private static JobPayload DecodeJobPayload(byte[] payloadBytes, int jobId)
    {
        var payload = PackagePayloadDecoder.TryDecode<JobPayload>(
            payloadBytes,
            new PackageVerificationOptions().MaxJobPayloadBytes,
            out var error);
        if (payload is null)
        {
            throw new ResultsException(
                PackageDiagnosticCodes.InvalidPayload,
                $"Job {jobId} payload cannot be decoded: {error}",
                jobId);
        }

        if (payload.FormatVersion != PackageFormatConstants.JobPayloadFormatVersion)
        {
            throw new ResultsException(
                PackageDiagnosticCodes.UnsupportedSchema,
                $"Job {jobId} payload format_version {payload.FormatVersion} is unsupported.",
                jobId);
        }

        return payload;
    }

    private static void ValidateStateBinding(
        McsReader reader,
        JobInfo info,
        ParameterizedModel model,
        JobPayload payload,
        bool primaryState)
    {
        var metadata = reader.Metadata;
        if (metadata.JobId != (uint)info.JobId ||
            !string.Equals(metadata.Kind, info.Kind == SimulationKind.Mmc ? "mmc" : "kmc", StringComparison.Ordinal) ||
            !string.Equals(metadata.ModelSignature, model.Signature, StringComparison.Ordinal) ||
            !string.Equals(metadata.Phase, primaryState ? "run" : "prerun", StringComparison.Ordinal) ||
            metadata.LatticeSize is not { Length: 3 } ||
            metadata.LatticeSize[0] != (uint)info.LatticeA ||
            metadata.LatticeSize[1] != (uint)info.LatticeB ||
            metadata.LatticeSize[2] != (uint)info.LatticeC ||
            metadata.PositionCount != (uint)model.PositionCount ||
            metadata.ParticleCount != (uint)model.ParticleCount)
        {
            throw new ResultsException(
                ResultsDiagnosticCodes.BindingMismatch,
                $"Job {info.JobId} state metadata disagrees with the job/package binding.",
                info.JobId,
                path: null);
        }

        if (!CellVectorsMatch(metadata.CellVectorsAngstrom, model.CellVectorsAngstrom) ||
            !ChargesMatch(metadata.ParticleCharges, model.ParticleCharges) ||
            !metadata.ParticleSymbols.AsSpan().SequenceEqual(model.ParticleSymbols.AsSpan()) ||
            !metadata.ParticleVacancyFlags.AsSpan().SequenceEqual(model.ParticleVacancyFlags.AsSpan()))
        {
            throw new ResultsException(
                ResultsDiagnosticCodes.BindingMismatch,
                $"Job {info.JobId} state metadata geometry/particle tables disagree with the model.",
                info.JobId,
                path: null);
        }

        if (!string.Equals(metadata.ModelSignature, model.Signature, StringComparison.Ordinal))
        {
            throw new ResultsException(
                ResultsDiagnosticCodes.BindingMismatch,
                $"Job {info.JobId} state modelSignature disagrees with the job model.",
                info.JobId,
                path: null);
        }

        _ = payload;
    }

    private static bool CellVectorsMatch(double[][]? state, ImmutableArray<Evaluation.Vector3D> model)
    {
        if (state is not { Length: 3 })
        {
            return false;
        }

        for (var row = 0; row < 3; row++)
        {
            if (state[row] is not { Length: 3 })
            {
                return false;
            }

            var expected = model[row];
            if (!Near(state[row][0], expected.X) || !Near(state[row][1], expected.Y) || !Near(state[row][2], expected.Z))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ChargesMatch(double[]? state, ImmutableArray<double> model)
    {
        if (state is null || state.Length != model.Length)
        {
            return false;
        }

        for (var index = 0; index < state.Length; index++)
        {
            if (!Near(state[index], model[index]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool Near(double left, double right) =>
        Math.Abs(left - right) <= 1e-12 * (1.0 + Math.Max(Math.Abs(left), Math.Abs(right)));

    private static async Task<string> ComputeFileHashAsync(string path, CancellationToken cancellationToken)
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

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(disposed, this);

    private sealed record PackageJobRow(
        int JobId,
        string Kind,
        string CollectionName,
        string ConfigName,
        int CollectionIndex,
        int ConfigIndex,
        int JobIndex,
        double TemperatureK,
        double ElectricFieldVm,
        ulong TargetMcsp,
        int WriteOutCount,
        ulong PreRunMcsp,
        ulong? TimeLimitS,
        double? MinSuccessRate,
        int LatticeA,
        int LatticeB,
        int LatticeC,
        string DopingInfo,
        uint Flags,
        string ModelSignature,
        string LatticeSignature,
        byte[] Payload)
    {
        public JobInfo ToInfo(JobResultInfo result) =>
            new(
                JobId,
                Kind == "mmc" ? SimulationKind.Mmc : SimulationKind.Kmc,
                CollectionName,
                ConfigName,
                CollectionIndex,
                ConfigIndex,
                JobIndex,
                TemperatureK,
                ElectricFieldVm,
                TargetMcsp,
                WriteOutCount,
                PreRunMcsp,
                TimeLimitS,
                MinSuccessRate,
                LatticeA,
                LatticeB,
                LatticeC,
                DopingInfo,
                Flags,
                ModelSignature,
                LatticeSignature,
                result);
    }
}
