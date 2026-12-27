// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;
using Mocassin.Core.Model.Simulations;
using Mocassin.Packages.Jobs;
using Mocassin.Packages.Jobs.Preview;

namespace Mocassin.Packages.Tests.Jobs;

[Trait("Tier", "PR-fast")]
public sealed class JobSeedFingerprintTests
{
    [Fact]
    public void FingerprintMatchesGoldenVectorForSyntheticSeedsAndCount()
    {
        var descriptors = ImmutableArray.Create(
            Descriptor(1, [.. Enumerable.Repeat((byte)1, 32)]),
            Descriptor(2, [.. Enumerable.Repeat((byte)2, 32)]));

        var fingerprint = JobSeedFingerprint.Compute(descriptors);

        Assert.Equal("920a96a46218788da4857d155275d686aea76bbb0b577495c48cd5c5d95d20ec", fingerprint);
    }

    [Fact]
    public void FingerprintChangesWithJobOrderCountSeedBytesAndPartialSelection()
    {
        var first = Descriptor(1, [.. Enumerable.Repeat((byte)1, 32)]);
        var second = Descriptor(2, [.. Enumerable.Repeat((byte)2, 32)]);
        var third = Descriptor(3, [.. Enumerable.Repeat((byte)3, 32)]);

        var full = JobSeedFingerprint.Compute([first, second]);
        Assert.Equal(full, JobSeedFingerprint.Compute([second, first]));
        Assert.NotEqual(full, JobSeedFingerprint.Compute([first]));
        Assert.NotEqual(full, JobSeedFingerprint.Compute([first, second, third]));
        Assert.NotEqual(
            full,
            JobSeedFingerprint.Compute([first, Descriptor(2, [.. Enumerable.Repeat((byte)4, 32)])]));
        Assert.NotEqual(
            full,
            JobSeedFingerprint.Compute([Descriptor(1, [.. Enumerable.Repeat((byte)2, 32)]), Descriptor(2, [.. Enumerable.Repeat((byte)1, 32)])]));
        Assert.Equal(
            full,
            JobSeedFingerprint.Compute([Descriptor(2, [.. Enumerable.Repeat((byte)1, 32)]), Descriptor(3, [.. Enumerable.Repeat((byte)2, 32)])]));
        Assert.Equal(string.Empty, JobSeedFingerprint.Compute([]));
    }

    private static JobDescriptor Descriptor(int jobId, ImmutableArray<byte> seed) =>
        new(
            jobId,
            0,
            0,
            0,
            "c",
            "cfg",
            SimulationId.New(),
            0,
            SimulationKind.Kmc,
            true,
            new ResolvedJobSettings(
                1000,
                10,
                1,
                null,
                null,
                ExecutionFlags.None,
                null,
                0,
                0,
                Core.Geometry.Fractional3.Zero,
                null,
                null,
                0,
                0,
                1,
                0,
                []),
            new LatticeRequest(1, 1, 1),
            [],
            [],
            seed,
            []);
}
