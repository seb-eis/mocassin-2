// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Projects;
using Mocassin.Packages.Projects;

namespace Mocassin.App.Tests.TestSupport;

/// <summary>
/// Loads real project fixtures through the production store.
/// </summary>
internal static class ProjectFixtures
{
    /// <summary>
    /// Loads the ceria sample into a workspace entry.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The real loaded project entry.</returns>
    public static Task<ProjectWorkspaceEntry> LoadCeriaAsync(CancellationToken cancellationToken = default) =>
        LoadAsync(cancellationToken, "samples", "ceria", "ceria.mocprj");

    /// <summary>
    /// Loads a real sample project into a workspace entry.
    /// </summary>
    /// <param name="relativePath">The path segments below the repository root.</param>
    /// <returns>The real loaded project entry.</returns>
    public static Task<ProjectWorkspaceEntry> LoadAsync(params string[] relativePath) =>
        LoadAsync(CancellationToken.None, relativePath);

    /// <summary>
    /// Loads a real sample project into a workspace entry.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <param name="relativePath">The path segments below the repository root.</param>
    /// <returns>The real loaded project entry.</returns>
    public static async Task<ProjectWorkspaceEntry> LoadAsync(
        CancellationToken cancellationToken,
        params string[] relativePath)
    {
        var path = RepositoryPaths.Combine(relativePath);
        var store = new ProjectStore(
            new ManualTimeProvider(),
            new ProjectStoreOptions { ValidateOnLoad = false });
        var result = await store.LoadAsync(path, cancellationToken);
        if (result.Project is null)
        {
            throw new InvalidOperationException($"The fixture {path} did not load: {result.FailureKind}.");
        }

        return new ProjectWorkspaceEntry(
            result.Project,
            path,
            new DateTimeOffset(File.GetLastWriteTimeUtc(path), TimeSpan.Zero),
            isReadOnly: false);
    }
}
