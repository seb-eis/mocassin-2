// SPDX-License-Identifier: MIT

using Mocassin.Rendering.Backend.Sessions;

namespace Mocassin.Rendering.Backend;

/// <summary>
/// Stateless backend probing and selection policy shared by host sessions and tests.
/// </summary>
public static class RenderBackendPolicy
{
    /// <summary>
    /// Probes every registered factory in request order and returns the candidate list.
    /// </summary>
    /// <param name="request">The selection request containing platform, factories, and environment.</param>
    /// <returns>One candidate per registered factory with its probe result.</returns>
    public static IReadOnlyList<RenderBackendCandidate> Probe(RenderBackendSelectionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.Factories.Select(factory => new RenderBackendCandidate(factory.BackendId, factory.Kind, factory.Priority, factory.Probe(request.Environment))).ToList();
    }

    /// <summary>
    /// Selects the highest-priority available backend, classifying software on macOS/headless as the platform
    /// default and software elsewhere as a fallback.
    /// </summary>
    /// <param name="request">The selection request containing platform, factories, and environment.</param>
    /// <param name="candidates">Optional pre-computed probe candidates; otherwise probed from the request.</param>
    /// <returns>The selected factory, backend metadata, and user-facing status and help text.</returns>
    /// <exception cref="InvalidOperationException">
    /// No registered factory reported an available backend, which indicates the mandatory software fallback is
    /// missing.
    /// </exception>
    public static RenderBackendSelection Select(RenderBackendSelectionRequest request, IReadOnlyList<RenderBackendCandidate>? candidates = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        var list = candidates ?? Probe(request);
        var available = list.Where(candidate => candidate.Probe.IsAvailable).OrderByDescending(candidate => candidate.Priority).ToList();
        if (available.Count == 0)
        {
            throw new InvalidOperationException("No render backend factory is available; register a software fallback factory.");
        }

        var chosen = available[0];
        var factory = request.Factories.First(candidate => string.Equals(candidate.BackendId, chosen.BackendId, StringComparison.Ordinal));
        var isPlatformDefault = chosen.Kind == RenderBackendKind.Software2D &&
            request.Platform is RenderSurfacePlatform.MacOS or RenderSurfacePlatform.Headless;
        var isFallback = chosen.Kind == RenderBackendKind.Software2D && !isPlatformDefault;
        var reason = chosen.Probe.IsAvailable ? chosen.Probe.ReasonCode : "unavailable";
        var status = isPlatformDefault ? "2D projection (software renderer)" : isFallback ? "2D projection (software fallback)" : chosen.BackendId;
        var help = isPlatformDefault
            ? request.Platform == RenderSurfacePlatform.MacOS
                ? "macOS uses the built-in 2D projection renderer; a native Metal renderer is deferred."
                : "The deterministic software 2D projection renderer is active."
            : isFallback ? "The 3D renderer is unavailable; the viewer is using the 2D projection fallback." : "Hardware-accelerated 3D renderer.";
        return new RenderBackendSelection(factory, chosen.BackendId, chosen.Kind, reason, status, help, isFallback, isPlatformDefault);
    }
}
