// SPDX-License-Identifier: MIT

using Mocassin.Compilation.Compiler;
using Mocassin.Compilation.Transitions;
using Mocassin.Contracts.Packages;
using Mocassin.Core.Geometry;
using Mocassin.Core.Project;
using Mocassin.Packages.Parameterization;
using Mocassin.Packages.SimulationPackage;
using Mocassin.Packages.SimulationPackage.Payloads;
using Mocassin.Packages.Tests.Parameterization;
using Mocassin.Packages.Tests.SimulationPackage.TestSupport;

namespace Mocassin.Packages.Tests.SimulationPackage;

/// <summary>
/// Verifies the writer rejects absent or malformed node-displacement geometry instead of emitting a package
/// that the verifier or solver rejects.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class TransitionPayloadMapperTests
{
    [Fact]
    public void ValidCompiledDirectionsMapNodeDisplacements()
    {
        var (_, _, applied) = LoadApplied();

        var payload = TransitionPayloadMapper.Map(
            applied.CompiledModel.Transitions,
            applied.Values,
            applied.CompiledModel.Particles.Count);

        Assert.NotEmpty(payload.JumpDirections);
        Assert.All(payload.JumpDirections, direction =>
        {
            Assert.NotNull(direction.NodeDisplacements);
            Assert.Equal(direction.Path.Length, direction.NodeDisplacements!.Value.Length);
            Assert.All(direction.NodeDisplacements.Value, static displacement =>
            {
                Assert.Equal(3, displacement.Length);
                Assert.All(displacement, static component => Assert.True(double.IsFinite(component)));
            });
        });
    }

    [Fact]
    public void MissingNodeDisplacementsAreRejectedByTheMapper()
    {
        var (_, _, applied) = LoadApplied();
        var invalid = WithFirstDirection(applied, static direction =>
            direction with { NodeDisplacements = default });

        var exception = Assert.Throws<InvalidOperationException>(() => Map(invalid));

        Assert.Contains("node-displacement", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LengthMismatchIsRejectedByTheMapper()
    {
        var (_, _, applied) = LoadApplied();
        var invalid = WithFirstDirection(applied, static direction =>
            direction with { NodeDisplacements = [.. direction.NodeDisplacements, Fractional3.Zero] });

        var exception = Assert.Throws<InvalidOperationException>(() => Map(invalid));

        Assert.Contains("node-displacement", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void NonFiniteNodeDisplacementsAreRejectedByTheMapper()
    {
        var (_, _, applied) = LoadApplied();
        var invalid = WithFirstDirection(applied, static direction =>
            direction with
            {
                NodeDisplacements = direction.NodeDisplacements.SetItem(
                    0,
                    new Fractional3(double.NaN, 0.0, 0.0)),
            });

        var exception = Assert.Throws<InvalidOperationException>(() => Map(invalid));

        Assert.Contains("node-displacement", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("length")]
    [InlineData("non-finite")]
    public async Task InvalidHandBuiltModelCannotProduceAPackage(string invalidKind)
    {
        var (project, _, applied) = LoadApplied();
        var invalid = WithFirstDirection(
            applied,
            invalidKind switch
            {
                "missing" => static direction => direction with { NodeDisplacements = default },
                "length" => static direction =>
                    direction with { NodeDisplacements = [.. direction.NodeDisplacements, Fractional3.Zero] },
                "non-finite" => static direction => direction with
                {
                    NodeDisplacements = direction.NodeDisplacements.SetItem(
                        0,
                        new Fractional3(double.PositiveInfinity, 0.0, 0.0)),
                },
                _ => throw new ArgumentOutOfRangeException(nameof(invalidKind), invalidKind, null),
            });
        using var temp = new TemporaryDirectory();
        var target = temp.Combine("invalid.mappers.msl");
        var writer = SimulationPackageWriter.Create(
            new PackageBuildRequest(
                target,
                project.Metadata.ProjectId,
                "all",
                DateTimeOffset.UnixEpoch),
            new PackageBuildOptions());
        await using (writer)
        {
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                () => writer.WriteModelAsync(invalid));
            Assert.Contains("node-displacement", exception.Message, StringComparison.OrdinalIgnoreCase);
        }

        Assert.False(File.Exists(target));
    }

    private static TransitionPayload Map(ParameterizedModel model) =>
        TransitionPayloadMapper.Map(
            model.CompiledModel.Transitions,
            model.Values,
            model.CompiledModel.Particles.Count);

    private static (Project Project, CompiledModel Compiled, ParameterizedModel Applied) LoadApplied()
    {
        var (project, compiled) = ParameterizationTestSupport.LoadAndCompile(ParameterizationTestSupport.CeriaKmc);
        var result = new ParameterizationService().Apply(project, compiled);
        Assert.True(
            result.IsSuccess,
            string.Join(Environment.NewLine, result.Diagnostics.Select(static item => item.ToString())));
        return (project, compiled, result.Model!);
    }

    private static ParameterizedModel WithFirstDirection(
        ParameterizedModel applied,
        Func<CompiledJumpDirection, CompiledJumpDirection> mutate)
    {
        var transitions = applied.CompiledModel.Transitions;
        Assert.NotEmpty(transitions.Directions);
        var mutated = transitions with
        {
            Directions = transitions.Directions.SetItem(0, mutate(transitions.Directions[0])),
        };
        var compiled = applied.CompiledModel with { Transitions = mutated };
        return applied with { CompiledModel = compiled };
    }
}
