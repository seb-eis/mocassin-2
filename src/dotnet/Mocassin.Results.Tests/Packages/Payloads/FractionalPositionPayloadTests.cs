// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using MessagePack;
using Mocassin.Contracts.Packages;
using Mocassin.Results.Packages.Internal;

namespace Mocassin.Results.Tests.Packages.Payloads;

/// <summary>
/// Verifies the optional canonical <c>structure.positions[].fractional</c> coordinates in model verification.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class FractionalPositionPayloadTests
{
    [Fact]
    public void NonCanonicalFractionalCoordinateProducesAValidationError()
    {
        var payload = DecodeFixture();
        foreach (var invalid in new[] { -0.1, 1.0, 1.5 })
        {
            var position = payload.Structure.Positions[0] with
            {
                Fractional = ImmutableArray.Create(invalid, 0.2, 0.3),
            };
            var mutated = payload with
            {
                Structure = payload.Structure with
                {
                    Positions = payload.Structure.Positions.SetItem(0, position),
                },
            };
            var errors = new List<string>();

            PackageVerificationChecks.ValidateModel(mutated, errors);

            Assert.Contains(
                errors,
                static error => error.Contains("fractional", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void ExplicitNullFractionalRemainsValid()
    {
        var payload = DecodeFixture();
        var position = payload.Structure.Positions[0] with { Fractional = null };
        var mutated = payload with
        {
            Structure = payload.Structure with
            {
                Positions = payload.Structure.Positions.SetItem(0, position),
            },
        };
        var errors = new List<string>();

        PackageVerificationChecks.ValidateModel(mutated, errors);

        Assert.Empty(errors);
    }

    private static ModelPayload DecodeFixture() =>
        MessagePackSerializer.Deserialize<ModelPayload>(File.ReadAllBytes(
            RepositoryPaths.Combine("tests", "contracts", "packages", "msl-v1", "payloads", "model-1.bin")));
}
