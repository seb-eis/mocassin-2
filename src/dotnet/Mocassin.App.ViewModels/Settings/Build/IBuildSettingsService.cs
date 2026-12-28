// SPDX-License-Identifier: MIT

namespace Mocassin.App.ViewModels.Settings.Build;

/// <summary>
/// App-local build preference and build-history operations over the shared settings write gate.
/// </summary>
internal interface IBuildSettingsService
{
    /// <summary>
    /// Gets the stored entry for a project, or an empty default entry when none exists.
    /// </summary>
    /// <param name="projectId">The project identity.</param>
    /// <returns>The stored entry or an empty entry.</returns>
    public BuildProjectSettings GetProject(Guid projectId);

    /// <summary>
    /// Records the last-known path/time without changing the default marker or history.
    /// </summary>
    /// <param name="projectId">The project identity.</param>
    /// <param name="projectPath">The current project path.</param>
    /// <param name="lastUsedUtc">The UTC touch time.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The save result.</returns>
    public Task<AppSettingsSaveResult> TouchAsync(
        Guid projectId,
        string? projectPath,
        DateTimeOffset lastUsedUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Sets or clears the project's app-local default build-template marker.
    /// </summary>
    /// <param name="projectId">The project identity.</param>
    /// <param name="projectPath">The current project path.</param>
    /// <param name="defaultBuildTemplateId">The default template identity, or <see langword="null"/> to clear.</param>
    /// <param name="lastUsedUtc">The UTC change time.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The save result.</returns>
    public Task<AppSettingsSaveResult> UpdateDefaultAsync(
        Guid projectId,
        string? projectPath,
        Guid? defaultBuildTemplateId,
        DateTimeOffset lastUsedUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Appends one terminal history entry, newest-first, capped to 20.
    /// </summary>
    /// <param name="projectId">The project identity.</param>
    /// <param name="projectPath">The current project path.</param>
    /// <param name="entry">The terminal build entry.</param>
    /// <param name="lastUsedUtc">The UTC change time.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The save result.</returns>
    public Task<AppSettingsSaveResult> AppendHistoryAsync(
        Guid projectId,
        string? projectPath,
        BuildHistoryEntry entry,
        DateTimeOffset lastUsedUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Clears only one project's history after the caller confirmed.
    /// </summary>
    /// <param name="projectId">The project identity.</param>
    /// <param name="projectPath">The current project path.</param>
    /// <param name="lastUsedUtc">The UTC change time.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The save result.</returns>
    public Task<AppSettingsSaveResult> ClearHistoryAsync(
        Guid projectId,
        string? projectPath,
        DateTimeOffset lastUsedUtc,
        CancellationToken cancellationToken = default);
}
