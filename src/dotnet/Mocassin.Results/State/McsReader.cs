// SPDX-License-Identifier: MIT

using System.Buffers.Binary;
using System.Globalization;
using System.Text.RegularExpressions;
using MessagePack;
using Mocassin.Contracts.Results;
using Mocassin.Contracts.State;
using Mocassin.Results.State.Internal;

namespace Mocassin.Results.State;

/// <summary>
/// Safe, bounded reader for a version-1 MessagePack <c>.mcs</c> state document.
/// </summary>
/// <remarks>
/// Malformed encodings, oversized declarations, format or version failures, and semantic validation failures fail
/// closed as <see cref="McsReaderException"/> rather than escaping as unhandled exceptions. Pre-scan, decode,
/// format, version, and size-cap failures use <c>RES001</c> (`Decode`, `Format`, `Version`, `SizeCap`); semantic
/// validation and normalization failures, including overflowing lattice dimension products, null list elements,
/// and out-of-range structural values, use <see cref="McsErrorKind.Validation"/> and <c>RES002</c>.
/// </remarks>
public sealed partial class McsReader : IDisposable
{
    private static readonly MessagePackSerializerOptions serializerOptions =
        MessagePackSerializerOptions.Standard.WithSecurity(MessagePackSecurity.UntrustedData);

    private static readonly string[] abortReasons =
    [
        "running", "prerun", "completed", "equilibrium", "timeLimit", "rateLimit", "cancelled", "error",
    ];

    private McsDocument? state;
    private bool disposed;

    private McsReader(McsDocument state)
    {
        this.state = state;
    }

    /// <summary>Opens and validates a <c>.mcs</c> file.</summary>
    /// <param name="path">The state file path.</param>
    /// <param name="options">Optional size/depth limits.</param>
    /// <returns>The reader owning the decoded document.</returns>
    public static McsReader Open(string path, McsReaderOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        options ??= new McsReaderOptions();
        ValidateOptions(options);
        if (!File.Exists(path))
        {
            throw new McsReaderException(
                McsErrorKind.Io,
                ResultsDiagnosticCodes.StateDecode,
                $"The state file '{path}' does not exist.",
                path);
        }

        var effectiveCap = EffectiveCap(options.MaxEncodedBytes, options.MaxSingleArrayBytes);
        try
        {
            var info = new FileInfo(path);
            if (info.Length > effectiveCap)
            {
                throw new McsReaderException(
                    McsErrorKind.SizeCap,
                    ResultsDiagnosticCodes.StateDecode,
                    $"The state file '{path}' is {info.Length} bytes, above the effective {effectiveCap}-byte cap.",
                    path);
            }

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var buffer = new MemoryStream(checked((int)info.Length));
            stream.CopyTo(buffer);
            return FromBytes(buffer.GetBuffer().AsMemory(0, checked((int)buffer.Length)), options, path);
        }
        catch (McsReaderException)
        {
            throw;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new McsReaderException(
                McsErrorKind.Io,
                ResultsDiagnosticCodes.StateDecode,
                $"The state file '{path}' could not be read: {exception.Message}",
                path,
                exception);
        }
    }

    /// <summary>Decodes and validates a <c>.mcs</c> document from bytes.</summary>
    /// <param name="bytes">The exact encoded document.</param>
    /// <param name="options">Optional size/depth limits.</param>
    /// <returns>The reader owning the decoded document.</returns>
    public static McsReader FromBytes(ReadOnlyMemory<byte> bytes, McsReaderOptions? options = null)
    {
        return FromBytes(bytes, options ?? new McsReaderOptions(), path: null);
    }

    private static McsReader FromBytes(ReadOnlyMemory<byte> bytes, McsReaderOptions options, string? path)
    {
        ValidateOptions(options);
        var effectiveCap = EffectiveCap(options.MaxEncodedBytes, options.MaxSingleArrayBytes);
        if (bytes.Length > effectiveCap)
        {
            throw new McsReaderException(
                McsErrorKind.SizeCap,
                ResultsDiagnosticCodes.StateDecode,
                $"The state document is {bytes.Length} bytes, above the effective {effectiveCap}-byte cap.",
                path);
        }

        McsDocument document;
        try
        {
            McsMessagePackScan.Validate(
                bytes,
                options.MaxEncodedBytes,
                options.MaxSingleArrayBytes,
                options.MaxDepth);
            document = MessagePackSerializer.Deserialize<McsDocument>(bytes, serializerOptions)
                ?? throw new McsReaderException(
                    McsErrorKind.Decode,
                    ResultsDiagnosticCodes.StateDecode,
                    "The .mcs document decoded to null.",
                    path);
        }
        catch (McsReaderException)
        {
            throw;
        }
        catch (Exception exception) when (IsContainable(exception))
        {
            throw new McsReaderException(
                McsErrorKind.Decode,
                ResultsDiagnosticCodes.StateDecode,
                $"The .mcs document is not valid MessagePack: {exception.Message}",
                path,
                exception);
        }

        try
        {
            ValidateDocument(document);
            NormalizeOptionalFields(document);
        }
        catch (McsReaderException)
        {
            throw;
        }
        catch (Exception exception) when (IsContainable(exception))
        {
            throw new McsReaderException(
                McsErrorKind.Validation,
                ResultsDiagnosticCodes.StateValidation,
                $"The .mcs document failed semantic validation: {exception.Message}",
                path,
                exception);
        }

        return new McsReader(document);
    }

    /// <summary>Gets the validated document.</summary>
    public McsDocument State => GetState();

    /// <summary>Gets the metadata.</summary>
    public McsMetadata Metadata => GetState().Metadata;

    /// <summary>Gets the lattice bytes.</summary>
    public ReadOnlyMemory<byte> Lattice => GetState().Lattice;

    /// <summary>Gets the per-particle counters.</summary>
    public IReadOnlyList<McsCycleCounter> Counters => GetState().Counters;

    /// <summary>Gets the global tracker values (empty for MMC).</summary>
    public IReadOnlyList<McsVector3> GlobalTrackers => GetState().GlobalTrackers ?? [];

    /// <summary>Gets the mobile tracker values (empty for MMC).</summary>
    public IReadOnlyList<McsVector3> MobileTrackers => GetState().MobileTrackers ?? [];

    /// <summary>Gets the static tracker values (empty for MMC).</summary>
    public IReadOnlyList<McsVector3> StaticTrackers => GetState().StaticTrackers ?? [];

    /// <summary>Gets the live mobile mapping (empty for MMC).</summary>
    public IReadOnlyList<uint> MobileMapping => GetState().MobileMapping ?? [];

    /// <summary>Gets the jump statistics (empty when absent/disabled).</summary>
    public IReadOnlyList<McsJumpStatistics> JumpStatistics => GetState().JumpStatistics ?? [];

    /// <summary>Gets the energy samples.</summary>
    public IReadOnlyList<McsEnergySample> EnergySamples => GetState().EnergySamples ?? [];

    /// <inheritdoc />
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        state = null;
    }

    private McsDocument GetState()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return state!;
    }

    private static void ValidateOptions(McsReaderOptions options)
    {
        if (options.MaxEncodedBytes < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxEncodedBytes must be positive.");
        }

        if (options.MaxSingleArrayBytes < 1 || options.MaxSingleArrayBytes > Array.MaxLength)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxSingleArrayBytes must be within the array limit.");
        }

        if (options.MaxDepth < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxDepth must be positive.");
        }
    }

    private static long EffectiveCap(long maxEncodedBytes, int maxSingleArrayBytes) =>
        Math.Min(maxEncodedBytes, maxSingleArrayBytes);

    private static bool IsContainable(Exception exception) =>
        exception is not (OutOfMemoryException or StackOverflowException or AccessViolationException);

    private static ulong ComputeEnvironmentCount(uint[] latticeSize, uint positionCount)
    {
        const ulong limit = int.MaxValue;
        var product = 1UL;
        foreach (var axis in latticeSize)
        {
            if (axis == 0 || product > limit / axis)
            {
                throw Invalid("metadata lattice A*B*C*positionCount exceeds the array limit.");
            }

            product *= axis;
        }

        if (positionCount == 0 || product > limit / positionCount)
        {
            throw Invalid("metadata lattice A*B*C*positionCount exceeds the array limit.");
        }

        return product * positionCount;
    }

    private static void NormalizeOptionalFields(McsDocument document)
    {
        document.Counters ??= [];
        document.GlobalTrackers ??= [];
        document.MobileTrackers ??= [];
        document.StaticTrackers ??= [];
        document.MobileMapping ??= [];
        document.JumpStatistics ??= [];
        document.EnergySamples ??= [];
    }

    private static void ValidateDocument(McsDocument document)
    {
        Require(document.Format == "mocassin.mcs", $"Unsupported .mcs format '{document.Format}'.",
            McsErrorKind.Format, ResultsDiagnosticCodes.StateDecode);
        Require(document.FormatVersion == 1,
            $"Unsupported .mcs formatVersion {document.FormatVersion}; this reader supports 1.",
            McsErrorKind.Version, ResultsDiagnosticCodes.StateDecode);
        var metadata = document.Metadata
            ?? throw Invalid("metadata is missing.");
        if (metadata.Kind is not ("kmc" or "mmc"))
        {
            throw Invalid($"metadata.kind '{metadata.Kind}' is not kmc or mmc.");
        }

        if (metadata.Phase is not ("run" or "prerun"))
        {
            throw Invalid($"metadata.phase '{metadata.Phase}' is not run or prerun.");
        }

        Require(!string.IsNullOrEmpty(metadata.SolverVersion), "metadata.solverVersion is empty.");
        Require(IsLowerHex64(metadata.ModelSignature), "metadata.modelSignature must be 64 lowercase hex characters.");
        Require(IsLowerHex64(metadata.SeedHash), "metadata.seedHash must be 64 lowercase hex characters.");
        Require(IsIsoUtc(metadata.CreatedUtc), "metadata.createdUtc must be an ISO-8601 UTC timestamp.");
        Require(double.IsFinite(metadata.TemperatureK) && metadata.TemperatureK > 0,
            "metadata.temperatureK must be finite and positive.");
        Require(double.IsFinite(metadata.ElectricFieldVm) && metadata.ElectricFieldVm >= 0,
            "metadata.electricFieldVm must be finite and non-negative.");
        Require(metadata.ElectricFieldDirection is { Length: 3 }, "metadata.electricFieldDirection must have 3 values.");
        Require(metadata.ElectricFieldDirection.All(double.IsFinite), "metadata.electricFieldDirection must be finite.");
        if (metadata.ElectricFieldVm > 0)
        {
            var norm = Math.Sqrt(metadata.ElectricFieldDirection.Sum(static value => value * value));
            Require(Math.Abs(norm - 1.0) <= 1e-6,
                "metadata.electricFieldDirection must be normalized when the field modulus is non-zero.");
        }

        Require(metadata.LatticeSize is { Length: 3 } && metadata.LatticeSize.All(static value => value > 0),
            "metadata.latticeSize must contain three non-zero axes.");
        Require(metadata.PositionCount > 0, "metadata.positionCount must be non-zero.");
        Require(metadata.ParticleCount > 0, "metadata.particleCount must be non-zero.");
        Require(metadata.CellVectorsAngstrom is { Length: 3 } &&
                metadata.CellVectorsAngstrom.All(static row => row is { Length: 3 } && row.All(double.IsFinite)),
            "metadata.cellVectorsAngstrom must be a finite 3x3 matrix.");
        var cellVectors = metadata.CellVectorsAngstrom ?? throw Invalid("metadata.cellVectorsAngstrom is missing.");
        Require(Math.Abs(Determinant(cellVectors)) > 0 && double.IsFinite(Determinant(cellVectors)),
            "metadata.cellVectorsAngstrom must be non-singular.");
        var charges = metadata.ParticleCharges ?? throw Invalid("metadata.particleCharges is missing.");
        var symbols = metadata.ParticleSymbols ?? throw Invalid("metadata.particleSymbols is missing.");
        var vacancyFlags = metadata.ParticleVacancyFlags ?? throw Invalid("metadata.particleVacancyFlags is missing.");
        Require(charges.Length == metadata.ParticleCount &&
                symbols.Length == metadata.ParticleCount &&
                vacancyFlags.Length == metadata.ParticleCount,
            "metadata particle arrays must match particleCount.");
        Require(charges.All(double.IsFinite), "metadata.particleCharges must be finite.");
        Require(!ContainsNull(symbols), "metadata.particleSymbols must not contain null entries.");

        var latticeSize = metadata.LatticeSize ?? throw Invalid("metadata.latticeSize is missing.");
        var environmentCount = ComputeEnvironmentCount(latticeSize, metadata.PositionCount);
        var lattice = document.Lattice ?? throw Invalid("lattice is missing.");
        Require(lattice.Length == (int)environmentCount, $"lattice length must be {environmentCount} bytes.");
        Require(lattice.All(value => value < metadata.ParticleCount),
            "lattice contains a particle index outside particleCount.");
        var counters = document.Counters ?? throw Invalid("counters is missing.");
        Require(counters.Count == metadata.ParticleCount, "counters must contain one entry per particle.");
        for (var index = 0; index < counters.Count; index++)
        {
            McsCycleCounter? counter = counters[index];
            if (counter is null)
            {
                throw Invalid($"counters[{index}] must not be null.");
            }

            Require(counter.ParticleIndex == (uint)index,
                $"counters[{index}].particleIndex must equal its array position.");
        }

        Require(metadata.McsCount <= metadata.CycleCount, "metadata.mcsCount must not exceed cycleCount.");
        Require(metadata.SimulatedTimeS >= 0 && double.IsFinite(metadata.SimulatedTimeS),
            "metadata.simulatedTimeS must be finite and non-negative.");
        Require(metadata.WallTimeS is { } wall && wall >= 0 && double.IsFinite(wall),
            "metadata.wallTimeS is missing or invalid.");
        Require(double.IsFinite(metadata.NormalizationFactor) && metadata.NormalizationFactor > 0,
            "metadata.normalizationFactor must be finite and positive.");
        Require(double.IsFinite(metadata.FixedNormalizationFactor) && metadata.FixedNormalizationFactor > 0,
            "metadata.fixedNormalizationFactor must be finite and positive.");
        Require(double.IsFinite(metadata.RawMaxJumpProbability) && metadata.RawMaxJumpProbability >= 0,
            "metadata.rawMaxJumpProbability must be finite and non-negative.");
        Require(double.IsFinite(metadata.LatticeEnergyEv), "metadata.latticeEnergyEv must be finite.");
        Require(metadata.Units is not null &&
                metadata.Units.Energy == "eV" &&
                metadata.Units.Time == "s" &&
                metadata.Units.Length == "angstrom" &&
                metadata.Units.Tracker == "fractional",
            "metadata.units must be energy=eV, time=s, length=angstrom, tracker=fractional.");
        Require(metadata.RngAlgorithm == "chacha12-v1", "metadata.rngAlgorithm must be chacha12-v1.");
        ValidateRngState(metadata.RngState);
        Require(metadata.AbortReason is not null && abortReasons.Contains(metadata.AbortReason, StringComparer.Ordinal),
            $"metadata.abortReason '{metadata.AbortReason}' is not a v1 reason.");
        if (metadata.Runner is { } runner)
        {
            Require(!string.IsNullOrEmpty(runner.Os) && !string.IsNullOrEmpty(runner.Arch),
                "metadata.runner must have non-empty os and arch.");
        }

        var trackerCounts = metadata.TrackerCounts ?? throw Invalid("metadata.trackerCounts is missing.");
        ValidateEnergySamples(document, environmentCount);
        if (metadata.Kind == "kmc")
        {
            ValidateKmc(document, metadata, trackerCounts, environmentCount);
        }
        else
        {
            ValidateMmc(document, metadata, trackerCounts, environmentCount);
        }
    }

    private static void ValidateKmc(
        McsDocument document,
        McsMetadata metadata,
        McsTrackerCounts counts,
        ulong environmentCount)
    {
        Require(metadata.PrerunGoal <= metadata.TotalGoal, "metadata.prerunGoal must not exceed totalGoal.");
        var global = document.GlobalTrackers ?? throw Invalid("globalTrackers is missing.");
        var mobile = document.MobileTrackers ?? throw Invalid("mobileTrackers is missing.");
        var staticTrackers = document.StaticTrackers ?? throw Invalid("staticTrackers is missing.");
        var mapping = document.MobileMapping ?? throw Invalid("mobileMapping is missing.");
        var jumps = document.JumpStatistics ?? throw Invalid("jumpStatistics is missing.");
        Require(global.Count == counts.Global &&
                mobile.Count == counts.Mobile &&
                staticTrackers.Count == counts.Static &&
                mapping.Count == counts.Mobile,
            "KMC tracker arrays must match metadata.trackerCounts.");
        ValidateTrackerVectors(global, "globalTrackers");
        ValidateTrackerVectors(mobile, "mobileTrackers");
        ValidateTrackerVectors(staticTrackers, "staticTrackers");
        ValidateMobileMapping(mapping, document.Lattice ?? throw Invalid("lattice is missing."), counts.Mobile);
        if (jumps.Count == 0)
        {
            return;
        }

        Require(jumps.Count == counts.Global,
            "jumpStatistics must be empty or cover every global tracker.");
        var seen = new bool[checked((int)counts.Global)];
        for (var index = 0; index < jumps.Count; index++)
        {
            McsJumpStatistics? entry = jumps[index];
            if (entry is null)
            {
                throw Invalid($"jumpStatistics[{index}] must not be null.");
            }

            Require(entry.GlobalTrackerIndex < counts.Global && !seen[checked((int)entry.GlobalTrackerIndex)],
                "jumpStatistics.globalTrackerIndex must be unique and in range.");
            seen[checked((int)entry.GlobalTrackerIndex)] = true;
            Require(entry.ParticleIndex < metadata.ParticleCount,
                "jumpStatistics.particleIndex must be below particleCount.");
            ValidateHistogram(entry.Edge, "edge");
            ValidateHistogram(entry.PositiveConfiguration, "positiveConfiguration");
            ValidateHistogram(entry.NegativeConfiguration, "negativeConfiguration");
            ValidateHistogram(entry.Total, "total");
        }

        Require(seen.All(static value => value), "jumpStatistics must cover every global tracker exactly once.");
    }

    private static void ValidateMmc(
        McsDocument document,
        McsMetadata metadata,
        McsTrackerCounts counts,
        ulong environmentCount)
    {
        Require(metadata.Phase == "run", "MMC documents must have phase 'run'.");
        Require(counts.Global == 0 && counts.Mobile == 0 && counts.Static == 0,
            "MMC documents must have zero tracker counts.");
        Require(document.GlobalTrackers is null or { Count: 0 } &&
                document.MobileTrackers is null or { Count: 0 } &&
                document.StaticTrackers is null or { Count: 0 } &&
                document.MobileMapping is null or { Count: 0 } &&
                document.JumpStatistics is null or { Count: 0 },
            "MMC documents must omit or empty KMC fields.");
        Require(metadata.PrerunGoal == 0 && metadata.TotalGoal == 0, "MMC goals must be zero.");
        Require(metadata.SimulatedTimeS == 0.0, "MMC simulatedTimeS must be zero.");
        Require(metadata.NormalizationFactor == 1.0 && metadata.FixedNormalizationFactor == 1.0,
            "MMC normalization factors must be one.");
        Require(metadata.RawMaxJumpProbability == 0.0, "MMC rawMaxJumpProbability must be zero.");
        _ = environmentCount;
    }

    private static void ValidateEnergySamples(McsDocument document, ulong environmentCount)
    {
        var samples = document.EnergySamples;
        if (samples is not null)
        {
            ulong? previous = null;
            for (var index = 0; index < samples.Count; index++)
            {
                McsEnergySample? sample = samples[index];
                if (sample is null)
                {
                    throw Invalid($"energySamples[{index}] must not be null.");
                }

                Require(sample.Mcs <= document.Metadata.McsCount, "energySamples.mcs must not exceed mcsCount.");
                Require(previous is null || sample.Mcs > previous, "energySamples.mcs must be strictly increasing.");
                previous = sample.Mcs;
                Require(double.IsFinite(sample.LatticeEnergyEv) && double.IsFinite(sample.AcceptedDeltaEv),
                    "energySamples values must be finite.");
            }
        }

        if (document.ParticlePositions is { } positions)
        {
            Require(positions.Count == document.Metadata.TrackerCounts?.Mobile,
                "particlePositions must match trackerCounts.mobile.");
            Require(positions.All(position => position < environmentCount),
                "particlePositions contains an out-of-range environment.");
        }
    }

    private static void ValidateMobileMapping(List<uint> mapping, byte[] lattice, uint mobile)
    {
        Require(mapping.Count == mobile, "mobileMapping must match trackerCounts.mobile.");
        var seen = new bool[lattice.Length];
        foreach (var environment in mapping)
        {
            Require(environment < lattice.Length, "mobileMapping contains an out-of-range environment.");
            Require(!seen[environment], "mobileMapping contains a duplicate environment.");
            Require(lattice[environment] != 0, "mobileMapping contains a void environment.");
            seen[environment] = true;
        }

        for (var environment = 0; environment < lattice.Length; environment++)
        {
            if (lattice[environment] != 0)
            {
                Require(seen[environment], "mobileMapping is missing a non-void environment.");
            }
        }
    }

    private static void ValidateTrackerVectors(List<McsVector3> vectors, string field)
    {
        for (var index = 0; index < vectors.Count; index++)
        {
            McsVector3? vector = vectors[index];
            if (vector is null)
            {
                throw Invalid($"{field}[{index}] must not be null.");
            }

            Require(IsFinite(vector), "KMC tracker vectors must be finite.");
        }
    }

    private static void ValidateHistogram(McsHistogram? histogram, string field)
    {
        if (histogram is null)
        {
            throw Invalid($"jumpStatistics.{field} must not be null.");
        }

        Require(histogram.Bins is { Length: 1000 }, $"jumpStatistics.{field} must have 1000 bins.");
        Require(double.IsFinite(histogram.MinEv) && double.IsFinite(histogram.MaxEv),
            $"jumpStatistics.{field} bounds must be finite.");
        Require(histogram.MinEv < histogram.MaxEv, $"jumpStatistics.{field} minEv must be below maxEv.");
        Require(double.IsFinite(histogram.MaxEv - histogram.MinEv),
            $"jumpStatistics.{field} width must be finite.");
    }

    private static void ValidateRngState(byte[]? rngState)
    {
        Require(rngState is { Length: 64 }, "metadata.rngState must be exactly 64 bytes.");
        var raw = rngState!;
        Require(raw[0] == (byte)'M' && raw[1] == (byte)'C' && raw[2] == (byte)'R' && raw[3] == (byte)'1',
            "metadata.rngState magic must be MCR1.");
        var version = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(4, 4));
        Require(version == 1, $"metadata.rngState version {version} is unsupported.");
        var high = BinaryPrimitives.ReadUInt64LittleEndian(raw.AsSpan(24, 8));
        Require(high < 1UL << 4,
            "metadata.rngState word position exceeds the ChaCha12 68-bit counter.");
    }

    private static bool IsFinite(McsVector3 vector) =>
        double.IsFinite(vector.X) && double.IsFinite(vector.Y) && double.IsFinite(vector.Z);

    private static bool ContainsNull(string[] values)
    {
        for (var index = 0; index < values.Length; index++)
        {
            if (values[index] is null)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsLowerHex64(string? value) =>
        value is { Length: 64 } && value.All(static character =>
            character is >= '0' and <= '9' or >= 'a' and <= 'f');

    private static bool IsIsoUtc(string? value)
    {
        if (string.IsNullOrEmpty(value) || !UtcPattern().IsMatch(value))
        {
            return false;
        }

        return DateTimeOffset.TryParse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out _);
    }

    private static double Determinant(double[][] matrix) =>
        matrix[0][0] * (matrix[1][1] * matrix[2][2] - matrix[1][2] * matrix[2][1]) -
        matrix[0][1] * (matrix[1][0] * matrix[2][2] - matrix[1][2] * matrix[2][0]) +
        matrix[0][2] * (matrix[1][0] * matrix[2][1] - matrix[1][1] * matrix[2][0]);

    private static void Require(
        bool condition,
        string message,
        McsErrorKind kind = McsErrorKind.Validation,
        string code = ResultsDiagnosticCodes.StateValidation)
    {
        if (!condition)
        {
            throw new McsReaderException(kind, code, message);
        }
    }

    private static McsReaderException Invalid(string message) =>
        new(McsErrorKind.Validation, ResultsDiagnosticCodes.StateValidation, message);

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?(?:Z|\+00:00)$")]
    private static partial Regex UtcPattern();
}
