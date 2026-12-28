// SPDX-License-Identifier: MIT

namespace Mocassin.Rendering.Backend.Sessions;

/// <summary>
/// Strongly typed identifier for one render window session.
/// </summary>
/// <param name="Value">The underlying global unique identifier.</param>
public readonly record struct RenderWindowId(Guid Value);

/// <summary>
/// Descriptor used to create or look up one render-window session.
/// </summary>
/// <param name="WindowId">The stable render-window identifier.</param>
/// <param name="Platform">The host platform for the window.</param>
public sealed record RenderWindowDescriptor(RenderWindowId WindowId, RenderSurfacePlatform Platform);

/// <summary>
/// Host environment supplied to backend probes.
/// </summary>
/// <param name="Platform">The host platform being probed.</param>
/// <param name="Metadata">Optional implementation-specific probe metadata.</param>
public sealed record RenderEnvironment(RenderSurfacePlatform Platform, IReadOnlyDictionary<string, string>? Metadata = null);

/// <summary>
/// Result of probing whether a backend factory can run in one environment.
/// </summary>
/// <param name="IsAvailable">Whether the backend can be selected.</param>
/// <param name="ReasonCode">A stable reason code for availability or unavailability.</param>
/// <param name="Detail">An optional human-readable explanation, typically used in diagnostics.</param>
public sealed record RenderBackendProbe(bool IsAvailable, string ReasonCode, string? Detail);

/// <summary>
/// Input to backend probing and selection for one window environment.
/// </summary>
/// <param name="Platform">The host platform.</param>
/// <param name="Factories">The registered backend factories in caller order.</param>
/// <param name="Environment">The environment supplied to each factory probe.</param>
public sealed record RenderBackendSelectionRequest(RenderSurfacePlatform Platform,
    IReadOnlyList<IRenderBackendFactory> Factories, RenderEnvironment Environment);

/// <summary>
/// One probed backend candidate in a selection pass.
/// </summary>
/// <param name="BackendId">The candidate backend identifier.</param>
/// <param name="Kind">The candidate backend kind.</param>
/// <param name="Priority">The selection priority; higher values win.</param>
/// <param name="Probe">The probe result for the candidate.</param>
public sealed record RenderBackendCandidate(string BackendId, RenderBackendKind Kind, int Priority, RenderBackendProbe Probe);

/// <summary>
/// Resolved backend selection for one window, including status and accessibility text.
/// </summary>
/// <param name="Factory">The selected backend factory.</param>
/// <param name="BackendId">The selected backend identifier.</param>
/// <param name="Kind">The selected backend kind.</param>
/// <param name="ReasonCode">The availability or fallback reason code.</param>
/// <param name="StatusText">The short renderer label shown in chrome and overlays.</param>
/// <param name="HelpText">The explanatory help text for the renderer mode.</param>
/// <param name="IsFallback">Whether a GPU-capable platform fell back to software rendering.</param>
/// <param name="IsPlatformDefault">Whether software rendering is the normal mode on the platform (macOS/headless).</param>
public sealed record RenderBackendSelection(IRenderBackendFactory Factory, string BackendId, RenderBackendKind Kind,
    string ReasonCode, string StatusText, string HelpText, bool IsFallback, bool IsPlatformDefault);

/// <summary>
/// Result of attempting to acquire one backend lease from a window session.
/// </summary>
/// <param name="IsSuccess">Whether the lease was acquired.</param>
/// <param name="Lease">The acquired lease on success; otherwise <see langword="null"/>.</param>
/// <param name="ReasonCode">A stable failure reason code on failure.</param>
/// <param name="Message">A human-readable failure explanation on failure.</param>
public sealed record RenderLeaseResult(bool IsSuccess, IRenderBackendLease? Lease, string? ReasonCode, string? Message);
