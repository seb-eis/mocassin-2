// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Diagnostics;
using Mocassin.Packages.Visualization;
using RenderScene = Mocassin.Rendering.Scenes.Scene;

namespace Mocassin.App.ViewModels.Viewer.Scene;

/// <summary>
/// The built immutable render scene plus deterministic metadata and accessible summary.
/// </summary>
/// <param name="Scene">The render scene, or null when no geometry was available.</param>
/// <param name="Statistics">Deterministic counts and memory estimate.</param>
/// <param name="Diagnostics">Build diagnostics in stable order.</param>
/// <param name="Warnings">Non-gating warnings and fallback explanations.</param>
/// <param name="SummaryText">The accessible textual scene summary.</param>
/// <param name="Lattice">The occupancy lattice echoed by the build, including the materialized default building-block snapshot on fallback, if any.</param>
/// <param name="Energy">Applied parameterization values, if any.</param>
/// <param name="UsesDefaultOccupancy">Whether a requested occupancy failed and default occupancy was substituted.</param>
/// <param name="CacheKey">The deterministic cache key.</param>
/// <param name="ModelHash">The compiled model hash, when available.</param>
/// <param name="ModelSignature">The compiled model signature, when available.</param>
internal sealed record ViewerSceneResult(
    RenderScene? Scene,
    ViewerSceneStatistics Statistics,
    ImmutableArray<Diagnostic> Diagnostics,
    ImmutableArray<string> Warnings,
    string SummaryText,
    ViewerLatticeSnapshot? Lattice,
    ViewerEnergySnapshot? Energy,
    bool UsesDefaultOccupancy,
    string CacheKey = "",
    string? ModelHash = null,
    string? ModelSignature = null)
{
    /// <summary>
    /// Creates an empty scene result with a diagnostic message.
    /// </summary>
    /// <param name="message">The explanation.</param>
    /// <param name="diagnostics">The diagnostics.</param>
    /// <param name="warnings">Optional warning lines to retain.</param>
    /// <returns>The empty result.</returns>
    public static ViewerSceneResult Empty(
        string message,
        ImmutableArray<Diagnostic> diagnostics = default,
        IEnumerable<string>? warnings = null) =>
        new(
            null,
            new ViewerSceneStatistics(0, 0, 0, 0, 0, 0, 0, 0),
            diagnostics.IsDefault ? [] : diagnostics,
            warnings is null ? [message] : [.. warnings.Append(message).Distinct(StringComparer.Ordinal)],
            message,
            null,
            null,
            false);
}
