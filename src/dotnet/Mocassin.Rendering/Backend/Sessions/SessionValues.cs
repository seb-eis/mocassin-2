// SPDX-License-Identifier: MIT

#pragma warning disable CS1591 // Public rendering contracts are documented in the design and XML summaries.
namespace Mocassin.Rendering.Backend.Sessions;
/// <summary>RenderWindowId.</summary>
public readonly record struct RenderWindowId(Guid Value);
/// <summary>RenderWindowDescriptor.</summary>
public sealed record RenderWindowDescriptor(RenderWindowId WindowId, RenderSurfacePlatform Platform);
/// <summary>RenderEnvironment.</summary>
public sealed record RenderEnvironment(RenderSurfacePlatform Platform, IReadOnlyDictionary<string, string>? Metadata = null);
/// <summary>RenderBackendProbe.</summary>
public sealed record RenderBackendProbe(bool IsAvailable, string ReasonCode, string? Detail);
/// <summary>RenderBackendSelectionRequest.</summary>
public sealed record RenderBackendSelectionRequest(RenderSurfacePlatform Platform,
    IReadOnlyList<IRenderBackendFactory> Factories, RenderEnvironment Environment);
/// <summary>RenderBackendCandidate.</summary>
public sealed record RenderBackendCandidate(string BackendId, RenderBackendKind Kind, int Priority, RenderBackendProbe Probe);
/// <summary>RenderBackendSelection.</summary>
public sealed record RenderBackendSelection(IRenderBackendFactory Factory, string BackendId, RenderBackendKind Kind,
    string ReasonCode, string StatusText, string HelpText, bool IsFallback, bool IsPlatformDefault);
/// <summary>RenderLeaseResult.</summary>
public sealed record RenderLeaseResult(bool IsSuccess, IRenderBackendLease? Lease, string? ReasonCode, string? Message);
