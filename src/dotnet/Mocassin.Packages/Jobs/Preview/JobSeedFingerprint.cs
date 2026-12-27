// SPDX-License-Identifier: MIT

using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Mocassin.Packages.Jobs.Preview;

/// <summary>
/// Computes the preview-only fingerprint over the ordered derived job seeds.
/// </summary>
internal static class JobSeedFingerprint
{
    private const string domain = "mocassin/job-seed-fingerprint/v1";

    /// <summary>
    /// Computes the fingerprint over the selected descriptors in ascending job-id order.
    /// </summary>
    /// <param name="jobs">The selected descriptors.</param>
    /// <returns>The lowercase 64-character hexadecimal fingerprint, or an empty string when no jobs are selected.</returns>
    public static string Compute(IEnumerable<JobDescriptor> jobs)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        var ordered = jobs
            .Where(static job => job is not null)
            .OrderBy(static job => job.JobId)
            .ToArray();
        if (ordered.Length == 0)
        {
            return string.Empty;
        }

        var domainBytes = Encoding.UTF8.GetBytes(domain);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(domainBytes);
        Span<byte> count = stackalloc byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32LittleEndian(count, (uint)ordered.Length);
        hash.AppendData(count);
        foreach (var job in ordered)
        {
            if (job.Seed.IsDefault || job.Seed.Length != JobSeedDeriver.SeedByteLength)
            {
                throw new ArgumentException("Every job descriptor must carry a 32-byte seed.", nameof(jobs));
            }

            hash.AppendData(job.Seed.AsSpan());
        }

        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }
}
