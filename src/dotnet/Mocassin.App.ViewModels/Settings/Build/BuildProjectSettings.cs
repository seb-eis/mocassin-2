// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Mocassin.Core.Project;

namespace Mocassin.App.ViewModels.Settings.Build;

/// <summary>
/// One project's app-local build preference and bounded history.
/// </summary>
internal sealed record BuildProjectSettings
{
    /// <summary>
    /// Gets the project identity that keys this entry.
    /// </summary>
    public Guid ProjectId { get; init; }

    /// <summary>
    /// Gets the last known project path for display only; it is not identity.
    /// </summary>
    public string? ProjectPath { get; init; }

    /// <summary>
    /// Gets the UTC time this entry was last updated.
    /// </summary>
    [JsonConverter(typeof(UtcDateTimeOffsetJsonConverter))]
    public DateTimeOffset LastUsedUtc { get; init; }

    /// <summary>
    /// Gets the optional app-local default build-template identifier.
    /// </summary>
    public Guid? DefaultBuildTemplateId { get; init; }

    /// <summary>
    /// Gets the bounded newest-first build history.
    /// </summary>
    public ImmutableArray<BuildHistoryEntry> History { get; init; } = [];
}
