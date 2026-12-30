// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Compilation.Transitions;
using Mocassin.Core.Model.Transitions;

namespace Mocassin.Compilation.Tests.Compiler;

/// <summary>
/// Covers direction expansion, state triplets, conservation, and inverse rules.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class TransitionCompilationTests
{
    [Fact]
    public async Task CeriaKineticMigrationCompilesForwardAndInverseRules()
    {
        var project = StageTestSupport.WithFirstSimulationTransition(
            await StageTestSupport.LoadProjectAsync("samples/simulations/ceria-kmc.mocprj"),
            kinetic: true);

        var (context, diagnostics) = StageTestSupport.Run(project, StageTestSupport.RuleStages());

        Assert.Empty(diagnostics.Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        var transitions = Assert.IsType<CompiledTransitionModel>(context.Transitions);
        var collection = Assert.Single(transitions.Collections);
        Assert.Equal(Core.Model.Simulations.SimulationKind.Kmc, collection.Kind);
        Assert.NotEmpty(collection.DirectionIndices);
        Assert.NotEmpty(collection.RuleIndices);
        Assert.Equal(2, transitions.DirectionCount);
        Assert.Contains(transitions.Directions, static direction => direction.IsInverse);
        Assert.Equal(2, transitions.RuleCount);
        Assert.Equal(2, transitions.Rules.Select(static rule => rule.State0).Distinct().Count());
        Assert.All(transitions.Rules, rule =>
        {
            Assert.Equal(3, transitions.GetCollectionNodeCount(rule.CollectionIndex));
            Assert.Equal(CompiledJumpRule.DefaultFrequencyHz, rule.FrequencyHz);
            Assert.Null(rule.StaticCorrection);
            Assert.Equal(0UL, (rule.State1 >> 0) & 63UL);
            Assert.Equal(0UL, (rule.State1 >> 12) & 63UL);
            Assert.NotEqual(0UL, (rule.State1 >> 6) & 63UL);
        });
    }

    [Fact]
    public async Task MetropolisExchangeCompilesForwardAndInverseRulesWithoutState1()
    {
        var project = StageTestSupport.WithFirstSimulationTransition(
            await StageTestSupport.LoadProjectAsync("samples/simulations/ceria-mmc.mocprj"),
            kinetic: false);

        var (context, diagnostics) = StageTestSupport.Run(project, StageTestSupport.RuleStages());

        Assert.Empty(diagnostics.Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        var transitions = Assert.IsType<CompiledTransitionModel>(context.Transitions);
        Assert.Equal(Core.Model.Simulations.SimulationKind.Mmc, transitions.Collections[0].Kind);
        Assert.Contains(transitions.Directions, static direction => direction.IsInverse);
        Assert.All(transitions.Rules, rule => Assert.Equal(0UL, rule.State1));
        Assert.All(transitions.Rules, rule => Assert.Equal(2, transitions.GetCollectionNodeCount(rule.CollectionIndex)));
    }

    [Fact]
    public async Task EveryCollectionHasUniqueState0RulesAndMatchingDirectionArrays()
    {
        var project = StageTestSupport.WithFirstSimulationTransition(
            await StageTestSupport.LoadProjectAsync("samples/simulations/ceria-kmc.mocprj"),
            kinetic: true);

        var (context, diagnostics) = StageTestSupport.Run(project, StageTestSupport.RuleStages());

        Assert.Empty(diagnostics.Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        var transitions = Assert.IsType<CompiledTransitionModel>(context.Transitions);
        Assert.Equal(
            transitions.Rules.Length,
            transitions.Rules.Select(static rule => (rule.CollectionIndex, rule.State0)).Distinct().Count());
        Assert.All(transitions.Collections, collection =>
        {
            Assert.All(
                collection.DirectionIndices,
                index => Assert.Equal(collection.Index, transitions.Directions[index].CollectionIndex));
            Assert.All(
                collection.RuleIndices,
                index => Assert.Equal(collection.Index, transitions.Rules[index].CollectionIndex));
        });
    }
}

/// <summary>
/// Covers the corrected vehicle and interstitialcy samples.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ComplexMechanismTests
{
    [Fact]
    public async Task CorrectedVehicleCompilesUnidirectionalRules()
    {
        var project = StageTestSupport.WithFirstSimulationTransition(
            await StageTestSupport.LoadProjectAsync("samples/transitions/vehicle5.mocprj"),
            kinetic: true);

        var result = new ModelCompiler().Compile(project);

        Assert.True(result.IsSuccess, string.Join(Environment.NewLine, result.Diagnostics.Select(static item => item.ToString())));
        Assert.NotEmpty(result.Model!.Transitions.Rules);
        Assert.Equal(0, result.Model.Transitions.InverseRuleCount);
    }

    [Fact]
    public async Task CorrectedInterstitialcyCompilesWithASpectatorCentre()
    {
        var project = StageTestSupport.WithFirstSimulationTransition(
            await StageTestSupport.LoadProjectAsync("samples/transitions/interstitialcy5.mocprj"),
            kinetic: true);

        var result = new ModelCompiler().Compile(project);

        Assert.True(result.IsSuccess, string.Join(Environment.NewLine, result.Diagnostics.Select(static item => item.ToString())));
        Assert.NotEmpty(result.Model!.Transitions.Rules);
        Assert.Equal(0, result.Model.Transitions.InverseRuleCount);
        Assert.Equal("aa43b3c27556f4bdc3eb3f18e6b3f3608775e8ac916042c04998db8c382d07d6", result.Model.ModelSignature);
        var rule = Assert.Single(result.Model.Transitions.Rules);
        var direction = Assert.Single(result.Model.Transitions.Directions);
        Assert.Equal(0.2, direction.Movement[2].A, 12);
        var transport = StageTestSupport.TransportVector(result.Model, rule, direction);
        Assert.Equal(-4.0, transport.X, 12);
        Assert.Equal(0.0, transport.Y, 12);
        Assert.Equal(0.0, transport.Z, 12);
    }
}

/// <summary>
/// Pins the vehicle charge-transport result for the neutral A+/B- sample.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class VehicleChargeTransportTests
{
    [Fact]
    public async Task NeutralVehiclePairHasZeroNetChargeTransport()
    {
        var project = StageTestSupport.WithFirstSimulationTransition(
            await StageTestSupport.LoadProjectAsync("samples/transitions/vehicle5.mocprj"),
            kinetic: true);

        var result = new ModelCompiler().Compile(project);

        Assert.True(result.IsSuccess);
        var rule = Assert.Single(result.Model!.Transitions.Rules);
        var movement = Assert.Single(result.Model.Transitions.Directions).Movement;
        var transport = StageTestSupport.TransportVector(
            result.Model,
            rule,
            Assert.Single(result.Model.Transitions.Directions));
        Assert.Equal(0.0, transport.X);
        Assert.Equal(0.0, transport.Y);
        Assert.Equal(0.0, transport.Z);
        Assert.Equal(0.2, movement[0].A, 12);
        Assert.Equal(0.2, movement[3].A, 12);
        Assert.Equal(-0.2, movement[1].A, 12);
        Assert.Equal(-0.2, movement[4].A, 12);
        Assert.Equal<byte>([1, 0, 2, 4, 3], [.. rule.MobileTrackerOrder]);
    }
}

/// <summary>
/// Pins the spectator movement for the interstitialcy sample.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class SpectatorMovementTests
{
    [Fact]
    public async Task InteriorStableSpectatorStillMovesPhysically()
    {
        var project = StageTestSupport.WithFirstSimulationTransition(
            await StageTestSupport.LoadProjectAsync("samples/transitions/interstitialcy5.mocprj"),
            kinetic: true);

        var result = new ModelCompiler().Compile(project);

        Assert.True(result.IsSuccess);
        var rule = Assert.Single(result.Model!.Transitions.Rules);
        var movement = Assert.Single(result.Model.Transitions.Directions).Movement;
        Assert.Equal(0.2, movement[0].A, 12);
        Assert.Equal(0.2, movement[2].A, 12);
        Assert.Equal(-0.4, movement[4].A, 12);
        Assert.NotEqual((byte)0xFF, rule.TrackerOrder[2]);
        Assert.Equal(rule.TrackerOrder[0], rule.TrackerOrder[2]);
        // Movement pairs (0,2), (2,4): old 0 -> new 2, old 2 -> new 4, old 4 -> new 0.
        Assert.Equal<byte>([2, 1, 4, 3, 0], [.. rule.MobileTrackerOrder]);
    }
}

/// <summary>
/// Covers translation-equivalent starts in a centered space-group setting.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class EquivalentStartCompilationTests
{
    [Fact]
    public async Task CenteredGroupMergesTranslationEquivalentStartsAndMapsEveryBucket()
    {
        var project = await StageTestSupport.LoadProjectAsync("samples/simulations/centered-exchange.mocprj");

        var result = new ModelCompiler().Compile(project);

        Assert.True(result.IsSuccess, string.Join(Environment.NewLine, result.Diagnostics.Select(static item => item.ToString())));
        var transitions = result.Model!.Transitions;

        // Four C-centering images for each of the two reference sites.
        Assert.Equal(8, transitions.PositionCount);

        // Two rotational variants per direction sense. The two centering images of each variant are merged,
        // so the compiler emits two forward and two inverse directions instead of one per image.
        Assert.Equal(4, transitions.DirectionCount);
        Assert.Equal(2, transitions.Directions.Count(static direction => !direction.IsInverse));
        Assert.Equal(2, transitions.RuleCount);

        foreach (var direction in transitions.Directions)
        {
            Assert.Equal(2, direction.EquivalentStartPositions.Length);
            Assert.Equal(
                direction.EquivalentStartPositions.Length,
                direction.EquivalentStartPositions.Distinct().Count());
            Assert.Contains(direction.PositionId, direction.EquivalentStartPositions);
        }

        // The two forward variants are genuinely different paths and must not be merged by the translation
        // reduction.
        var forward = transitions.Directions.Where(static direction => !direction.IsInverse).ToArray();
        Assert.Equal(2, forward.Select(static direction => direction.ObjectId).Distinct().Count());
        Assert.NotEqual(forward[0].Movement[0].C, forward[1].Movement[0].C);

        // The encoded jump_mapping must place at least one direction in a bucket whose position is not the
        // direction's representative position_id. This is the property Step 13/16 consume.
        var crossBucket = CrossBucketMappings(transitions);
        Assert.NotEmpty(crossBucket);

        // Every equivalent start bucket carries the direction for each mobile particle with a rule.
        foreach (var direction in transitions.Directions)
        {
            foreach (var start in direction.EquivalentStartPositions)
            {
                for (var particle = 1; particle < transitions.ParticleCount; particle++)
                {
                    var bucket = (start * transitions.ParticleCount) + particle;
                    Assert.True(
                        transitions.JumpCounts[bucket] > 0,
                        $"Direction {direction.Index} is missing from bucket (position {start}, particle {particle}).");
                    var mapped = Enumerable.Range(0, transitions.JumpCounts[bucket])
                        .Select(slot => transitions.JumpMappings[transitions.JumpOffsets[bucket] + slot])
                        .ToArray();
                    Assert.Contains(direction.Index, mapped);
                }
            }
        }
    }

    [Fact]
    public async Task SingleStartDirectionKeepsTheEmptyEquivalentStartRepresentation()
    {
        var project = await StageTestSupport.LoadProjectAsync("samples/simulations/ceria-kmc.mocprj");

        var result = new ModelCompiler().Compile(project);

        Assert.True(result.IsSuccess, string.Join(Environment.NewLine, result.Diagnostics.Select(static item => item.ToString())));
        Assert.All(
            result.Model!.Transitions.Directions,
            static direction => Assert.Empty(direction.EquivalentStartPositions));
    }

    private static (int Position, int Direction)[] CrossBucketMappings(CompiledTransitionModel transitions)
    {
        var mappings = new List<(int Position, int Direction)>();
        for (var bucket = 0; bucket < transitions.JumpCounts.Length; bucket++)
        {
            var position = bucket / transitions.ParticleCount;
            for (var slot = 0; slot < transitions.JumpCounts[bucket]; slot++)
            {
                var direction = transitions.JumpMappings[transitions.JumpOffsets[bucket] + slot];
                if (transitions.Directions[direction].PositionId != position)
                {
                    mappings.Add((position, direction));
                }
            }
        }

        return [.. mappings];
    }
}

/// <summary>
/// Covers explicit reverse transitions compiled alongside their forward partner.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ExplicitReverseCompilationTests
{
    [Theory]
    [InlineData("samples/transitions/vehicle5.mocprj")]
    [InlineData("samples/transitions/interstitialcy5.mocprj")]
    public async Task ForwardAndReverseTransitionsCompileInOneProject(string sample)
    {
        var loaded = await StageTestSupport.LoadProjectAsync(sample);
        var transitions = loaded.Model.KineticTransitions
            .Select(static transition => Core.Model.Transitions.TransitionRef.From(transition.Id))
            .ToArray();
        var project = StageTestSupport.WithSimulationTransitions(loaded, transitions);

        var result = new ModelCompiler().Compile(project);

        Assert.True(result.IsSuccess, string.Join(Environment.NewLine, result.Diagnostics.Select(static item => item.ToString())));
        Assert.Equal(2, result.Model!.Transitions.CollectionCount);
        Assert.Equal(0, result.Model.Transitions.InverseRuleCount);
        Assert.All(result.Model.Transitions.Collections, collection => Assert.NotEmpty(collection.DirectionIndices));
        Assert.All(result.Model.Transitions.Collections, collection => Assert.NotEmpty(collection.RuleIndices));
    }
}

/// <summary>
/// Pins the compiled mobile-tracker identity permutation against the actual rule state flow.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class MobileTrackerOrderCompilationTests
{
    [Fact]
    public async Task ExplicitReverseInterstitialcyUsesTheReverseFlowPermutation()
    {
        var (forward, reverse) = await AssertExplicitReverseOrders(
            "samples/transitions/interstitialcy5.mocprj",
            "Interstitialcy forward",
            "Interstitialcy reverse",
            [2, 1, 4, 3, 0],
            [4, 1, 0, 3, 2]);
        Assert.Equal(0.2, forward.Direction.Movement[0].A, 12);
        Assert.Equal(0.2, forward.Direction.Movement[2].A, 12);
        Assert.Equal(-0.4, forward.Direction.Movement[4].A, 12);
        Assert.Equal(0.4, reverse.Direction.Movement[0].A, 12);
        Assert.Equal(-0.2, reverse.Direction.Movement[2].A, 12);
        Assert.Equal(-0.2, reverse.Direction.Movement[4].A, 12);
    }

    [Fact]
    public async Task ExplicitReverseVehicleUsesItsSelfInverseFlowPermutation()
    {
        await AssertExplicitReverseOrders(
            "samples/transitions/vehicle5.mocprj",
            "Vehicle forward",
            "Vehicle reverse",
            [1, 0, 2, 4, 3],
            [1, 0, 2, 4, 3]);
    }

    [Fact]
    public async Task CustomChainWithSpectatorUsesTheStateFlowPermutationInBothDirections()
    {
        await AssertExplicitReverseOrders(
            "samples/transitions/interstitialcy5.mocprj",
            "Interstitialcy forward",
            "Interstitialcy reverse",
            [2, 1, 4, 3, 0],
            [4, 1, 0, 3, 2],
            asCustomChain: true);
    }

    [Fact]
    public async Task PolaronChargeStateExchangeHasZeroMovementAndSwapsParticleIdentities()
    {
        var project = StageTestSupport.WithFirstSimulationTransition(
            await StageTestSupport.LoadProjectAsync("samples/transitions/polaron-hop.mocprj"),
            kinetic: false);

        var result = new ModelCompiler().Compile(project);

        Assert.True(result.IsSuccess, string.Join(Environment.NewLine, result.Diagnostics.Select(static item => item.ToString())));
        Assert.NotEmpty(result.Model!.Transitions.Rules);
        Assert.All(result.Model.Transitions.Rules, static rule =>
        {
            // Ce3+ and Ce4+ share symbol Ce but exchange sites, so the exact particle ids swap identities.
            Assert.Equal<byte>([1, 0], [.. rule.MobileTrackerOrder]);
        });
        Assert.All(result.Model.Transitions.Directions, static direction =>
        {
            Assert.All(
                direction.Movement,
                static movement => Assert.Equal(new Core.Geometry.Fractional3(0.0, 0.0, 0.0), movement));
            Assert.Equal(2, direction.NodeDisplacements.Length);
            Assert.NotEqual(
                Core.Geometry.Fractional3.Zero,
                direction.NodeDisplacements[1]);
        });
    }

    private static async Task<(CompiledRuleDirection Forward, CompiledRuleDirection Reverse)> AssertExplicitReverseOrders(
        string sample,
        string forwardName,
        string reverseName,
        ImmutableArray<byte> expectedForward,
        ImmutableArray<byte> expectedReverse,
        bool asCustomChain = false)
    {
        var project = await StageTestSupport.LoadProjectAsync(sample);
        if (asCustomChain)
        {
            var chains = project.Model.Chains
                .Select(static chain => chain with { Pattern = TransitionPattern.Custom })
                .ToImmutableArray();
            project = project with { Model = project.Model with { Chains = chains } };
        }

        var forward = project.Model.KineticTransitions.Single(transition => transition.Name == forwardName);
        var reverse = project.Model.KineticTransitions.Single(transition => transition.Name == reverseName);
        project = StageTestSupport.WithSimulationTransitions(
            project,
            TransitionRef.From(forward.Id),
            TransitionRef.From(reverse.Id));

        var result = new ModelCompiler().Compile(project);
        Assert.True(result.IsSuccess, string.Join(Environment.NewLine, result.Diagnostics.Select(static item => item.ToString())));
        var transitions = result.Model!.Transitions;
        Assert.Equal(2, transitions.CollectionCount);
        var forwardRule = AssertCollectionOrder(transitions, forward.Id.Value, expectedForward, out var forwardDirection);
        var reverseRule = AssertCollectionOrder(transitions, reverse.Id.Value, expectedReverse, out var reverseDirection);
        return (
            new CompiledRuleDirection(forwardRule, forwardDirection),
            new CompiledRuleDirection(reverseRule, reverseDirection));
    }

    private readonly record struct CompiledRuleDirection(
        CompiledJumpRule Rule,
        CompiledJumpDirection Direction);

    private static CompiledJumpRule AssertCollectionOrder(
        CompiledTransitionModel transitions,
        Guid transitionId,
        ImmutableArray<byte> expected,
        out CompiledJumpDirection direction)
    {
        var collection = transitions.Collections.Single(candidate => candidate.Transition.Id == transitionId);
        var rule = Assert.Single(transitions.Rules.Where(candidate => candidate.CollectionIndex == collection.Index));
        var directions = transitions.Directions.Where(candidate => candidate.CollectionIndex == collection.Index).ToArray();
        Assert.NotEmpty(directions);
        direction = directions[0];
        Assert.Equal<byte>([.. expected], [.. rule.MobileTrackerOrder]);
        return rule;
    }
}
