// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using MessagePack;
using Mocassin.Contracts.Packages;
using Mocassin.Results.Packages.Internal;

namespace Mocassin.Results.Tests.Packages.Payloads;

/// <summary>
/// Verifies the optional <c>node_displacements</c> field geometry in model verification.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class NodeDisplacementsPayloadTests
{
    [Fact]
    public void ALegacyPayloadWithoutTheMemberRemainsValid()
    {
        var payload = DecodeFixture();
        var legacy = WithNodeDisplacements(payload, null);
        var errors = new List<string>();

        PackageVerificationChecks.ValidateModel(legacy, errors);

        Assert.Empty(errors);
    }

    [Fact]
    public void ACurrentPayloadWithNodeDisplacementsRemainsValid()
    {
        var payload = DecodeFixture();
        var errors = new List<string>();

        Assert.All(
            payload.Transitions.JumpDirections,
            direction => Assert.True(direction.NodeDisplacements is not null));
        PackageVerificationChecks.ValidateModel(payload, errors);
        Assert.Empty(errors);
    }

    [Fact]
    public void APresentEmptyMemberDecodesAsPresentAndProducesAStructuralError()
    {
        var payload = WithNodeDisplacements(
            DecodeFixture(),
            ImmutableArray<ImmutableArray<double>>.Empty);
        var bytes = MessagePackSerializer.Serialize(payload);
        var decoded = MessagePackSerializer.Deserialize<ModelPayload>(bytes);
        var errors = new List<string>();

        Assert.True(
            decoded.Transitions.JumpDirections[0].NodeDisplacements is not null,
            "an explicit empty array must not deserialize as an absent legacy member");
        Assert.Empty(decoded.Transitions.JumpDirections[0].NodeDisplacements!.Value);
        PackageVerificationChecks.ValidateModel(decoded, errors);
        Assert.Contains(
            errors,
            static error => error.Contains("node-displacement", StringComparison.Ordinal));
    }

    [Fact]
    public void ALengthMismatchProducesAStructuralError()
    {
        var payload = WithNodeDisplacements(
            DecodeFixture(),
            ImmutableArray.Create(ImmutableArray.Create(0.0, 0.0, 0.0)));
        var errors = new List<string>();

        PackageVerificationChecks.ValidateModel(payload, errors);

        Assert.Contains(
            errors,
            static error => error.Contains("node-displacement", StringComparison.Ordinal));
    }

    [Fact]
    public void AComponentCountOtherThanThreeProducesAStructuralError()
    {
        var payload = DecodeFixture();
        var pathLength = payload.Transitions.JumpDirections[0].Path.Length;
        var displacements = Enumerable
            .Repeat(ImmutableArray.Create(0.0, 0.0, 0.0), pathLength)
            .ToImmutableArray()
            .SetItem(0, ImmutableArray.Create(0.0, 0.0));
        var errors = new List<string>();

        PackageVerificationChecks.ValidateModel(WithNodeDisplacements(payload, displacements), errors);

        Assert.Contains(
            errors,
            static error => error.Contains("node-displacement", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void ANonFiniteComponentProducesAStructuralError(double invalid)
    {
        var payload = DecodeFixture();
        var pathLength = payload.Transitions.JumpDirections[0].Path.Length;
        var displacements = Enumerable
            .Repeat(ImmutableArray.Create(0.0, 0.0, 0.0), pathLength)
            .ToImmutableArray()
            .SetItem(0, ImmutableArray.Create(invalid, 0.0, 0.0));
        var errors = new List<string>();

        PackageVerificationChecks.ValidateModel(WithNodeDisplacements(payload, displacements), errors);

        Assert.Contains(
            errors,
            static error => error.Contains("node-displacement", StringComparison.Ordinal));
    }

    private static ModelPayload DecodeFixture() =>
        MessagePackSerializer.Deserialize<ModelPayload>(File.ReadAllBytes(
            RepositoryPaths.Combine("tests", "contracts", "packages", "msl-v1", "payloads", "model-1.bin")));

    private static ModelPayload WithNodeDisplacements(
        ModelPayload payload,
        ImmutableArray<ImmutableArray<double>>? displacements)
    {
        var direction = payload.Transitions.JumpDirections[0] with
        {
            NodeDisplacements = displacements,
        };
        return payload with
        {
            Transitions = payload.Transitions with
            {
                JumpDirections = payload.Transitions.JumpDirections.SetItem(0, direction),
            },
        };
    }
}
