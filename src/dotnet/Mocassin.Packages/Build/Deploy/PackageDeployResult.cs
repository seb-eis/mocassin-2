// SPDX-License-Identifier: MIT

namespace Mocassin.Packages.Build.Deploy;

/// <summary>
/// The files produced by a local package deployment.
/// </summary>
/// <param name="PackagePath">The deployed package path inside the chosen destination.</param>
/// <param name="Sha256">The SHA-256 of the deployed package bytes (equal to the source).</param>
/// <param name="SizeBytes">The deployed package size.</param>
/// <param name="SlurmScriptPath">The generated SLURM script path, or <see langword="null"/>.</param>
/// <param name="PbsScriptPath">The generated PBS script path, or <see langword="null"/>.</param>
/// <param name="JobListPath">The generated job-list path, or <see langword="null"/>.</param>
/// <param name="JobsDirectory">The prepared jobs directory, or <see langword="null"/>.</param>
public sealed record PackageDeployResult(
    string PackagePath,
    string Sha256,
    long SizeBytes,
    string? SlurmScriptPath,
    string? PbsScriptPath,
    string? JobListPath,
    string? JobsDirectory);
