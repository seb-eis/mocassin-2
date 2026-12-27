// SPDX-License-Identifier: MIT

using Mocassin.Core.Model;
using Mocassin.Core.Units;
using System.Collections.Immutable;
using Mocassin.Compilation.Compiler;
using Mocassin.Contracts.Parameterization;
using Mocassin.Core.Diagnostics;

namespace Mocassin.Packages.Parameterization;

/// <summary>
/// Controls an apply operation, its completeness diagnostics, and its resource bounds.
/// </summary>
/// <remarks>
/// The defaults match the Step 09 design: completeness warnings are enabled, the plausible frequency band is
/// <c>1e-3..1e18 Hz</c>, and the dense applied values may use at most 2 GiB. The implicit default template
/// suppresses completeness warnings regardless of <see cref="EmitCompletenessWarnings"/> because there is no
/// authored template to warn about.
/// </remarks>
public sealed record ParameterizationOptions
{
    /// <summary>
    /// Gets a value indicating whether completeness warnings are emitted for an explicit template.
    /// </summary>
    public bool EmitCompletenessWarnings { get; init; } = true;

    /// <summary>
    /// Gets the quality thresholds used by completeness and plausibility checks.
    /// </summary>
    public ParameterizationQualityOptions Quality { get; init; } = new();

    /// <summary>
    /// Gets the maximum size in bytes of the dense applied-value arrays.
    /// </summary>
    /// <remarks>
    /// The default is the hard <see cref="ParameterizationLimits.MaxAppliedValueBytes"/> bound. Callers may
    /// lower it, for example to keep a batch build small.
    /// </remarks>
    public long MaxAppliedValueBytes { get; init; } = ParameterizationLimits.MaxAppliedValueBytes;

    /// <summary>
    /// Gets the default options.
    /// </summary>
    public static ParameterizationOptions Default { get; } = new();
}

/// <summary>
/// Defines the plausibility and uniformity thresholds used by parameterization quality diagnostics.
/// </summary>
public sealed record ParameterizationQualityOptions
{
    /// <summary>
    /// Gets the smallest plausibly entered attempt frequency.
    /// </summary>
    public FrequencyHz MinimumPlausibleFrequency { get; init; } = new(1e-3);

    /// <summary>
    /// Gets the largest plausibly entered attempt frequency.
    /// </summary>
    public FrequencyHz MaximumPlausibleFrequency { get; init; } = new(1e18);

    /// <summary>
    /// Gets the minimum number of explicit pair or group values before the identical-value share is checked.
    /// </summary>
    public int IdenticalValueMinimumCount { get; init; } = 20;

    /// <summary>
    /// Gets the identical-value share, in <c>0..1</c>, that is treated as suspiciously uniform.
    /// </summary>
    public double IdenticalValueShareThreshold { get; init; } = 0.90;

    /// <summary>
    /// Gets the default quality options.
    /// </summary>
    public static ParameterizationQualityOptions Default { get; } = new();
}

/// <summary>
/// The build-time composition of a compiled model, its dense applied values, and its parameterization signature.
/// </summary>
/// <param name="CompiledModel">The Step 08 compiled geometry and rules.</param>
/// <param name="Values">The dense, quantized applied values.</param>
/// <param name="Signature">The Step 09 parameterization signature.</param>
/// <remarks>
/// This record is consumed by Step 10 and mapped to the <c>.msl</c> payload by Step 11. It is not the persisted
/// package DTO. <see cref="Mocassin.Compilation.Compiler.CompiledModel"/> remains the only compiled
/// geometry/rules/encoding truth; the values are meaningless outside that model.
/// </remarks>
public sealed record ParameterizedModel(
    CompiledModel CompiledModel,
    ParameterizationValues Values,
    string Signature)
{
    /// <summary>
    /// Gets the Step 08 compiled-model signature the parameterization targets.
    /// </summary>
    public string ModelSignature => CompiledModel.ModelSignature;
}

/// <summary>
/// The outcome of applying a parameterization template to a compiled model.
/// </summary>
/// <param name="Model">
/// The parameterized model, or <see langword="null"/> when the apply failed. A signature mismatch and every
/// error condition produce <see langword="null"/>; warnings still produce a model.
/// </param>
/// <param name="Diagnostics">The apply diagnostics in stable severity-first order.</param>
/// <param name="Summary">The completeness and effective-value summary for the supplied template and model.</param>
/// <param name="Diff">
/// The comparison against the current compiled model when a model-signature mismatch produced <c>PRM001</c>;
/// otherwise <see langword="null"/>.
/// </param>
/// <remarks>
/// Warnings do not fail an apply. Errors do, and the result carries no partially applied dense tables. The
/// summary is always present so a caller can report what would have been applied.
/// </remarks>
public sealed record ParameterizationResult(
    ParameterizedModel? Model,
    ImmutableArray<Diagnostic> Diagnostics,
    ParameterizationSummary Summary,
    ParameterizationDiff? Diff)
{
    /// <summary>
    /// Gets a value indicating whether the apply produced a model and no error diagnostics.
    /// </summary>
    public bool IsSuccess =>
        Model is not null &&
        !Diagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
}
