// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text;

namespace Mocassin.App.ViewModels.Editors.Build.Execution;

/// <summary>
/// Formats the bounded build log for export.
/// </summary>
internal static class BuildLogFormatter
{
    /// <summary>
    /// Formats build metadata and retained log lines into a UTF-8 export text.
    /// </summary>
    /// <param name="projectName">The project name.</param>
    /// <param name="projectPath">The project path.</param>
    /// <param name="templateName">The selected build-template name, or null.</param>
    /// <param name="targetPath">The resolved target path, or null.</param>
    /// <param name="startedUtc">The UTC run start time.</param>
    /// <param name="entries">The retained entries.</param>
    /// <param name="trimmed">Whether older entries were trimmed.</param>
    /// <returns>The log export text.</returns>
    public static string Format(
        string projectName,
        string projectPath,
        string? templateName,
        string? targetPath,
        DateTimeOffset startedUtc,
        IEnumerable<BuildLogEntryViewModel> entries,
        bool trimmed)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var builder = new StringBuilder();
        builder.Append("MOCASSIN build log").Append('\n');
        builder.Append("Project: ").Append(projectName).Append('\n');
        builder.Append("Project path: ").Append(projectPath).Append('\n');
        builder.Append("Build template: ").Append(templateName ?? "project defaults").Append('\n');
        builder.Append("Target: ").Append(targetPath ?? "(unresolved)").Append('\n');
        builder.Append("Started (UTC): ").Append(
            startedUtc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture)).Append('\n');
        builder.Append("Retained entries: ").Append(entries.Count().ToString(CultureInfo.InvariantCulture));
        if (trimmed)
        {
            builder.Append(" (older entries trimmed; the log is bounded to the latest 5000 entries)");
        }

        builder.Append('\n').Append('\n');
        foreach (var entry in entries)
        {
            builder.Append(entry.TimestampUtc.ToUniversalTime().ToString(
                    "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'",
                    CultureInfo.InvariantCulture))
                .Append(' ')
                .Append(entry.Level.ToUpperInvariant())
                .Append(' ')
                .Append(entry.Text)
                .Append('\n');
        }

        return builder.ToString();
    }
}
