// SPDX-License-Identifier: MIT

using System.Collections.Immutable;

namespace Mocassin.App.ViewModels.Settings.Build;

/// <summary>
/// Applies default-marker and history changes through <see cref="ISettingsService.MutateAsync"/>.
/// </summary>
internal sealed class BuildSettingsService : IBuildSettingsService
{
    private readonly ISettingsService settings;

    /// <summary>
    /// Initializes the service.
    /// </summary>
    /// <param name="settings">The shared settings service.</param>
    public BuildSettingsService(ISettingsService settings)
    {
        this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
    }

    /// <inheritdoc />
    public BuildProjectSettings GetProject(Guid projectId) =>
        settings.Current.Build.Projects.FirstOrDefault(candidate => candidate.ProjectId == projectId)
        ?? new BuildProjectSettings { ProjectId = projectId };

    /// <inheritdoc />
    public Task<AppSettingsSaveResult> TouchAsync(
        Guid projectId,
        string? projectPath,
        DateTimeOffset lastUsedUtc,
        CancellationToken cancellationToken = default) =>
        MutateProjectAsync(
            projectId,
            projectPath,
            lastUsedUtc,
            static project => project,
            cancellationToken);

    /// <inheritdoc />
    public Task<AppSettingsSaveResult> UpdateDefaultAsync(
        Guid projectId,
        string? projectPath,
        Guid? defaultBuildTemplateId,
        DateTimeOffset lastUsedUtc,
        CancellationToken cancellationToken = default) =>
        MutateProjectAsync(
            projectId,
            projectPath,
            lastUsedUtc,
            project => project with { DefaultBuildTemplateId = defaultBuildTemplateId },
            cancellationToken);

    /// <inheritdoc />
    public Task<AppSettingsSaveResult> AppendHistoryAsync(
        Guid projectId,
        string? projectPath,
        BuildHistoryEntry entry,
        DateTimeOffset lastUsedUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return MutateProjectAsync(
            projectId,
            projectPath,
            lastUsedUtc,
            project =>
            {
                var history = (project.History.IsDefault ? [] : project.History)
                    .Insert(0, entry)
                    .OrderByDescending(static item => item.CompletedUtc)
                    .Take(SettingsDefaults.MaxBuildHistoryEntries)
                    .ToImmutableArray();
                return project with { History = history };
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<AppSettingsSaveResult> ClearHistoryAsync(
        Guid projectId,
        string? projectPath,
        DateTimeOffset lastUsedUtc,
        CancellationToken cancellationToken = default) =>
        MutateProjectAsync(
            projectId,
            projectPath,
            lastUsedUtc,
            static project => project with { History = [] },
            cancellationToken);

    private Task<AppSettingsSaveResult> MutateProjectAsync(
        Guid projectId,
        string? projectPath,
        DateTimeOffset lastUsedUtc,
        Func<BuildProjectSettings, BuildProjectSettings> update,
        CancellationToken cancellationToken)
    {
        if (projectId == Guid.Empty)
        {
            throw new ArgumentException("A project identifier is required.", nameof(projectId));
        }

        return settings.MutateAsync(
            current =>
            {
                var build = current.Build ?? BuildSettings.Default;
                var projects = build.Projects.IsDefault ? [] : build.Projects;
                var index = -1;
                for (var currentIndex = 0; currentIndex < projects.Length; currentIndex++)
                {
                    if (projects[currentIndex].ProjectId == projectId)
                    {
                        index = currentIndex;
                        break;
                    }
                }

                var existing = index >= 0
                    ? projects[index]
                    : new BuildProjectSettings { ProjectId = projectId };
                var updated = update(existing) with
                {
                    ProjectId = projectId,
                    ProjectPath = string.IsNullOrWhiteSpace(projectPath) ? existing.ProjectPath : projectPath,
                    LastUsedUtc = lastUsedUtc.ToUniversalTime(),
                };
                var builder = projects.ToBuilder();
                if (index >= 0)
                {
                    builder[index] = updated;
                }
                else
                {
                    builder.Add(updated);
                }

                return current with { Build = build with { Projects = builder.ToImmutable() } };
            },
            cancellationToken);
    }
}
