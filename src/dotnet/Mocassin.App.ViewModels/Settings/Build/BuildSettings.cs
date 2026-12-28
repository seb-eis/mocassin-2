// SPDX-License-Identifier: MIT

using System.Collections.Immutable;

namespace Mocassin.App.ViewModels.Settings.Build;

/// <summary>
/// The additive app-local <c>build</c> block: per-project default build template and build history.
/// </summary>
internal sealed record BuildSettings
{
    /// <summary>
    /// Gets the tracked project entries in canonical ascending project-id order.
    /// </summary>
    public ImmutableArray<BuildProjectSettings> Projects { get; init; } = [];

    /// <summary>
    /// Gets the empty build block.
    /// </summary>
    public static BuildSettings Default { get; } = new();
}
