// SPDX-License-Identifier: MIT

using System.Text.Json.Serialization;
using Mocassin.Core.Project;

namespace Mocassin.App.ViewModels.Settings.Build;

/// <summary>
/// One terminal build attempt stored in the app-local build history.
/// </summary>
internal sealed record BuildHistoryEntry
{
    /// <summary>
    /// Gets the UTC time the build attempt terminated.
    /// </summary>
    [JsonConverter(typeof(UtcDateTimeOffsetJsonConverter))]
    public DateTimeOffset CompletedUtc { get; init; }

    /// <summary>
    /// Gets the terminal build outcome.
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter<BuildHistoryOutcome>))]
    public BuildHistoryOutcome Outcome { get; init; }

    /// <summary>
    /// Gets the published package path, the known target path, or <see langword="null"/>.
    /// </summary>
    public string? PackagePath { get; init; }

    /// <summary>
    /// Gets the build-template identity snapshot, or <see langword="null"/>.
    /// </summary>
    public Guid? BuildTemplateId { get; init; }

    /// <summary>
    /// Gets the build-template name snapshot, or <see langword="null"/>.
    /// </summary>
    public string? BuildTemplateName { get; init; }

    /// <summary>
    /// Gets the job count, or <see langword="null"/> when unknown.
    /// </summary>
    public int? JobCount { get; init; }

    /// <summary>
    /// Gets the package byte size, or <see langword="null"/> when unknown.
    /// </summary>
    public long? SizeBytes { get; init; }

    /// <summary>
    /// Gets the build duration in milliseconds, or <see langword="null"/> when unknown.
    /// </summary>
    public long? DurationMs { get; init; }

    /// <summary>
    /// Gets the post-publication verification status.
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter<BuildHistoryVerification>))]
    public BuildHistoryVerification Verification { get; init; } = BuildHistoryVerification.Skipped;
}
