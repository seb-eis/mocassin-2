// SPDX-License-Identifier: MIT

namespace Mocassin.App.ViewModels.Editors.Energy.Clusters;

/// <summary>
/// Lightweight summary state for the embedded cluster preview. The numeric table remains authoritative.
/// </summary>
/// <param name="SummaryText">The accessible summary text.</param>
/// <param name="HasData">Whether geometry is available.</param>
internal sealed record ClusterPreviewSummary(string SummaryText, bool HasData)
{
    /// <summary>Gets the empty summary.</summary>
    public static ClusterPreviewSummary Empty { get; } = new("No cluster geometry to preview.", false);
}
