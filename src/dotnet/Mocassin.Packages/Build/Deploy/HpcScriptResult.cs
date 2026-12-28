// SPDX-License-Identifier: MIT

namespace Mocassin.Packages.Build.Deploy;

/// <summary>
/// The files produced by one HPC script helper call.
/// </summary>
/// <param name="ScriptPath">The generated scheduler script path.</param>
/// <param name="JobListPath">The generated sorted job-list path.</param>
/// <param name="JobsDirectory">The jobs directory if an explicit jobs directory name was requested.</param>
public sealed record HpcScriptResult(string ScriptPath, string JobListPath, string? JobsDirectory);
