// SPDX-License-Identifier: MIT

using Microsoft.Data.Sqlite;
using Mocassin.Packages.SimulationPackage.Payloads;

namespace Mocassin.Packages.Tests.SimulationPackage;

/// <summary>
/// Verifies the additive optional P1 fractional coordinates on <c>structure.positions</c>.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class FractionalPositionPayloadTests
{
    [Fact]
    public async Task CurrentWriterEmitsFiniteFractionalCoordinatesForEveryPosition()
    {
        var path = RepositoryPaths.Combine("tests", "contracts", "packages", "msl-v1", "ceria-temperature-sweep.msl");
        var payload = await ReadModelPayloadAsync(path);
        var decoded = PayloadEncoder.DecodeModel(payload);

        Assert.NotEmpty(decoded.Structure.Positions);
        Assert.All(decoded.Structure.Positions, static position =>
        {
            Assert.NotNull(position.Fractional);
            Assert.Equal(3, position.Fractional!.Value.Length);
            Assert.All(position.Fractional.Value, static value => Assert.True(double.IsFinite(value)));
        });
        Assert.Equal(
            "92cf375eb1cc9bf6efaac33430fa3d44660ad8a7b355d3976441ce7c1d683e60",
            decoded.ModelSignature);
    }

    [Fact]
    public async Task PreChangePackageWithoutFractionalStillReads()
    {
        var path = RepositoryPaths.Combine(
            "tests",
            "contracts",
            "packages",
            "amend-1-net10",
            "ceria-temperature-sweep.msl");
        var payload = await ReadModelPayloadAsync(path);
        var decoded = PayloadEncoder.DecodeModel(payload);

        Assert.NotEmpty(decoded.Structure.Positions);
        Assert.All(decoded.Structure.Positions, static position => Assert.Null(position.Fractional));
        Assert.Equal(
            "92cf375eb1cc9bf6efaac33430fa3d44660ad8a7b355d3976441ce7c1d683e60",
            decoded.ModelSignature);
    }

    [Fact]
    public void PositionPayloadRemainsSourceCompatibleWithFourArgumentConstruction()
    {
        var position = new Mocassin.Contracts.Packages.PositionPayload(
            [0, 0, 0, 0],
            0,
            true,
            [0, 1]);
        Assert.Null(position.Fractional);
    }

    private static async Task<byte[]> ReadModelPayloadAsync(string path)
    {
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT payload FROM models LIMIT 1;";
        return (byte[])(await command.ExecuteScalarAsync())!;
    }
}
