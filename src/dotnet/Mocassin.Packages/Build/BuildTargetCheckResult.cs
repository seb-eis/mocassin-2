// SPDX-License-Identifier: MIT

namespace Mocassin.Packages.Build;

/// <summary>
/// The outcome of checking a potential package target path.
/// </summary>
public enum BuildTargetOutcome
{
    /// <summary>The target can be written.</summary>
    Ready = 0,

    /// <summary>The target path could not be resolved.</summary>
    InvalidPath,

    /// <summary>The target's parent directory does not exist.</summary>
    MissingParentDirectory,

    /// <summary>The target path names an existing directory.</summary>
    DirectoryTarget,

    /// <summary>The target exists and overwrite was not requested.</summary>
    Exists,
}

/// <summary>
/// The result of checking a potential package target path.
/// </summary>
/// <param name="Path">The resolved full target path, or <see langword="null"/> when resolution failed.</param>
/// <param name="Outcome">The check outcome.</param>
/// <param name="Message">A user-facing error message, or <see langword="null"/> when ready.</param>
public sealed record BuildTargetCheckResult(string? Path, BuildTargetOutcome Outcome, string? Message)
{
    /// <summary>
    /// Gets a value indicating whether the target path is ready for publication.
    /// </summary>
    public bool IsReady => Outcome == BuildTargetOutcome.Ready;
}
