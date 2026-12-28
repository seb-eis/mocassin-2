// SPDX-License-Identifier: MIT

namespace Mocassin.Results.Packages;

/// <summary>
/// Reads denormalized job rows from a published <c>.msl</c> package without opening it writable or decoding
/// payloads.
/// </summary>
public interface IMslPackageJobReader
{
    /// <summary>
    /// Reads one bounded page of job rows in ascending <c>job_id</c> order.
    /// </summary>
    /// <param name="path">The package path.</param>
    /// <param name="offset">The zero-based row offset; must be non-negative.</param>
    /// <param name="count">The maximum number of rows to return, in 1..1000.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The bounded page and total row count.</returns>
    public Task<PackageJobPage> ReadJobsAsync(
        string path,
        int offset,
        int count,
        CancellationToken cancellationToken = default);
}
