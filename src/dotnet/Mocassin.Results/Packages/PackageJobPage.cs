// SPDX-License-Identifier: MIT

using System.Collections.Immutable;

namespace Mocassin.Results.Packages;

/// <summary>
/// One page of denormalized job rows from a published package.
/// </summary>
/// <param name="Offset">The zero-based start offset of this page.</param>
/// <param name="TotalCount">The total number of job rows in the package.</param>
/// <param name="Jobs">The rows in ascending <c>job_id</c> order.</param>
public sealed record PackageJobPage(int Offset, int TotalCount, ImmutableArray<PackageJobInfo> Jobs);
