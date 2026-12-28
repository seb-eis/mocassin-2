// SPDX-License-Identifier: MIT

namespace Mocassin.Packages.Build.Deploy;

/// <summary>
/// The validation outcome of a local deploy request.
/// </summary>
/// <param name="IsValid">Whether the request can be executed.</param>
/// <param name="Message">The user-facing validation error, or <see langword="null"/> when valid.</param>
/// <param name="PackagePath">The resolved destination package path, when resolvable.</param>
public sealed record PackageDeployValidationResult(bool IsValid, string? Message, string? PackagePath);
