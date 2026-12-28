// SPDX-License-Identifier: MIT

using MessagePack;

namespace Mocassin.Contracts.State;

/// <summary>
/// One fractional displacement vector <c>[x, y, z]</c> in a <c>.mcs</c> document.
/// </summary>
[MessagePackObject]
public sealed record McsVector3(
    [property: Key(0)] double X,
    [property: Key(1)] double Y,
    [property: Key(2)] double Z);

/// <summary>
/// The tracker counts declared by a <c>.mcs</c> document.
/// </summary>
[MessagePackObject]
public sealed class McsTrackerCounts
{
    /// <summary>The global tracker count.</summary>
    [Key("global")]
    public uint Global { get; set; }

    /// <summary>The mobile tracker count.</summary>
    [Key("mobile")]
    public uint Mobile { get; set; }

    /// <summary>The static tracker count.</summary>
    [Key("static")]
    public uint Static { get; set; }
}

/// <summary>
/// The fixed v1 units map of a <c>.mcs</c> document.
/// </summary>
[MessagePackObject]
public sealed class McsUnits
{
    /// <summary>The energy unit.</summary>
    [Key("energy")]
    public string Energy { get; set; } = string.Empty;

    /// <summary>The time unit.</summary>
    [Key("time")]
    public string Time { get; set; } = string.Empty;

    /// <summary>The length unit.</summary>
    [Key("length")]
    public string Length { get; set; } = string.Empty;

    /// <summary>The tracker displacement unit.</summary>
    [Key("tracker")]
    public string Tracker { get; set; } = string.Empty;
}

/// <summary>
/// Optional runner provenance of a <c>.mcs</c> document.
/// </summary>
[MessagePackObject]
public sealed class McsRunner
{
    /// <summary>Operating system.</summary>
    [Key("os")]
    public string Os { get; set; } = string.Empty;

    /// <summary>Architecture.</summary>
    [Key("arch")]
    public string Arch { get; set; } = string.Empty;

    /// <summary>Rust compiler version.</summary>
    [Key("rustVersion")]
    public string RustVersion { get; set; } = string.Empty;
}

/// <summary>
/// The self-describing metadata block of a <c>.mcs</c> document.
/// </summary>
[MessagePackObject]
public sealed class McsMetadata
{
    /// <summary>The <c>mocassin-sim</c> release version.</summary>
    [Key("solverVersion")]
    public string SolverVersion { get; set; } = string.Empty;

    /// <summary>The parameterized model signature from the <c>.msl</c>.</summary>
    [Key("modelSignature")]
    public string ModelSignature { get; set; } = string.Empty;

    /// <summary>The package job id.</summary>
    [Key("jobId")]
    public uint JobId { get; set; }

    /// <summary>The job kind wire string (<c>kmc</c> or <c>mmc</c>).</summary>
    [Key("kind")]
    public string Kind { get; set; } = string.Empty;

    /// <summary>The persistence phase wire string (<c>run</c> or <c>prerun</c>).</summary>
    [Key("phase")]
    public string Phase { get; set; } = string.Empty;

    /// <summary>The ISO-8601 UTC creation timestamp.</summary>
    [Key("createdUtc")]
    public string CreatedUtc { get; set; } = string.Empty;

    /// <summary>The supercell <c>[A, B, C]</c>.</summary>
    [Key("latticeSize")]
    public uint[] LatticeSize { get; set; } = [];

    /// <summary>The P1 position count per unit cell.</summary>
    [Key("positionCount")]
    public uint PositionCount { get; set; }

    /// <summary>The compiled particle count including void.</summary>
    [Key("particleCount")]
    public uint ParticleCount { get; set; }

    /// <summary>The Cartesian cell vectors in ångström.</summary>
    [Key("cellVectorsAngstrom")]
    public double[][] CellVectorsAngstrom { get; set; } = [];

    /// <summary>The charge number per particle index.</summary>
    [Key("particleCharges")]
    public double[] ParticleCharges { get; set; } = [];

    /// <summary>The symbol per particle index.</summary>
    [Key("particleSymbols")]
    public string[] ParticleSymbols { get; set; } = [];

    /// <summary>The vacancy flag per particle index.</summary>
    [Key("particleVacancyFlags")]
    public bool[] ParticleVacancyFlags { get; set; } = [];

    /// <summary>The temperature in kelvin.</summary>
    [Key("temperatureK")]
    public double TemperatureK { get; set; }

    /// <summary>The electric-field modulus in volts per metre.</summary>
    [Key("electricFieldVm")]
    public double ElectricFieldVm { get; set; }

    /// <summary>The normalized Cartesian field direction.</summary>
    [Key("electricFieldDirection")]
    public double[] ElectricFieldDirection { get; set; } = [];

    /// <summary>The tracker counts.</summary>
    [Key("trackerCounts")]
    public McsTrackerCounts TrackerCounts { get; set; } = new();

    /// <summary>The total attempt count.</summary>
    [Key("cycleCount")]
    public ulong CycleCount { get; set; }

    /// <summary>The cumulative accepted state-advance count.</summary>
    [Key("mcsCount")]
    public ulong McsCount { get; set; }

    /// <summary>The target successful steps per mobile particle.</summary>
    [Key("targetMcsp")]
    public ulong TargetMcsp { get; set; }

    /// <summary>The simulated KMC time in seconds.</summary>
    [Key("simulatedTimeS")]
    public double SimulatedTimeS { get; set; }

    /// <summary>The cumulative wall time at this write; required in v1.</summary>
    [Key("wallTimeS")]
    public double? WallTimeS { get; set; }

    /// <summary><c>K_norm</c>.</summary>
    [Key("normalizationFactor")]
    public double NormalizationFactor { get; set; }

    /// <summary><c>K_fix</c>.</summary>
    [Key("fixedNormalizationFactor")]
    public double FixedNormalizationFactor { get; set; }

    /// <summary>The observed raw maximum jump probability.</summary>
    [Key("rawMaxJumpProbability")]
    public double RawMaxJumpProbability { get; set; }

    /// <summary>The pre-run target in accepted MCS.</summary>
    [Key("prerunGoal")]
    public ulong PrerunGoal { get; set; }

    /// <summary>The effective cumulative completion target.</summary>
    [Key("totalGoal")]
    public ulong TotalGoal { get; set; }

    /// <summary>The current total lattice energy in electronvolts.</summary>
    [Key("latticeEnergyEv")]
    public double LatticeEnergyEv { get; set; }

    /// <summary>The opaque solver state flags.</summary>
    [Key("flags")]
    public ulong Flags { get; set; }

    /// <summary>The RNG algorithm string.</summary>
    [Key("rngAlgorithm")]
    public string RngAlgorithm { get; set; } = string.Empty;

    /// <summary>The 64-byte <c>RngStateV1</c> blob.</summary>
    [Key("rngState")]
    public byte[] RngState { get; set; } = [];

    /// <summary>The abort reason wire string.</summary>
    [Key("abortReason")]
    public string AbortReason { get; set; } = string.Empty;

    /// <summary>The SHA-256 of the job seed (not the raw seed).</summary>
    [Key("seedHash")]
    public string SeedHash { get; set; } = string.Empty;

    /// <summary>The units map.</summary>
    [Key("units")]
    public McsUnits Units { get; set; } = new();

    /// <summary>Optional runner provenance.</summary>
    [Key("runner")]
    public McsRunner? Runner { get; set; }
}

/// <summary>
/// One per-particle counter entry of a <c>.mcs</c> document.
/// </summary>
[MessagePackObject]
public sealed class McsCycleCounter
{
    /// <summary>The particle index; it equals the array position.</summary>
    [Key("particleIndex")]
    public uint ParticleIndex { get; set; }

    /// <summary>Frequency-precheck skips.</summary>
    [Key("skip")]
    public ulong Skip { get; set; }

    /// <summary>Accepted state advances.</summary>
    [Key("success")]
    public ulong Success { get; set; }

    /// <summary>Statistically rejected attempts.</summary>
    [Key("rejected")]
    public ulong Rejected { get; set; }

    /// <summary>No-rule or blocked-site attempts.</summary>
    [Key("blocked")]
    public ulong Blocked { get; set; }

    /// <summary>S0-unstable outcomes.</summary>
    [Key("startUnstable")]
    public ulong StartUnstable { get; set; }

    /// <summary>S2-unstable outcomes.</summary>
    [Key("endUnstable")]
    public ulong EndUnstable { get; set; }
}

/// <summary>
/// One linear jump histogram of a <c>.mcs</c> document.
/// </summary>
[MessagePackObject]
public sealed class McsHistogram
{
    /// <summary>The inclusive lower edge in electronvolts.</summary>
    [Key("minEv")]
    public double MinEv { get; set; }

    /// <summary>The exclusive upper edge in electronvolts.</summary>
    [Key("maxEv")]
    public double MaxEv { get; set; }

    /// <summary>The bin counts.</summary>
    [Key("bins")]
    public ulong[] Bins { get; set; } = [];

    /// <summary>Values below <c>minEv</c>.</summary>
    [Key("underflow")]
    public ulong Underflow { get; set; }

    /// <summary>Values at or above <c>maxEv</c>.</summary>
    [Key("overflow")]
    public ulong Overflow { get; set; }
}

/// <summary>
/// The four histograms and accepted count of one global tracker in a <c>.mcs</c> document.
/// </summary>
[MessagePackObject]
public sealed class McsJumpStatistics
{
    /// <summary>The global tracker index.</summary>
    [Key("globalTrackerIndex")]
    public uint GlobalTrackerIndex { get; set; }

    /// <summary>The tracked particle index.</summary>
    [Key("particleIndex")]
    public uint ParticleIndex { get; set; }

    /// <summary>The dense compiled transition (collection) index.</summary>
    [Key("transitionIndex")]
    public uint TransitionIndex { get; set; }

    /// <summary>Accepted jumps for this tracker.</summary>
    [Key("acceptedCount")]
    public ulong AcceptedCount { get; set; }

    /// <summary>Raw <c>Σ E_i(S1)</c>.</summary>
    [Key("edge")]
    public McsHistogram Edge { get; set; } = new();

    /// <summary>Positive <c>ΔE_conf</c>.</summary>
    [Key("positiveConfiguration")]
    public McsHistogram PositiveConfiguration { get; set; } = new();

    /// <summary>Absolute negative <c>ΔE_conf</c>.</summary>
    [Key("negativeConfiguration")]
    public McsHistogram NegativeConfiguration { get; set; } = new();

    /// <summary>Total barrier including the field term.</summary>
    [Key("total")]
    public McsHistogram Total { get; set; } = new();
}

/// <summary>
/// One energy sample of a <c>.mcs</c> document.
/// </summary>
[MessagePackObject]
public sealed class McsEnergySample
{
    /// <summary>The MCS at which the sample was taken.</summary>
    [Key("mcs")]
    public ulong Mcs { get; set; }

    /// <summary>The lattice energy in electronvolts.</summary>
    [Key("latticeEnergyEv")]
    public double LatticeEnergyEv { get; set; }

    /// <summary>The mean accepted energy change in the window.</summary>
    [Key("acceptedDeltaEv")]
    public double AcceptedDeltaEv { get; set; }
}

/// <summary>
/// The complete version-1 MessagePack <c>.mcs</c> document.
/// </summary>
[MessagePackObject]
public sealed class McsDocument
{
    /// <summary>The format identifier.</summary>
    [Key("format")]
    public string Format { get; set; } = string.Empty;

    /// <summary>The format version.</summary>
    [Key("formatVersion")]
    public uint FormatVersion { get; set; }

    /// <summary>The metadata block.</summary>
    [Key("metadata")]
    public McsMetadata Metadata { get; set; } = new();

    /// <summary>The particle index per linearized environment.</summary>
    [Key("lattice")]
    public byte[] Lattice { get; set; } = [];

    /// <summary>One counter entry per particle.</summary>
    [Key("counters")]
    public List<McsCycleCounter> Counters { get; set; } = [];

    /// <summary>The global tracker values (KMC only).</summary>
    [Key("globalTrackers")]
    public List<McsVector3>? GlobalTrackers { get; set; }

    /// <summary>The mobile tracker values (KMC only).</summary>
    [Key("mobileTrackers")]
    public List<McsVector3>? MobileTrackers { get; set; }

    /// <summary>The static tracker values (KMC only).</summary>
    [Key("staticTrackers")]
    public List<McsVector3>? StaticTrackers { get; set; }

    /// <summary>The live mobile id-to-environment mapping (KMC only).</summary>
    [Key("mobileMapping")]
    public List<uint>? MobileMapping { get; set; }

    /// <summary>The per-global-tracker jump statistics (KMC only).</summary>
    [Key("jumpStatistics")]
    public List<McsJumpStatistics>? JumpStatistics { get; set; }

    /// <summary>The energy samples.</summary>
    [Key("energySamples")]
    public List<McsEnergySample>? EnergySamples { get; set; }

    /// <summary>Optional diagnostic positions of mobile particles.</summary>
    [Key("particlePositions")]
    public List<uint>? ParticlePositions { get; set; }
}
