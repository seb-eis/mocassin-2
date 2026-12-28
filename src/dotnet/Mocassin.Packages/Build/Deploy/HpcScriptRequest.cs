// SPDX-License-Identifier: MIT

using System.Collections.Immutable;

namespace Mocassin.Packages.Build.Deploy;

/// <summary>
/// Describes one generated scheduler script and job list next to a package.
/// </summary>
/// <param name="PackagePath">The existing package path.</param>
/// <param name="JobIds">The selected job ids written to the sorted job list.</param>
/// <param name="Kind">The scheduler script kind.</param>
/// <param name="Overwrite">Whether existing script/job-list files may be replaced.</param>
/// <param name="OutputDirectory">The output directory, or <see langword="null"/> for the package directory.</param>
/// <param name="JobsDirectoryName">An optional bare sibling directory used as the scripts' <c>--io-root</c>.</param>
public sealed record HpcScriptRequest(
    string PackagePath,
    ImmutableArray<int> JobIds,
    HpcScriptKind Kind,
    bool Overwrite,
    string? OutputDirectory = null,
    string? JobsDirectoryName = null);
