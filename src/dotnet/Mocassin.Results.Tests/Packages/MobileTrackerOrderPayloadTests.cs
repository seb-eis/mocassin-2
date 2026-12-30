// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using MessagePack;
using Mocassin.Contracts.Packages;
using Mocassin.Results.Packages.Internal;

namespace Mocassin.Results.Tests.Packages;

/// <summary>
/// Verifies the additive optional <c>mobile_tracker_order</c> member in model verification.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class MobileTrackerOrderPayloadTests
{
    [Fact]
    public void ALegacyPayloadWithoutTheMemberRemainsValid()
    {
        var payload = DecodeFixture();
        var legacy = WithMobileTrackerOrder(payload, null);
        var errors = new List<string>();

        PackageVerificationChecks.ValidateModel(legacy, errors);

        Assert.Empty(errors);
    }

    [Fact]
    public void AByteFixedLegacyPayloadWithoutTheMemberDecodesAndVerifies()
    {
        var path = RepositoryPaths.Combine(
            "tests", "contracts", "packages", "amend-2-pre-map", "payloads", "model-1.bin");
        var legacy = MessagePackSerializer.Deserialize<ModelPayload>(File.ReadAllBytes(path));
        var errors = new List<string>();

        Assert.NotEmpty(legacy.Transitions.JumpRules);
        Assert.All(legacy.Transitions.JumpRules, rule => Assert.Null(rule.MobileTrackerOrder));
        PackageVerificationChecks.ValidateModel(legacy, errors);
        Assert.Empty(errors);
    }

    [Fact]
    public void APresentPermutationRemainsValid()
    {
        var payload = DecodeFixture();
        var current = WithMobileTrackerOrder(payload, ImmutableArray.Create<byte>(2, 1, 0));
        var errors = new List<string>();

        PackageVerificationChecks.ValidateModel(current, errors);

        Assert.Empty(errors);
    }

    [Theory]
    [InlineData(new byte[] { 0, 0, 0 })]
    [InlineData(new byte[] { 1 })]
    [InlineData(new byte[] { 0, 1, 3 })]
    public void AMalformedPermutationProducesAStructuralError(byte[] order)
    {
        var payload = DecodeFixture();
        var mutated = WithMobileTrackerOrder(payload, ImmutableArray.Create(order));
        var errors = new List<string>();

        PackageVerificationChecks.ValidateModel(mutated, errors);

        Assert.Contains(errors, static error => error.Contains("mobile_tracker_order", StringComparison.Ordinal));
    }

    private static ModelPayload DecodeFixture() =>
        MessagePackSerializer.Deserialize<ModelPayload>(File.ReadAllBytes(
            RepositoryPaths.Combine("tests", "contracts", "packages", "msl-v1", "payloads", "model-1.bin")));

    private static ModelPayload WithMobileTrackerOrder(
        ModelPayload payload,
        ImmutableArray<byte>? order)
    {
        var rule = payload.Transitions.JumpRules[0] with { MobileTrackerOrder = order };
        return payload with
        {
            Transitions = payload.Transitions with
            {
                JumpRules = payload.Transitions.JumpRules.SetItem(0, rule),
            },
        };
    }
}
