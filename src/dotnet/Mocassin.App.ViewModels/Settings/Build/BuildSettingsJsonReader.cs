// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;

namespace Mocassin.App.ViewModels.Settings.Build;

/// <summary>
/// Tolerant reader for the additive app-local <c>build</c> settings block.
/// </summary>
internal static class BuildSettingsJsonReader
{
    /// <summary>
    /// Reads the optional <c>build</c> block from the settings root.
    /// </summary>
    /// <param name="root">The settings root object.</param>
    /// <param name="warnings">The warning collector.</param>
    /// <returns>The normalized read block.</returns>
    public static BuildSettings Read(JsonElement root, List<string> warnings)
    {
        if (!root.TryGetProperty("build", out var buildElement))
        {
            return BuildSettings.Default;
        }

        if (buildElement.ValueKind != JsonValueKind.Object)
        {
            warnings.Add("build was not an object; it was cleared.");
            return BuildSettings.Default;
        }

        if (!buildElement.TryGetProperty("projects", out var projectsElement))
        {
            return BuildSettings.Default;
        }

        if (projectsElement.ValueKind != JsonValueKind.Array)
        {
            warnings.Add("build.projects was not an array; it was cleared.");
            return BuildSettings.Default;
        }

        var projects = new List<BuildProjectSettings>();
        var seen = new HashSet<Guid>();
        foreach (var item in projectsElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                warnings.Add("A build.projects entry was not an object and was dropped.");
                continue;
            }

            if (!item.TryGetProperty("projectId", out var idElement)
                || idElement.ValueKind != JsonValueKind.String
                || !Guid.TryParse(idElement.GetString(), out var projectId)
                || projectId == Guid.Empty)
            {
                warnings.Add("A build.projects entry was dropped because its projectId is missing or invalid.");
                continue;
            }

            if (!seen.Add(projectId))
            {
                warnings.Add($"The duplicate build project entry '{projectId:D}' was dropped.");
                continue;
            }

            var history = ReadBuildHistory(item, warnings);
            DateTimeOffset lastUsed;
            if (item.TryGetProperty("lastUsedUtc", out var lastUsedElement)
                && lastUsedElement.ValueKind == JsonValueKind.String
                && DateTimeOffset.TryParse(
                    lastUsedElement.GetString(),
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out var parsedLastUsed))
            {
                lastUsed = parsedLastUsed.ToUniversalTime();
            }
            else
            {
                warnings.Add("build.projects.lastUsedUtc was missing or invalid; the newest history time or the minimum time was used.");
                lastUsed = history.Length > 0
                    ? history[0].CompletedUtc
                    : DateTimeOffset.MinValue;
            }

            var projectPath = ReadNullableBuildString(item, "projectPath", "build.projects.projectPath", warnings, emptyNormalizesNull: true);
            Guid? defaultTemplateId = null;
            if (item.TryGetProperty("defaultBuildTemplateId", out var defaultElement)
                && defaultElement.ValueKind != JsonValueKind.Null)
            {
                if (defaultElement.ValueKind == JsonValueKind.String
                    && Guid.TryParse(defaultElement.GetString(), out var parsedDefault)
                    && parsedDefault != Guid.Empty)
                {
                    defaultTemplateId = parsedDefault;
                }
                else
                {
                    warnings.Add("build.projects.defaultBuildTemplateId was invalid; it was cleared.");
                }
            }

            projects.Add(new BuildProjectSettings
            {
                ProjectId = projectId,
                ProjectPath = projectPath,
                LastUsedUtc = lastUsed,
                DefaultBuildTemplateId = defaultTemplateId,
                History = history,
            });
        }

        if (projects.Count > SettingsDefaults.MaxBuildProjects)
        {
            var keep = projects
                .Select((project, index) => (project, index))
                .OrderByDescending(static entry => entry.project.LastUsedUtc)
                .ThenBy(static entry => entry.index)
                .Take(SettingsDefaults.MaxBuildProjects)
                .Select(static entry => entry.project)
                .ToList();
            projects = keep;
            warnings.Add($"build.projects was capped at {SettingsDefaults.MaxBuildProjects} entries.");
        }

        var canonical = projects
            .OrderBy(static project => project.ProjectId.ToString("D"), StringComparer.Ordinal)
            .ToImmutableArray();
        return new BuildSettings { Projects = canonical };
    }

    private static ImmutableArray<BuildHistoryEntry> ReadBuildHistory(
        JsonElement project,
        List<string> warnings)
    {
        if (!project.TryGetProperty("history", out var historyElement)
            || historyElement.ValueKind == JsonValueKind.Null)
        {
            return [];
        }

        if (historyElement.ValueKind != JsonValueKind.Array)
        {
            warnings.Add("build.projects.history was not an array; it was cleared.");
            return [];
        }

        var entries = new List<BuildHistoryEntry>();
        foreach (var item in historyElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                warnings.Add("A build history entry was not an object and was dropped.");
                continue;
            }

            if (!item.TryGetProperty("completedUtc", out var completedElement)
                || completedElement.ValueKind != JsonValueKind.String
                || !DateTimeOffset.TryParse(
                    completedElement.GetString(),
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out var completedUtc))
            {
                warnings.Add("A build history entry was dropped because completedUtc is missing or invalid.");
                continue;
            }

            if (!TryReadBuildHistoryOutcome(item, out var outcome))
            {
                warnings.Add("A build history entry was dropped because its outcome is missing or unknown.");
                continue;
            }

            var packagePath = ReadNullableBuildString(item, "packagePath", "build history packagePath", warnings, emptyNormalizesNull: true);
            Guid? templateId = null;
            if (item.TryGetProperty("buildTemplateId", out var templateElement)
                && templateElement.ValueKind != JsonValueKind.Null)
            {
                if (templateElement.ValueKind == JsonValueKind.String
                    && Guid.TryParse(templateElement.GetString(), out var parsedTemplate)
                    && parsedTemplate != Guid.Empty)
                {
                    templateId = parsedTemplate;
                }
                else
                {
                    warnings.Add("A build history buildTemplateId was invalid; it was cleared.");
                }
            }

            var templateName = ReadNullableBuildString(item, "buildTemplateName", "build history buildTemplateName", warnings, emptyNormalizesNull: false);
            var jobCount = ReadNullableHistoryInt(item, "jobCount", warnings);
            var sizeBytes = ReadNullableHistoryLong(item, "sizeBytes", warnings);
            var durationMs = ReadNullableHistoryLong(item, "durationMs", warnings);
            var verification = ReadBuildHistoryVerification(item, warnings);
            entries.Add(new BuildHistoryEntry
            {
                CompletedUtc = completedUtc.ToUniversalTime(),
                Outcome = outcome,
                PackagePath = packagePath,
                BuildTemplateId = templateId,
                BuildTemplateName = templateName,
                JobCount = jobCount,
                SizeBytes = sizeBytes,
                DurationMs = durationMs,
                Verification = verification,
            });
        }

        var ordered = entries
            .Select((entry, index) => (entry, index))
            .OrderByDescending(static entry => entry.entry.CompletedUtc)
            .ThenBy(static entry => entry.index)
            .Select(static entry => entry.entry)
            .ToList();
        if (ordered.Count > SettingsDefaults.MaxBuildHistoryEntries)
        {
            ordered = ordered.Take(SettingsDefaults.MaxBuildHistoryEntries).ToList();
            warnings.Add($"A build history list was capped at {SettingsDefaults.MaxBuildHistoryEntries} entries.");
        }

        return [.. ordered];
    }

    private static bool TryReadBuildHistoryOutcome(JsonElement item, out BuildHistoryOutcome outcome)
    {
        outcome = default;
        if (!item.TryGetProperty("outcome", out var element) || element.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        switch (element.GetString())
        {
            case "succeeded":
                outcome = BuildHistoryOutcome.Succeeded;
                return true;
            case "failed":
                outcome = BuildHistoryOutcome.Failed;
                return true;
            case "cancelled":
                outcome = BuildHistoryOutcome.Cancelled;
                return true;
            case "verificationFailed":
                outcome = BuildHistoryOutcome.VerificationFailed;
                return true;
            default:
                return false;
        }
    }

    private static BuildHistoryVerification ReadBuildHistoryVerification(
        JsonElement item,
        List<string> warnings)
    {
        if (!item.TryGetProperty("verification", out var element))
        {
            return BuildHistoryVerification.Skipped;
        }

        if (element.ValueKind == JsonValueKind.String)
        {
            switch (element.GetString())
            {
                case "passed":
                    return BuildHistoryVerification.Passed;
                case "failed":
                    return BuildHistoryVerification.Failed;
                case "skipped":
                    return BuildHistoryVerification.Skipped;
            }
        }

        warnings.Add("A build history verification value was unknown; it was read as skipped.");
        return BuildHistoryVerification.Skipped;
    }

    private static string? ReadNullableBuildString(
        JsonElement parent,
        string name,
        string label,
        List<string> warnings,
        bool emptyNormalizesNull)
    {
        if (!parent.TryGetProperty(name, out var element) || element.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (element.ValueKind != JsonValueKind.String)
        {
            warnings.Add($"'{label}' is not a string; it was cleared.");
            return null;
        }

        var value = element.GetString();
        if (emptyNormalizesNull && string.IsNullOrWhiteSpace(value))
        {
            if (value is not null)
            {
                warnings.Add($"'{label}' was empty; it was cleared.");
            }

            return null;
        }

        return value;
    }

    private static int? ReadNullableHistoryInt(JsonElement item, string name, List<string> warnings)
    {
        if (!item.TryGetProperty(name, out var element) || element.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (element.ValueKind != JsonValueKind.Number
            || !element.TryGetInt32(out var value)
            || value < 0)
        {
            warnings.Add($"A build history '{name}' value was invalid; it was cleared.");
            return null;
        }

        return value;
    }

    private static long? ReadNullableHistoryLong(JsonElement item, string name, List<string> warnings)
    {
        if (!item.TryGetProperty(name, out var element) || element.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (element.ValueKind != JsonValueKind.Number
            || !element.TryGetInt64(out var value)
            || value < 0)
        {
            warnings.Add($"A build history '{name}' value was invalid; it was cleared.");
            return null;
        }

        return value;
    }

}
