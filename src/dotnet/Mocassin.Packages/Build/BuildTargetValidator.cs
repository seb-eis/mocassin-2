// SPDX-License-Identifier: MIT

using Mocassin.Core.Model;

namespace Mocassin.Packages.Build;

/// <summary>
/// Checks a potential package output path for the GUI before a build starts.
/// </summary>
/// <remarks>
/// The same four rules are applied by the CLI's target pre-check (<c>CLI002</c>/<c>CLI003</c>). The GUI uses this
/// shared validator and a named CLI/GUI parity test; the CLI production path is intentionally unchanged in 26C.
/// </remarks>
public static class BuildTargetValidator
{
    /// <summary>
    /// Resolves and checks the target path.
    /// </summary>
    /// <param name="projectPath">The project file path.</param>
    /// <param name="targetPath">The explicit target path, or <see langword="null"/> for the template/project default.</param>
    /// <param name="buildTemplate">The selected build template, or <see langword="null"/>.</param>
    /// <param name="overwrite">Whether an existing target may be replaced.</param>
    /// <returns>The check result.</returns>
    public static BuildTargetCheckResult Inspect(
        string projectPath,
        string? targetPath,
        BuildTemplate? buildTemplate,
        bool overwrite)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectPath);
        if (!BuildPathResolver.TryResolve(projectPath, targetPath, buildTemplate, out var path, out var error)
            || path is null)
        {
            return new BuildTargetCheckResult(
                null,
                BuildTargetOutcome.InvalidPath,
                error ?? "The output path is not valid.");
        }

        if (Directory.Exists(path))
        {
            return new BuildTargetCheckResult(
                path,
                BuildTargetOutcome.DirectoryTarget,
                $"The output path '{path}' is an existing directory.");
        }

        string? parent;
        try
        {
            parent = Path.GetDirectoryName(path);
        }
        catch (Exception exception) when (exception is ArgumentException
                                              or NotSupportedException
                                              or PathTooLongException)
        {
            return new BuildTargetCheckResult(
                null,
                BuildTargetOutcome.InvalidPath,
                $"The output path '{path}' is not valid: {exception.Message}");
        }

        if (string.IsNullOrEmpty(parent) || !Directory.Exists(parent))
        {
            return new BuildTargetCheckResult(
                path,
                BuildTargetOutcome.MissingParentDirectory,
                $"The output directory '{parent}' does not exist; create it first.");
        }

        if (!overwrite && File.Exists(path))
        {
            return new BuildTargetCheckResult(
                path,
                BuildTargetOutcome.Exists,
                $"The package '{path}' already exists; enable Overwrite to replace it.");
        }

        return new BuildTargetCheckResult(path, BuildTargetOutcome.Ready, null);
    }
}
