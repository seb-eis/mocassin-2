// SPDX-License-Identifier: MIT

using System.Security.Cryptography;
using System.Text;
using Mocassin.Contracts.Results;
using Mocassin.Contracts.Solver;
using Mocassin.Results.Diagnostics;
using Mocassin.Results.State;
using Mocassin.Results.Store;

namespace Mocassin.Results.Collection.Internal;

internal sealed record InspectOutcome(
    CollectOutcome Outcome,
    ResultStatus? Status,
    PendingRow? Row,
    string? DiagnosticCode,
    string? Message);

internal sealed class JobFolderInspector
{
    public static InspectOutcome Inspect(
        PackageJobDescriptor job,
        string root,
        int packageMaxJobId,
        string resultsPath,
        CollectRequest request,
        DateTimeOffset now)
    {
        var folder = JobFolderLayout.Resolve(root, job.JobId, packageMaxJobId, out var ambiguity);
        if (ambiguity is not null)
        {
            return Invalid(ResultsDiagnosticCodes.JobFolder, ambiguity);
        }

        if (folder is null)
        {
            var hint = JobFolderLayout.HasLegacyFolder(root, job.JobId)
                ? " Legacy Job%05d folders are not supported; use the ADR 0019 sharded output layout."
                : string.Empty;
            return new InspectOutcome(
                CollectOutcome.Missing,
                null,
                null,
                ResultsDiagnosticCodes.JobFolder,
                $"Job {job.JobId} has no recognized shard files under '{root}'.{hint}");
        }

        var solverPath = JobFolderLayout.ExpectedFile(folder, "-solver.json");
        var hasSolver = File.Exists(solverPath);
        if (!hasSolver)
        {
            return InspectHardCrash(job, folder, resultsPath, request, now);
        }

        var parsed = SolverSummaryReader.Read(solverPath, job.JobId, folder.Prefix);
        if (!parsed.IsSuccess)
        {
            return Invalid(ResultsDiagnosticCodes.JobFolder, $"Job {job.JobId}: {parsed.Error}");
        }

        var summary = parsed.Summary!;
        var mapping = MapStatus(summary);
        if (mapping.Invalid is not null)
        {
            return Invalid(ResultsDiagnosticCodes.JobFolder, $"Job {job.JobId}: {mapping.Invalid}");
        }

        if (mapping.Skip)
        {
            return new InspectOutcome(
                CollectOutcome.Skipped,
                null,
                null,
                ResultsDiagnosticCodes.JobFolder,
                $"Job {job.JobId} is non-terminal ({summary.AbortReason}); no row written.");
        }

        var stdout = ReadLog(JobFolderLayout.ExpectedFile(folder, "-stdout.log"), request.Options.MaxLogBytes, out var logError);
        if (logError is not null)
        {
            return Invalid(ResultsDiagnosticCodes.JobFolder, $"Job {job.JobId}: {logError}");
        }

        var noSaving = (job.Flags & (uint)SolverJobFlags.NoSaving) != 0;
        var run = LoadDeclaredState(
            job,
            folder,
            summary.RunStatePath,
            preRun: false,
            summary,
            request.Options,
            allowMissing: noSaving);
        if (run.Error is not null)
        {
            return Invalid(run.Code ?? ResultsDiagnosticCodes.JobFolder, $"Job {job.JobId}: {run.Error}");
        }

        var preRun = LoadDeclaredState(
            job,
            folder,
            summary.PreRunStatePath,
            preRun: true,
            summary,
            request.Options,
            allowMissing: false);
        if (preRun.Error is not null)
        {
            return Invalid(preRun.Code ?? ResultsDiagnosticCodes.JobFolder, $"Job {job.JobId}: {preRun.Error}");
        }

        var status = mapping.Status!.Value;
        if (status is ResultStatus.Completed or ResultStatus.Cancelled or ResultStatus.Aborted &&
            !noSaving && run.Bytes is null && summary.RunStatePath is not null)
        {
            return Invalid(
                ResultsDiagnosticCodes.JobFolder,
                $"Job {job.JobId}: run state '{summary.RunStatePath}' is missing.");
        }

        if (job.Kind == "mmc" && preRun.Bytes is not null)
        {
            return Invalid(ResultsDiagnosticCodes.BindingMismatch, $"Job {job.JobId}: MMC jobs cannot carry a pre-run state.");
        }

        var row = BuildRow(
            job,
            status,
            summary.ExitCode,
            summary.CompletedUtc,
            summary.WallTimeS,
            stdout,
            status == ResultStatus.Failed ? summary.Error : null,
            run.Bytes,
            preRun.Bytes,
            resultsPath,
            request,
            now);
        return new InspectOutcome(
            status == ResultStatus.Failed ? CollectOutcome.Failed : CollectOutcome.Collected,
            status,
            row,
            null,
            null);
    }

    private static InspectOutcome InspectHardCrash(
        PackageJobDescriptor job,
        ResolvedJobFolder folder,
        string resultsPath,
        CollectRequest request,
        DateTimeOffset now)
    {
        var stdoutPath = JobFolderLayout.ExpectedFile(folder, "-stdout.log");
        var stderrPath = JobFolderLayout.ExpectedFile(folder, "-stderr.log");
        var stdout = ReadLog(stdoutPath, request.Options.MaxLogBytes, out var logError);
        if (logError is not null)
        {
            return Invalid(ResultsDiagnosticCodes.JobFolder, $"Job {job.JobId}: {logError}");
        }

        var (exitCode, abortReason) = SolverSummaryReader.ParseLastFinalSummary(stdout ?? string.Empty);
        var stderrTail = ReadTail(stderrPath, request.Options.MaxErrorTailBytes);
        var errorMessage = "solver.json is missing (hard crash)";
        if (!string.IsNullOrEmpty(abortReason))
        {
            errorMessage += $"; ABORT_REASON={abortReason}";
        }

        if (!string.IsNullOrEmpty(stderrTail))
        {
            errorMessage += $"; stderr: {stderrTail}";
        }

        var runPath = JobFolderLayout.ExpectedFile(folder, "-run.mcs");
        var preRunPath = JobFolderLayout.ExpectedFile(folder, "-prerun.mcs");
        var run = File.Exists(runPath)
            ? LoadStateFile(job, runPath, preRun: false, summarySeedHash: null, request.Options)
            : new StateLoadResult(null, null, null);
        if (run.Error is not null)
        {
            return Invalid(run.Code ?? ResultsDiagnosticCodes.BindingMismatch, $"Job {job.JobId}: {run.Error}");
        }

        var preRun = File.Exists(preRunPath)
            ? LoadStateFile(job, preRunPath, preRun: true, summarySeedHash: null, request.Options)
            : new StateLoadResult(null, null, null);
        if (preRun.Error is not null)
        {
            return Invalid(preRun.Code ?? ResultsDiagnosticCodes.BindingMismatch, $"Job {job.JobId}: {preRun.Error}");
        }

        var row = BuildRow(
            job,
            ResultStatus.Failed,
            exitCode,
            completedUtc: null,
            wallTimeS: null,
            stdout,
            errorMessage,
            run.Bytes,
            preRun.Bytes,
            resultsPath,
            request,
            now);
        return new InspectOutcome(CollectOutcome.Failed, ResultStatus.Failed, row, null, null);
    }

    private static (ResultStatus? Status, bool Skip, string? Invalid) MapStatus(SolverSummary summary)
    {
        if (summary.AbortReason is "running" or "prerun")
        {
            return summary.ExitCode == 0
                ? (null, true, null)
                : (null, false, $"exitCode {summary.ExitCode} is inconsistent with abortReason '{summary.AbortReason}'.");
        }

        if (summary.ExitCode is 0 or 18 &&
            summary.AbortReason is "completed" or "equilibrium")
        {
            return (ResultStatus.Completed, false, null);
        }

        if (summary.ExitCode == 15 && summary.AbortReason == "cancelled")
        {
            return (ResultStatus.Cancelled, false, null);
        }

        if (summary.ExitCode == 14 &&
            summary.AbortReason is "timeLimit" or "rateLimit")
        {
            return (ResultStatus.Aborted, false, null);
        }

        if (summary.AbortReason == "error" &&
            summary.ExitCode is not (0 or 14 or 15 or 18))
        {
            return (ResultStatus.Failed, false, null);
        }

        return (null, false,
            $"inconsistent exitCode {summary.ExitCode} and abortReason '{summary.AbortReason}'.");
    }

    private static StateLoadResult LoadDeclaredState(
        PackageJobDescriptor job,
        ResolvedJobFolder folder,
        string? relativePath,
        bool preRun,
        SolverSummary summary,
        CollectOptions options,
        bool allowMissing)
    {
        if (relativePath is null)
        {
            return new StateLoadResult(null, null, null);
        }

        var path = Path.Combine(folder.Directory, relativePath);
        if (!File.Exists(path))
        {
            if (allowMissing && !preRun)
            {
                return new StateLoadResult(null, null, null);
            }

            return new StateLoadResult(null, ResultsDiagnosticCodes.JobFolder, $"declared state '{relativePath}' is missing.");
        }

        if (preRun && job.Kind == "mmc")
        {
            return new StateLoadResult(null, ResultsDiagnosticCodes.BindingMismatch, "MMC jobs cannot carry a pre-run state.");
        }

        return LoadStateFile(job, path, preRun, summary.SeedHash, options);
    }

    private static StateLoadResult LoadStateFile(
        PackageJobDescriptor job,
        string path,
        bool preRun,
        string? summarySeedHash,
        CollectOptions options)
    {
        var effectiveCap = Math.Min(options.StateReaderOptions.MaxEncodedBytes, options.StateReaderOptions.MaxSingleArrayBytes);
        try
        {
            var info = new FileInfo(path);
            if (info.Length > effectiveCap)
            {
                return new StateLoadResult(null, ResultsDiagnosticCodes.StateDecode,
                    $"state '{path}' exceeds the effective {effectiveCap}-byte cap.");
            }

            var bytes = new byte[checked((int)info.Length)];
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                stream.ReadExactly(bytes);
            }

            var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
            using var reader = McsReader.FromBytes(bytes, options.StateReaderOptions);
            var metadata = reader.Metadata;
            var expectedPhase = preRun ? "prerun" : "run";
            var expectedKind = job.Kind;
            if (metadata.JobId != (uint)job.JobId ||
                metadata.Kind != expectedKind ||
                metadata.Phase != expectedPhase ||
                metadata.ModelSignature != job.Model.Signature ||
                metadata.LatticeSize is not { Length: 3 } ||
                metadata.LatticeSize[0] != (uint)job.LatticeA ||
                metadata.LatticeSize[1] != (uint)job.LatticeB ||
                metadata.LatticeSize[2] != (uint)job.LatticeC ||
                metadata.PositionCount != (uint)job.Model.PositionCount ||
                metadata.ParticleCount != (uint)job.Model.ParticleCount)
            {
                return new StateLoadResult(null, ResultsDiagnosticCodes.BindingMismatch,
                    $"{expectedPhase} state metadata disagrees with the job/model binding.");
            }

            if (summarySeedHash is not null && metadata.SeedHash != summarySeedHash)
            {
                return new StateLoadResult(null, ResultsDiagnosticCodes.BindingMismatch,
                    $"{expectedPhase} state seedHash disagrees with solver.json.");
            }

            if (!CellVectorsMatch(metadata.CellVectorsAngstrom, job.Model.CellVectorsAngstrom) ||
                !ChargesMatch(metadata.ParticleCharges, job.Model.ParticleCharges) ||
                metadata.ParticleSymbols.AsSpan().SequenceEqual(job.Model.ParticleSymbols.AsSpan()) is false ||
                metadata.ParticleVacancyFlags.AsSpan().SequenceEqual(job.Model.ParticleVacancyFlags.AsSpan()) is false)
            {
                return new StateLoadResult(null, ResultsDiagnosticCodes.BindingMismatch,
                    $"{expectedPhase} state geometry/particle metadata disagrees with the model.");
            }

            return new StateLoadResult(bytes, hash, null);
        }
        catch (McsReaderException exception)
        {
            return new StateLoadResult(null, exception.Code, exception.Message);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new StateLoadResult(null, ResultsDiagnosticCodes.JobFolder,
                $"state '{path}' could not be read: {exception.Message}");
        }
    }

    private static PendingRow BuildRow(
        PackageJobDescriptor job,
        ResultStatus status,
        int? exitCode,
        DateTimeOffset? completedUtc,
        double? wallTimeS,
        string? stdout,
        string? errorMessage,
        byte[]? runState,
        byte[]? preRunState,
        string resultsPath,
        CollectRequest request,
        DateTimeOffset now)
    {
        var options = request.Options;
        var (runStorage, runPath, runHash) = DecideStorage(
            runState, "run", job.JobId, resultsPath, request, options);
        var (preStorage, prePath, preHash) = DecideStorage(
            preRunState, "prerun", job.JobId, resultsPath, request, options);
        return new PendingRow(
            job.JobId,
            status == ResultStatus.Failed ? CollectOutcome.Failed : CollectOutcome.Collected,
            status,
            exitCode,
            null,
            completedUtc,
            wallTimeS,
            stdout,
            errorMessage,
            now,
            runState,
            runStorage,
            runPath,
            runHash,
            preRunState,
            preStorage,
            prePath,
            preHash,
            null,
            null);
    }

    private static (string Storage, string? Path, string? Hash) DecideStorage(
        byte[]? bytes,
        string phase,
        int jobId,
        string resultsPath,
        CollectRequest request,
        CollectOptions options)
    {
        if (bytes is null)
        {
            return ("embedded", null, null);
        }

        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var external = request.ExternalStates || bytes.LongLength > options.MaxEmbeddedStateBytes;
        if (!external)
        {
            return ("embedded", null, hash);
        }

        var stem = Path.GetFileNameWithoutExtension(resultsPath);
        var relative = $"{stem}.states/{jobId:D8}-{phase}-{hash}.mcs";
        return ("external", relative, hash);
    }

    private static string? ReadLog(string path, long maxBytes, out string? error)
    {
        error = null;
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var info = new FileInfo(path);
            if (info.Length > maxBytes)
            {
                error = $"log '{path}' exceeds the {maxBytes}-byte limit.";
                return null;
            }

            return Encoding.UTF8.GetString(File.ReadAllBytes(path));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            error = $"log '{path}' could not be read: {exception.Message}";
            return null;
        }
    }

    private static string? ReadTail(string path, long maxBytes)
    {
        if (!File.Exists(path) || maxBytes <= 0)
        {
            return null;
        }

        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var length = stream.Length;
            var take = (int)Math.Min(length, maxBytes);
            stream.Seek(length - take, SeekOrigin.Begin);
            var bytes = new byte[take];
            stream.ReadExactly(bytes);
            var text = Encoding.UTF8.GetString(bytes);
            return text.Trim();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    private static InspectOutcome Invalid(string code, string message) =>
        new(CollectOutcome.Invalid, null, null, code, message);

    private static bool CellVectorsMatch(double[][]? state, System.Collections.Immutable.ImmutableArray<Evaluation.Vector3D> model)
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

            if (!Near(state[row][0], model[row].X) ||
                !Near(state[row][1], model[row].Y) ||
                !Near(state[row][2], model[row].Z))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ChargesMatch(double[]? state, System.Collections.Immutable.ImmutableArray<double> model)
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

    private sealed record StateLoadResult(byte[]? Bytes, string? HashOrCode, string? Error)
    {
        public string? Code => Error is not null && HashOrCode?.StartsWith("RES", StringComparison.Ordinal) == true
            ? HashOrCode
            : null;

        public string? Hash => Error is null ? HashOrCode : null;
    }
}
