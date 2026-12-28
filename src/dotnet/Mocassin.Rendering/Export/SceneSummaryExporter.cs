// SPDX-License-Identifier: MIT

#pragma warning disable CS1591 // Public rendering contracts are documented in the design and XML summaries.

using System.Text.Json;

namespace Mocassin.Rendering.Export;

/// <summary>
/// Serializes deterministic viewer scene summaries.
/// </summary>
public static class SceneSummaryExporter
{
    private static readonly JsonSerializerOptions options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    /// <summary>
    /// Serializes a scene summary in deterministic JSON form.
    /// </summary>
    /// <param name="summary">The summary.</param>
    /// <returns>The JSON document.</returns>
    public static string ToJson(SceneSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        return JsonSerializer.Serialize(summary, options);
    }
}
