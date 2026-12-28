// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Diagnostics;

namespace Mocassin.Contracts.Results;

/// <summary>
/// Stable diagnostic codes emitted by the results store, state reader, collector, and evaluation layer.
/// </summary>
public static class ResultsDiagnosticCodes
{
    /// <summary>A <c>.mcs</c> document is malformed, truncated, unsupported, or above its size cap.</summary>
    public const string StateDecode = "RES001";

    /// <summary>A <c>.mcs</c> document failed semantic validation.</summary>
    public const string StateValidation = "RES002";

    /// <summary>A state disagrees with its job, model, lattice, or phase binding.</summary>
    public const string BindingMismatch = "RES003";

    /// <summary>A state hash is missing or does not match its exact bytes.</summary>
    public const string StateHash = "RES004";

    /// <summary>A results store is malformed, unsupported, or has an immutable-journal sidecar.</summary>
    public const string ResultsStoreSchema = "RES005";

    /// <summary>A results store belongs to a different package or format version.</summary>
    public const string ResultsPackageBinding = "RES006";

    /// <summary>Another collector holds the exclusive results lock.</summary>
    public const string ResultsLock = "RES007";

    /// <summary>A job folder, solver summary, or hard-crash synthesis input is invalid.</summary>
    public const string JobFolder = "RES008";

    /// <summary>An external state path is invalid, escapes the results directory, or has a bad hash.</summary>
    public const string ExternalState = "RES009";

    /// <summary>A selected job has no result row, or a query requires a state that is absent.</summary>
    public const string MissingResult = "RES010";

    /// <summary>An evaluation result exceeds its configured entry limit.</summary>
    public const string EvaluationLimit = "RES011";

    /// <summary>An MMCFE database or normalization input is missing, invalid, or incomplete.</summary>
    public const string MmcfeData = "RES012";
}

/// <summary>
/// Registers the results/evaluation diagnostic descriptors.
/// </summary>
public static class ResultsDiagnosticDescriptors
{
    /// <summary>Gets the registered descriptors sorted by ordinal code.</summary>
    public static ImmutableArray<DiagnosticDescriptor> All { get; } =
    [
        new(
            ResultsDiagnosticCodes.StateDecode,
            DiagnosticSeverity.Error,
            "Step 20 — state reader",
            "The state document is not a valid supported .mcs file",
            "Use a state written by a compatible mocassin-sim release and verify the file is complete.",
            "#res001"),
        new(
            ResultsDiagnosticCodes.StateValidation,
            DiagnosticSeverity.Error,
            "Step 20 — state reader",
            "The state document is semantically invalid",
            "Re-run the job; the state metadata, lattice, trackers, histograms, or RNG state are inconsistent.",
            "#res002"),
        new(
            ResultsDiagnosticCodes.BindingMismatch,
            DiagnosticSeverity.Error,
            "Step 20 — state reader",
            "The state does not belong to the selected job/model/lattice",
            "Collect the state against the matching immutable package and do not mix states across packages.",
            "#res003"),
        new(
            ResultsDiagnosticCodes.StateHash,
            DiagnosticSeverity.Error,
            "Step 20 — state reader",
            "The state bytes do not match the recorded SHA-256",
            "Re-collect the job; the state file or stored blob is corrupt or changed.",
            "#res004"),
        new(
            ResultsDiagnosticCodes.ResultsStoreSchema,
            DiagnosticSeverity.Error,
            "Step 20 — results store",
            "The results store is missing required schema or is unsupported",
            "Remove a corrupt store or rebuild it with a compatible mocassin release.",
            "#res005"),
        new(
            ResultsDiagnosticCodes.ResultsPackageBinding,
            DiagnosticSeverity.Error,
            "Step 20 — results store",
            "The results store belongs to a different package",
            "Select the .msr collected for this exact .msl bytes, or collect a new store.",
            "#res006"),
        new(
            ResultsDiagnosticCodes.ResultsLock,
            DiagnosticSeverity.Error,
            "Step 20 — collection",
            "Another collector holds the results lock",
            "Wait for the other collector to finish and retry.",
            "#res007"),
        new(
            ResultsDiagnosticCodes.JobFolder,
            DiagnosticSeverity.Error,
            "Step 20 — collection",
            "The job folder or solver summary is invalid",
            "Inspect solver.json and the shard files; use the ADR 0019 sharded output layout.",
            "#res008"),
        new(
            ResultsDiagnosticCodes.ExternalState,
            DiagnosticSeverity.Error,
            "Step 20 — results store",
            "The external state reference is invalid",
            "Keep external state files inside the .msr directory and preserve their exact bytes.",
            "#res009"),
        new(
            ResultsDiagnosticCodes.MissingResult,
            DiagnosticSeverity.Error,
            "Step 20 — evaluation",
            "The selected job has no usable result or state",
            "Collect the job result first and use a query compatible with the available state.",
            "#res010"),
        new(
            ResultsDiagnosticCodes.EvaluationLimit,
            DiagnosticSeverity.Error,
            "Step 20 — evaluation",
            "The evaluation result exceeds the configured entry limit",
            "Narrow the job/coordination selection or raise the library option deliberately.",
            "#res011"),
        new(
            ResultsDiagnosticCodes.MmcfeData,
            DiagnosticSeverity.Error,
            "Step 20 — evaluation",
            "The MMCFE database is missing, invalid, incomplete, or cannot be normalized",
            "Run the built-in mmcfe extension to completion and verify the shard database.",
            "#res012"),
    ];
}
