// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;

using Mocassin.App.ViewModels.Settings.Blocks;
using Mocassin.App.ViewModels.Settings.Build;
using Mocassin.App.ViewModels.Shell;

namespace Mocassin.App.ViewModels.Settings.Json;

/// <summary>
/// Tolerant reader for the application-local settings document. Unknown properties are ignored. A bad value
/// falls back to that field's default with one warning; a wrong format or future major rejects the document.
/// </summary>
internal static class AppSettingsJsonReader
{
    /// <summary>
    /// Reads settings from UTF-8 JSON.
    /// </summary>
    /// <param name="utf8Json">The UTF-8 JSON bytes.</param>
    /// <param name="ignoreCasePaths">Whether recent-file paths are de-duplicated case-insensitively.</param>
    /// <returns>The load result.</returns>
    public static AppSettingsLoadResult Read(ReadOnlySpan<byte> utf8Json, bool ignoreCasePaths = false)
    {
        try
        {
            using var document = JsonDocument.Parse(utf8Json.ToArray());
            return Read(document.RootElement, ignoreCasePaths);
        }
        catch (JsonException exception)
        {
            return AppSettingsLoadResult.Fatal(
                string.Create(CultureInfo.InvariantCulture, $"The settings document is malformed: {exception.Message}"));
        }
    }

    /// <summary>
    /// Reads settings from JSON text.
    /// </summary>
    /// <param name="json">The JSON text.</param>
    /// <param name="ignoreCasePaths">Whether recent-file paths are de-duplicated case-insensitively.</param>
    /// <returns>The load result.</returns>
    public static AppSettingsLoadResult Read(string json, bool ignoreCasePaths = false) =>
        Read(System.Text.Encoding.UTF8.GetBytes(json), ignoreCasePaths);

    private static AppSettingsLoadResult Read(JsonElement root, bool ignoreCasePaths)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return AppSettingsLoadResult.Fatal("The settings document root must be an object.");
        }

        if (!root.TryGetProperty("format", out var formatElement)
            || formatElement.ValueKind != JsonValueKind.String
            || !string.Equals(formatElement.GetString(), SettingsDefaults.Format, StringComparison.Ordinal))
        {
            return AppSettingsLoadResult.Fatal(
                $"The settings format must be '{SettingsDefaults.Format}'; the file was not loaded.");
        }

        var warnings = new List<string>();
        var schemaVersion = ReadInt(root, "schemaVersion", SettingsDefaults.SchemaVersion, warnings);
        if (schemaVersion > SettingsDefaults.SchemaVersion)
        {
            return AppSettingsLoadResult.Fatal(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Settings schema version {schemaVersion} is newer than this application supports."));
        }

        if (schemaVersion < 1)
        {
            warnings.Add("The settings schema version was below 1; defaults were used for the base document.");
            schemaVersion = SettingsDefaults.SchemaVersion;
        }

        var loggingElement = ReadObject(root, "logging", warnings);
        var uiElement = ReadObject(root, "ui", warnings);
        var pathsElement = ReadObject(root, "paths", warnings);
        var layoutElement = ReadObject(root, "layout", warnings);
        var autosaveElement = ReadObject(root, "autosave", warnings);
        var sessionElement = ReadObject(root, "session", warnings);

        var settings = new AppSettings
        {
            SchemaVersion = schemaVersion,
            Theme = ReadTheme(root, warnings),
            Density = ReadDensity(root, warnings),
            FontScale = ReadFontScale(root, warnings),
            HighContrast = ReadBool(root, "highContrast", false, warnings),
            ReduceMotion = ReadBool(root, "reduceMotion", false, warnings),
            Culture = ReadString(root, "culture", "en", warnings, allowNull: false) ?? "en",
            Logging = new LoggingSettings { Level = ReadLogLevel(loggingElement, warnings) },
            Ui = new UiSettings
            {
                ConfirmOnExternalChange = ReadBool(uiElement, "confirmOnExternalChange", true, warnings),
                ShowWelcomeOnStart = ReadBool(uiElement, "showWelcomeOnStart", true, warnings),
            },
            Paths = new PathSettings
            {
                LastOpenDirectory = ReadString(pathsElement, "lastOpenDirectory", null, warnings, allowNull: true),
                LastSaveDirectory = ReadString(pathsElement, "lastSaveDirectory", null, warnings, allowNull: true),
                LastFolderDirectory = ReadString(pathsElement, "lastFolderDirectory", null, warnings, allowNull: true),
            },
            RecentFiles = ReadRecentFiles(root, warnings, ignoreCasePaths),
            Layout = ReadLayout(layoutElement, warnings),
            Autosave = ReadAutosave(autosaveElement, warnings),
            Session = ReadSession(sessionElement, warnings, ignoreCasePaths),
            Build = ReadBuild(root, warnings),
        };

        return new AppSettingsLoadResult(settings, warnings, IsFatal: false, LoadedFromFile: true, FatalMessage: null);
    }

    private static LayoutSettings ReadLayout(JsonElement element, List<string> warnings)
    {
        var hasFractions = element.ValueKind == JsonValueKind.Object
            && (element.TryGetProperty("leftFraction", out _)
                || element.TryGetProperty("rightFraction", out _)
                || element.TryGetProperty("consoleFraction", out _));
        var leftFraction = hasFractions
            ? ReadFraction(
                element,
                "leftFraction",
                SettingsDefaults.DefaultLeftFraction,
                SettingsDefaults.MinSideFraction,
                SettingsDefaults.MaxSideFraction,
                warnings)
            : ReadLegacyFraction(
                element,
                "leftWidth",
                SettingsDefaults.LegacyDesignWidth,
                SettingsDefaults.MinSideFraction,
                SettingsDefaults.MaxSideFraction,
                SettingsDefaults.DefaultLeftFraction,
                warnings);
        var rightFraction = hasFractions
            ? ReadFraction(
                element,
                "rightFraction",
                SettingsDefaults.DefaultRightFraction,
                SettingsDefaults.MinSideFraction,
                SettingsDefaults.MaxSideFraction,
                warnings)
            : ReadLegacyFraction(
                element,
                "rightWidth",
                SettingsDefaults.LegacyDesignWidth,
                SettingsDefaults.MinSideFraction,
                SettingsDefaults.MaxSideFraction,
                SettingsDefaults.DefaultRightFraction,
                warnings);
        if (leftFraction + rightFraction >= 1d)
        {
            warnings.Add("The left and right panel fractions leave no centre share; their defaults were used.");
            leftFraction = SettingsDefaults.DefaultLeftFraction;
            rightFraction = SettingsDefaults.DefaultRightFraction;
        }

        var consoleFraction = hasFractions
            ? ReadFraction(
                element,
                "consoleFraction",
                SettingsDefaults.DefaultConsoleFraction,
                SettingsDefaults.MinConsoleFraction,
                SettingsDefaults.MaxConsoleFraction,
                warnings)
            : ReadLegacyFraction(
                element,
                "consoleHeight",
                SettingsDefaults.LegacyDesignHeight,
                SettingsDefaults.MinConsoleFraction,
                SettingsDefaults.MaxConsoleFraction,
                SettingsDefaults.DefaultConsoleFraction,
                warnings);

        // The pixel migration above runs first and is unchanged. The defaults-revision migration then upgrades
        // only a never-dragged layout; any custom fraction is treated as user intent and preserved.
        if (ReadDefaultsRevision(element, warnings) < SettingsDefaults.DefaultsRevision
            && IsLegacyDefaultLayout(leftFraction, rightFraction, consoleFraction))
        {
            leftFraction = SettingsDefaults.DefaultLeftFraction;
            rightFraction = SettingsDefaults.DefaultRightFraction;
            consoleFraction = SettingsDefaults.DefaultConsoleFraction;
        }

        return new LayoutSettings
        {
            LeftFraction = leftFraction,
            RightFraction = rightFraction,
            ConsoleFraction = consoleFraction,
            EditorFraction = ReadFraction(
                element,
                "editorFraction",
                SettingsDefaults.DefaultEditorFraction,
                SettingsDefaults.MinEditorFraction,
                SettingsDefaults.MaxEditorFraction,
                warnings),
            LeftVisible = ReadBool(element, "leftVisible", true, warnings),
            RightVisible = ReadBool(element, "rightVisible", true, warnings),
            ConsoleVisible = ReadBool(element, "consoleVisible", true, warnings),
            ActiveConsoleChannel = ReadString(
                    element,
                    "activeConsoleChannel",
                    SettingsDefaults.DefaultConsoleChannel,
                    warnings,
                    allowNull: false)
                ?? SettingsDefaults.DefaultConsoleChannel,
            DefaultsRevision = SettingsDefaults.DefaultsRevision,
        };
    }

    private static bool IsLegacyDefaultLayout(double left, double right, double console) =>
        Math.Abs(left - SettingsDefaults.LegacyDefaultLeftFraction) <= SettingsDefaults.FractionTolerance
        && Math.Abs(right - SettingsDefaults.LegacyDefaultRightFraction) <= SettingsDefaults.FractionTolerance
        && Math.Abs(console - SettingsDefaults.LegacyDefaultConsoleFraction) <= SettingsDefaults.FractionTolerance;

    private static int ReadDefaultsRevision(JsonElement element, List<string> warnings)
    {
        if (element.ValueKind != JsonValueKind.Object
            || !element.TryGetProperty("defaultsRevision", out var revisionElement))
        {
            return SettingsDefaults.LegacyDefaultsRevision;
        }

        if (revisionElement.ValueKind != JsonValueKind.Number
            || !revisionElement.TryGetInt32(out var revision)
            || revision < 0)
        {
            warnings.Add("'defaultsRevision' is not a non-negative integer; the legacy layout revision was used.");
            return SettingsDefaults.LegacyDefaultsRevision;
        }

        return revision;
    }

    private static double ReadFraction(
        JsonElement parent,
        string name,
        double fallback,
        double minimum,
        double maximum,
        List<string> warnings)
    {
        if (parent.ValueKind != JsonValueKind.Object || !parent.TryGetProperty(name, out var element))
        {
            return fallback;
        }

        if (element.ValueKind != JsonValueKind.Number
            || !element.TryGetDouble(out var value)
            || !double.IsFinite(value)
            || value < minimum
            || value > maximum)
        {
            warnings.Add($"'{name}' is outside {minimum}–{maximum}; the default was used.");
            return fallback;
        }

        return value;
    }

    private static double ReadLegacyFraction(
        JsonElement parent,
        string name,
        double designExtent,
        double minimum,
        double maximum,
        double fallback,
        List<string> warnings)
    {
        if (parent.ValueKind != JsonValueKind.Object || !parent.TryGetProperty(name, out var element))
        {
            return fallback;
        }

        if (element.ValueKind != JsonValueKind.Number
            || !element.TryGetDouble(out var pixels)
            || !double.IsFinite(pixels))
        {
            warnings.Add($"'{name}' is not a finite number; the default was used.");
            return fallback;
        }

        return ShellLayoutFractions.FromLegacyPixels(pixels, designExtent, minimum, maximum, fallback);
    }

    private static AutosaveSettings ReadAutosave(JsonElement element, List<string> warnings) =>
        new()
        {
            Enabled = ReadBool(element, "enabled", true, warnings),
            IntervalMinutes = ReadRange(
                element,
                "intervalMinutes",
                SettingsDefaults.DefaultAutosaveIntervalMinutes,
                SettingsDefaults.MinAutosaveIntervalMinutes,
                SettingsDefaults.MaxAutosaveIntervalMinutes,
                warnings),
        };

    private static SessionSettings ReadSession(
        JsonElement element,
        List<string> warnings,
        bool ignoreCasePaths)
    {
        var comparer = ignoreCasePaths ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var projects = ImmutableArray.CreateBuilder<string>();
        if (element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty("openProjects", out var projectsElement))
        {
            if (projectsElement.ValueKind != JsonValueKind.Array)
            {
                warnings.Add("session.openProjects was not an array; it was cleared.");
            }
            else
            {
                foreach (var item in projectsElement.EnumerateArray())
                {
                    if (projects.Count >= SettingsDefaults.MaxOpenProjects)
                    {
                        warnings.Add($"session.openProjects was capped at {SettingsDefaults.MaxOpenProjects} entries.");
                        break;
                    }

                    if (item.ValueKind != JsonValueKind.String
                        || string.IsNullOrWhiteSpace(item.GetString()))
                    {
                        warnings.Add("A session.openProjects entry was ignored because it is empty or not a string.");
                        continue;
                    }

                    var path = item.GetString()!;
                    if (projects.Any(existing => comparer.Equals(existing, path)))
                    {
                        continue;
                    }

                    projects.Add(path);
                }
            }
        }

        var activeProject = ReadString(element, "activeProject", null, warnings, allowNull: true);
        if (activeProject is not null
            && !projects.Any(path => comparer.Equals(path, activeProject)))
        {
            warnings.Add("session.activeProject was not one of the open projects; it was cleared.");
            activeProject = null;
        }

        DateTimeOffset? savedUtc = null;
        if (element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty("savedUtc", out var savedElement))
        {
            if (savedElement.ValueKind == JsonValueKind.Null)
            {
                savedUtc = null;
            }
            else if (savedElement.ValueKind == JsonValueKind.String
                && DateTimeOffset.TryParse(
                    savedElement.GetString(),
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out var parsed))
            {
                savedUtc = parsed.ToUniversalTime();
            }
            else
            {
                warnings.Add("session.savedUtc is not a valid ISO-8601 UTC time; it was cleared.");
            }
        }

        return new SessionSettings
        {
            OpenProjects = projects.ToImmutable(),
            ActiveProject = activeProject,
            CleanExit = ReadBool(element, "cleanExit", true, warnings),
            SavedUtc = savedUtc,
        };
    }

    private static ImmutableArray<RecentFile> ReadRecentFiles(
        JsonElement root,
        List<string> warnings,
        bool ignoreCasePaths)
    {
        if (!root.TryGetProperty("recentFiles", out var element))
        {
            return [];
        }

        if (element.ValueKind != JsonValueKind.Array)
        {
            warnings.Add("recentFiles was not an array; the recent list was cleared.");
            return [];
        }

        var comparer = ignoreCasePaths ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var files = ImmutableArray.CreateBuilder<RecentFile>();
        foreach (var item in element.EnumerateArray())
        {
            if (files.Count >= SettingsDefaults.MaxRecentFiles)
            {
                break;
            }

            if (item.ValueKind != JsonValueKind.Object
                || !item.TryGetProperty("path", out var pathElement)
                || pathElement.ValueKind != JsonValueKind.String)
            {
                warnings.Add("A recentFiles entry was ignored because it has no path.");
                continue;
            }

            var path = pathElement.GetString();
            if (string.IsNullOrWhiteSpace(path))
            {
                warnings.Add("A recentFiles entry was ignored because its path is empty.");
                continue;
            }

            if (files.Any(file => comparer.Equals(file.Path, path)))
            {
                continue;
            }

            if (!item.TryGetProperty("lastOpenedUtc", out var timeElement)
                || timeElement.ValueKind != JsonValueKind.String
                || !DateTimeOffset.TryParse(
                    timeElement.GetString(),
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out var openedAt))
            {
                warnings.Add("A recentFiles entry was ignored because its timestamp is invalid.");
                continue;
            }

            files.Add(new RecentFile(path, openedAt.ToUniversalTime()));
        }

        return files.ToImmutable();
    }


    private static BuildSettings ReadBuild(JsonElement root, List<string> warnings)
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

    private static JsonElement ReadObject(JsonElement root, string name, List<string> warnings)
    {
        if (!root.TryGetProperty(name, out var element))
        {
            return default;
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            warnings.Add($"'{name}' was not an object; its defaults were used.");
            return default;
        }

        return element;
    }

    private static ThemeSelection ReadTheme(JsonElement root, List<string> warnings)
    {
        var value = ReadString(root, "theme", "system", warnings, allowNull: false);
        return value?.ToUpperInvariant() switch
        {
            "SYSTEM" => ThemeSelection.System,
            "LIGHT" => ThemeSelection.Light,
            "DARK" => ThemeSelection.Dark,
            _ => Unknown("theme", value, ThemeSelection.System, warnings),
        };
    }

    private static Density ReadDensity(JsonElement root, List<string> warnings)
    {
        var value = ReadString(root, "density", "comfortable", warnings, allowNull: false);
        return value?.ToUpperInvariant() switch
        {
            "COMFORTABLE" => Density.Comfortable,
            "COMPACT" => Density.Compact,
            _ => Unknown("density", value, Density.Comfortable, warnings),
        };
    }

    private static SettingsLogLevel ReadLogLevel(JsonElement parent, List<string> warnings)
    {
        var value = ReadString(parent, "level", "information", warnings, allowNull: false);
        return value?.ToUpperInvariant() switch
        {
            "TRACE" => SettingsLogLevel.Trace,
            "DEBUG" => SettingsLogLevel.Debug,
            "INFORMATION" => SettingsLogLevel.Information,
            "WARNING" => SettingsLogLevel.Warning,
            "ERROR" => SettingsLogLevel.Error,
            "FATAL" or "CRITICAL" => SettingsLogLevel.Fatal,
            _ => Unknown("logging.level", value, SettingsLogLevel.Information, warnings),
        };
    }

    private static T Unknown<T>(string field, string? value, T fallback, List<string> warnings)
        where T : struct, Enum
    {
        warnings.Add($"'{field}' has the unknown value '{value}'; the default was used.");
        return fallback;
    }

    private static double ReadFontScale(JsonElement root, List<string> warnings)
    {
        if (!root.TryGetProperty("fontScale", out var element))
        {
            return SettingsDefaults.DefaultFontScale;
        }

        if (element.ValueKind != JsonValueKind.Number
            || !element.TryGetDouble(out var value)
            || !double.IsFinite(value)
            || value < SettingsDefaults.MinFontScale
            || value > SettingsDefaults.MaxFontScale)
        {
            warnings.Add("'fontScale' is outside 0.85–1.5; the default was used.");
            return SettingsDefaults.DefaultFontScale;
        }

        return value;
    }

    private static int ReadRange(
        JsonElement parent,
        string name,
        int fallback,
        int minimum,
        int maximum,
        List<string> warnings)
    {
        var value = ReadInt(parent, name, fallback, warnings);
        if (value < minimum || value > maximum)
        {
            warnings.Add($"'{name}' is outside {minimum}–{maximum}; the default was used.");
            return fallback;
        }

        return value;
    }

    private static int ReadInt(JsonElement parent, string name, int fallback, List<string> warnings)
    {
        if (parent.ValueKind != JsonValueKind.Object || !parent.TryGetProperty(name, out var element))
        {
            return fallback;
        }

        if (element.ValueKind != JsonValueKind.Number || !element.TryGetInt32(out var value))
        {
            warnings.Add($"'{name}' is not an integer; the default was used.");
            return fallback;
        }

        return value;
    }

    private static bool ReadBool(JsonElement parent, string name, bool fallback, List<string> warnings)
    {
        if (parent.ValueKind != JsonValueKind.Object || !parent.TryGetProperty(name, out var element))
        {
            return fallback;
        }

        if (element.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            warnings.Add($"'{name}' is not a boolean; the default was used.");
            return fallback;
        }

        return element.GetBoolean();
    }

    private static string? ReadString(
        JsonElement parent,
        string name,
        string? fallback,
        List<string> warnings,
        bool allowNull)
    {
        if (parent.ValueKind != JsonValueKind.Object || !parent.TryGetProperty(name, out var element))
        {
            return fallback;
        }

        if (element.ValueKind == JsonValueKind.Null)
        {
            if (allowNull)
            {
                return null;
            }

            warnings.Add($"'{name}' is null; the default was used.");
            return fallback;
        }

        if (element.ValueKind != JsonValueKind.String)
        {
            warnings.Add($"'{name}' is not a string; the default was used.");
            return fallback;
        }

        var value = element.GetString();
        if (!allowNull && string.IsNullOrWhiteSpace(value))
        {
            warnings.Add($"'{name}' is empty; the default was used.");
            return fallback;
        }

        return value;
    }
}
