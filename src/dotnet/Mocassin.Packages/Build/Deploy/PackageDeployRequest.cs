// SPDX-License-Identifier: MIT

using System.Collections.Immutable;

namespace Mocassin.Packages.Build.Deploy;

/// <summary>
/// Describes one local package deployment.
/// </summary>
/// <param name="SourcePackagePath">The immutable source package path; it is read only.</param>
/// <param name="DestinationDirectory">The existing chosen destination directory.</param>
/// <param name="FileName">The optional bare destination package file name; null keeps the source file name.</param>
/// <param name="Overwrite">Whether existing package and helper targets may be replaced.</param>
/// <param name="WriteSlurmScript">Whether to generate a SLURM array script.</param>
/// <param name="WritePbsScript">Whether to generate a PBS array script.</param>
/// <param name="PrepareJobsDirectory">Whether to create a <c>jobs</c> directory used as the generated scripts' <c>--io-root</c>.</param>
/// <param name="JobIds">The selected job ids written to the helper job list.</param>
public sealed record PackageDeployRequest(
    string SourcePackagePath,
    string DestinationDirectory,
    string? FileName,
    bool Overwrite,
    bool WriteSlurmScript,
    bool WritePbsScript,
    bool PrepareJobsDirectory,
    ImmutableArray<int> JobIds);
