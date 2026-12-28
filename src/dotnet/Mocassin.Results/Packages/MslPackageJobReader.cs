// SPDX-License-Identifier: MIT

using Mocassin.Results.Packages.Internal;

namespace Mocassin.Results.Packages;

/// <summary>
/// Read-only paged job-row reader over a published <c>.msl</c> package.
/// </summary>
public sealed class MslPackageJobReader : IMslPackageJobReader
{
    /// <inheritdoc />
    public Task<PackageJobPage> ReadJobsAsync(
        string path,
        int offset,
        int count,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (offset < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(offset), offset, "The job-row offset must be non-negative.");
        }

        if (count is < 1 or > 1000)
        {
            throw new ArgumentOutOfRangeException(nameof(count), count, "The job-row page size must be between 1 and 1000.");
        }

        return PackageJobReader.ReadAsync(path, offset, count, cancellationToken);
    }
}
