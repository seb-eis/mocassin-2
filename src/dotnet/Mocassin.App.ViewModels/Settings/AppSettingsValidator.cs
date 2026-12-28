// SPDX-License-Identifier: MIT

using System.Collections.Immutable;

using Mocassin.App.ViewModels.Settings.Blocks;
using Mocassin.App.ViewModels.Settings.Build;

namespace Mocassin.App.ViewModels.Settings;

/// <summary>
/// Normalizes programmatic settings, clamping values that the dialog or a migration can produce.
/// </summary>
internal static class AppSettingsValidator
{
    /// <summary>
    /// Normalizes settings and reports repairs.
    /// </summary>
    /// <param name="settings">The candidate settings.</param>
    /// <param name="ignoreCasePaths">Whether recent paths are de-duplicated case-insensitively.</param>
    /// <returns>The normalized settings and warnings.</returns>
    public static (AppSettings Settings, IReadOnlyList<string> Warnings) Normalize(
        AppSettings settings,
        bool ignoreCasePaths = false)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var warnings = new List<string>();
        var fontScale = settings.FontScale;
        if (!double.IsFinite(fontScale)
            || fontScale < SettingsDefaults.MinFontScale
            || fontScale > SettingsDefaults.MaxFontScale)
        {
            warnings.Add("The font scale is outside 0.85–1.5; the default was used.");
            fontScale = SettingsDefaults.DefaultFontScale;
        }

        var layout = settings.Layout;
        var leftFraction = Fraction(
            layout.LeftFraction,
            SettingsDefaults.MinSideFraction,
            SettingsDefaults.MaxSideFraction,
            SettingsDefaults.DefaultLeftFraction,
            "left fraction",
            warnings);
        var rightFraction = Fraction(
            layout.RightFraction,
            SettingsDefaults.MinSideFraction,
            SettingsDefaults.MaxSideFraction,
            SettingsDefaults.DefaultRightFraction,
            "right fraction",
            warnings);
        if (leftFraction + rightFraction >= 1d)
        {
            warnings.Add("The left and right panel fractions leave no centre share; their defaults were used.");
            leftFraction = SettingsDefaults.DefaultLeftFraction;
            rightFraction = SettingsDefaults.DefaultRightFraction;
        }

        var normalizedLayout = new LayoutSettings
        {
            LeftFraction = leftFraction,
            RightFraction = rightFraction,
            ConsoleFraction = Fraction(
                layout.ConsoleFraction,
                SettingsDefaults.MinConsoleFraction,
                SettingsDefaults.MaxConsoleFraction,
                SettingsDefaults.DefaultConsoleFraction,
                "console fraction",
                warnings),
            EditorFraction = EditorFraction(layout.EditorFraction, warnings),
            LeftVisible = layout.LeftVisible,
            RightVisible = layout.RightVisible,
            ConsoleVisible = layout.ConsoleVisible,
            ActiveConsoleChannel = string.IsNullOrWhiteSpace(layout.ActiveConsoleChannel)
                ? SettingsDefaults.DefaultConsoleChannel
                : layout.ActiveConsoleChannel,
            DefaultsRevision = layout.DefaultsRevision < SettingsDefaults.LegacyDefaultsRevision
                ? SettingsDefaults.DefaultsRevision
                : layout.DefaultsRevision,
        };

        var recent = NormalizeRecentFiles(settings.RecentFiles, warnings, ignoreCasePaths);
        var autosave = NormalizeAutosave(settings.Autosave, warnings);
        var session = NormalizeSession(settings.Session, warnings, ignoreCasePaths);
        var build = NormalizeBuild(settings.Build, warnings);
        var viewer = NormalizeViewer(settings.Viewer);
        var normalized = settings with
        {
            Format = SettingsDefaults.Format,
            SchemaVersion = SettingsDefaults.SchemaVersion,
            FontScale = fontScale,
            Culture = string.IsNullOrWhiteSpace(settings.Culture) ? "en" : settings.Culture,
            Layout = normalizedLayout,
            RecentFiles = recent,
            Autosave = autosave,
            Session = session,
            Build = build,
            Viewer = viewer,
        };
        return (normalized, warnings);
    }

    private static AutosaveSettings NormalizeAutosave(AutosaveSettings autosave, List<string> warnings)
    {
        var interval = autosave.IntervalMinutes;
        if (interval < SettingsDefaults.MinAutosaveIntervalMinutes
            || interval > SettingsDefaults.MaxAutosaveIntervalMinutes)
        {
            warnings.Add(
                $"The autosave interval is outside {SettingsDefaults.MinAutosaveIntervalMinutes}–{SettingsDefaults.MaxAutosaveIntervalMinutes}; the default was used.");
            interval = SettingsDefaults.DefaultAutosaveIntervalMinutes;
        }

        return new AutosaveSettings { Enabled = autosave.Enabled, IntervalMinutes = interval };
    }

    private static SessionSettings NormalizeSession(
        SessionSettings session,
        List<string> warnings,
        bool ignoreCasePaths)
    {
        var comparer = ignoreCasePaths ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var builder = ImmutableArray.CreateBuilder<string>();
        var source = session.OpenProjects.IsDefault ? ImmutableArray<string>.Empty : session.OpenProjects;
        foreach (var path in source)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                warnings.Add("A session open-project path was empty and was dropped.");
                continue;
            }

            if (builder.Any(existing => comparer.Equals(existing, path)))
            {
                continue;
            }

            if (builder.Count >= SettingsDefaults.MaxOpenProjects)
            {
                warnings.Add($"session.openProjects was capped at {SettingsDefaults.MaxOpenProjects} entries.");
                break;
            }

            builder.Add(path);
        }

        var active = session.ActiveProject;
        if (active is not null && !builder.Any(path => comparer.Equals(path, active)))
        {
            warnings.Add("session.activeProject was not one of the open projects; it was cleared.");
            active = null;
        }

        return new SessionSettings
        {
            OpenProjects = builder.ToImmutable(),
            ActiveProject = active,
            CleanExit = session.CleanExit,
            SavedUtc = session.SavedUtc,
        };
    }

    private static double EditorFraction(double value, List<string> warnings)
    {
        if (!double.IsFinite(value))
        {
            warnings.Add("The editor fraction is not finite; the default was used.");
            return SettingsDefaults.DefaultEditorFraction;
        }

        var clamped = Math.Clamp(
            value,
            SettingsDefaults.MinEditorFraction,
            SettingsDefaults.MaxEditorFraction);
        if (clamped != value)
        {
            warnings.Add(
                $"The editor fraction was clamped to {SettingsDefaults.MinEditorFraction}–{SettingsDefaults.MaxEditorFraction}.");
        }

        return clamped;
    }

    private static double Fraction(
        double value,
        double minimum,
        double maximum,
        double fallback,
        string name,
        List<string> warnings)
    {
        if (!double.IsFinite(value) || value < minimum || value > maximum)
        {
            warnings.Add($"The {name} is outside {minimum}–{maximum}; the default was used.");
            return fallback;
        }

        return value;
    }

    private static ImmutableArray<RecentFile> NormalizeRecentFiles(
        ImmutableArray<RecentFile> files,
        List<string> warnings,
        bool ignoreCasePaths)
    {
        if (files.IsDefaultOrEmpty)
        {
            return [];
        }

        var comparer = ignoreCasePaths ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var seen = new HashSet<string>(comparer);
        var builder = ImmutableArray.CreateBuilder<RecentFile>();
        foreach (var file in files)
        {
            if (string.IsNullOrWhiteSpace(file.Path) || !seen.Add(file.Path))
            {
                continue;
            }

            builder.Add(file);
            if (builder.Count == SettingsDefaults.MaxRecentFiles)
            {
                break;
            }
        }

        if (files.Length > SettingsDefaults.MaxRecentFiles)
        {
            warnings.Add("The recent-file list was capped at 10 entries.");
        }

        return builder.ToImmutable();
    }

    private static BuildSettings NormalizeBuild(BuildSettings? build, List<string> warnings)
    {
        if (build is null)
        {
            warnings.Add("build was null; it was cleared.");
            return BuildSettings.Default;
        }

        var sourceProjects = build.Projects.IsDefault ? [] : build.Projects;
        var seen = new HashSet<Guid>();
        var projects = new List<BuildProjectSettings>();
        foreach (var project in sourceProjects)
        {
            if (project is null || project.ProjectId == Guid.Empty)
            {
                warnings.Add("A build.projects entry was dropped because its projectId is missing or empty.");
                continue;
            }

            if (!seen.Add(project.ProjectId))
            {
                warnings.Add($"The duplicate build project entry '{project.ProjectId:D}' was dropped.");
                continue;
            }

            var projectPath = project.ProjectPath;
            if (string.IsNullOrWhiteSpace(projectPath))
            {
                if (projectPath is not null)
                {
                    warnings.Add("A build project's projectPath was empty; it was cleared.");
                }

                projectPath = null;
            }

            var defaultId = project.DefaultBuildTemplateId;
            if (defaultId == Guid.Empty)
            {
                defaultId = null;
            }

            var history = NormalizeBuildHistory(project.History, warnings);
            projects.Add(project with
            {
                ProjectPath = projectPath,
                LastUsedUtc = project.LastUsedUtc.ToUniversalTime(),
                DefaultBuildTemplateId = defaultId,
                History = history,
            });
        }

        if (projects.Count > SettingsDefaults.MaxBuildProjects)
        {
            var keep = projects
                .Select((project, index) => (project, index))
                .OrderByDescending(static item => item.project.LastUsedUtc)
                .ThenBy(static item => item.index)
                .Take(SettingsDefaults.MaxBuildProjects)
                .Select(static item => item.project)
                .ToList();
            projects = keep;
            warnings.Add($"build.projects was capped at {SettingsDefaults.MaxBuildProjects} entries.");
        }

        var canonical = projects
            .OrderBy(static project => project.ProjectId.ToString("D"), StringComparer.Ordinal)
            .ToImmutableArray();
        return build with { Projects = canonical };
    }

    private static ImmutableArray<BuildHistoryEntry> NormalizeBuildHistory(
        ImmutableArray<BuildHistoryEntry> history,
        List<string> warnings)
    {
        if (history.IsDefaultOrEmpty)
        {
            return [];
        }

        var entries = new List<BuildHistoryEntry>();
        foreach (var entry in history)
        {
            if (entry is null || !Enum.IsDefined(entry.Outcome))
            {
                warnings.Add("A build history entry with an unknown outcome was dropped.");
                continue;
            }

            var packagePath = entry.PackagePath;
            if (string.IsNullOrWhiteSpace(packagePath))
            {
                if (packagePath is not null)
                {
                    warnings.Add("A build history packagePath was empty; it was cleared.");
                }

                packagePath = null;
            }

            var templateId = entry.BuildTemplateId == Guid.Empty ? null : entry.BuildTemplateId;
            var jobCount = entry.JobCount is >= 0 ? entry.JobCount : null;
            var sizeBytes = entry.SizeBytes is >= 0 ? entry.SizeBytes : null;
            var durationMs = entry.DurationMs is >= 0 ? entry.DurationMs : null;
            if (entry.JobCount is < 0 || entry.SizeBytes is < 0 || entry.DurationMs is < 0)
            {
                warnings.Add("A negative build history numeric field was cleared.");
            }

            var verification = Enum.IsDefined(entry.Verification)
                ? entry.Verification
                : BuildHistoryVerification.Skipped;
            entries.Add(entry with
            {
                CompletedUtc = entry.CompletedUtc.ToUniversalTime(),
                PackagePath = packagePath,
                BuildTemplateId = templateId,
                JobCount = jobCount,
                SizeBytes = sizeBytes,
                DurationMs = durationMs,
                Verification = verification,
            });
        }

        var ordered = entries
            .Select((entry, index) => (entry, index))
            .OrderByDescending(static item => item.entry.CompletedUtc)
            .ThenBy(static item => item.index)
            .Select(static item => item.entry)
            .ToList();
        if (ordered.Count > SettingsDefaults.MaxBuildHistoryEntries)
        {
            ordered = ordered.Take(SettingsDefaults.MaxBuildHistoryEntries).ToList();
            warnings.Add($"A build history list was capped at {SettingsDefaults.MaxBuildHistoryEntries} entries.");
        }

        return [.. ordered];
    }
    private static Mocassin.App.ViewModels.Viewer.Settings.ViewerSettings NormalizeViewer(
        Mocassin.App.ViewModels.Viewer.Settings.ViewerSettings? viewer) =>
        viewer is null ? Mocassin.App.ViewModels.Viewer.Settings.ViewerSettings.Default : viewer with
        {
            AtomScale = Math.Clamp(double.IsFinite(viewer.AtomScale) ? viewer.AtomScale : 1.0, 0.25, 4.0),
            BondRadius = Math.Clamp(double.IsFinite(viewer.BondRadius) ? viewer.BondRadius : 1.0, 0.25, 4.0),
            ArrowThickness = Math.Clamp(double.IsFinite(viewer.ArrowThickness) ? viewer.ArrowThickness : 1.0, 0.25, 4.0),
            DefaultBackground = string.IsNullOrWhiteSpace(viewer.DefaultBackground) ? "theme" : viewer.DefaultBackground,
            Preset = string.IsNullOrWhiteSpace(viewer.Preset) ? "Structure" : viewer.Preset,
        };
}
