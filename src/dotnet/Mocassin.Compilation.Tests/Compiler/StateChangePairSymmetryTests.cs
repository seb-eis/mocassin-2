// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Geometry;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Particles;
using Mocassin.Core.Model.Simulations;
using Mocassin.Core.Model.Structure;
using Mocassin.Core.Model.Transitions;
using Mocassin.Core.Symmetry;
using Mocassin.Core.Units;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.Compilation.Tests.Compiler;

/// <summary>
/// Covers interchangeable stable state-change pairs and explicit reverse-pair compatibility.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class StateChangePairSymmetryTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SinglePairMetropolisCompilesEquivalentToExplicitReversePair(bool sameSite)
    {
        var explicitPair = CreateMetropolisProject(includeReverse: true, sameSite);
        var single = WithSingleStableChange(explicitPair, "O/V");

        var singleResult = new ModelCompiler().Compile(single);
        var explicitResult = new ModelCompiler().Compile(explicitPair);

        Assert.True(
            singleResult.IsSuccess,
            string.Join(Environment.NewLine, singleResult.Diagnostics.Select(static item => item.ToString())));
        Assert.True(
            explicitResult.IsSuccess,
            string.Join(Environment.NewLine, explicitResult.Diagnostics.Select(static item => item.ToString())));
        Assert.Equal(explicitResult.Model!.ModelSignature, singleResult.Model!.ModelSignature);
        Assert.Equal(explicitResult.Model.Transitions.RuleCount, singleResult.Model.Transitions.RuleCount);
        Assert.Equal(explicitResult.Model.Transitions.InverseRuleCount, singleResult.Model.Transitions.InverseRuleCount);
        Assert.True(singleResult.Model.Transitions.RuleCount > 0);
        if (!sameSite)
        {
            Assert.Equal(4, singleResult.Model.Transitions.RuleCount);
            Assert.Equal(2, singleResult.Model.Transitions.InverseRuleCount);
        }

        Assert.Equal(
            singleResult.Model.Transitions.RuleCount,
            singleResult.Model.Transitions.Rules.Select(static rule => rule.RuleGeometryId).Distinct().Count());
    }

    [Fact]
    public void SinglePairMigrationCompilesBothOccupancyDirectionsLikeExplicitPair()
    {
        var explicitPair = CreateMigrationProject(includeReverse: true);
        var single = WithSingleStableChange(explicitPair, "Stable");

        var singleResult = new ModelCompiler().Compile(single);
        var explicitResult = new ModelCompiler().Compile(explicitPair);

        Assert.True(
            singleResult.IsSuccess,
            string.Join(Environment.NewLine, singleResult.Diagnostics.Select(static item => item.ToString())));
        Assert.True(
            explicitResult.IsSuccess,
            string.Join(Environment.NewLine, explicitResult.Diagnostics.Select(static item => item.ToString())));
        Assert.Equal(explicitResult.Model!.ModelSignature, singleResult.Model!.ModelSignature);
        var rules = singleResult.Model.Transitions.Rules;
        Assert.Equal(4, rules.Length);
        Assert.Equal(2, singleResult.Model.Transitions.InverseRuleCount);
        var forward = rules.Where(static rule => !rule.IsInverse).ToArray();
        Assert.Equal(2, forward.Length);
        Assert.NotEqual(forward[0].State0, forward[1].State0);
        Assert.Equal(4, rules.Select(static rule => rule.RuleGeometryId).Distinct().Count());
        Assert.All(rules, rule =>
        {
            Assert.Equal(0UL, (rule.State0 >> 6) & 63UL);
            Assert.NotEqual(0UL, (rule.State1 >> 6) & 63UL);
            Assert.Equal(0UL, (rule.State2 >> 6) & 63UL);
        });
    }

    [Fact]
    public void ExplicitForwardAndReversePairFixtureCompilesWithoutDuplicatesOrAmbiguity()
    {
        var explicitPair = CreateMigrationProject(includeReverse: true);

        var result = new ModelCompiler().Compile(explicitPair);

        Assert.True(
            result.IsSuccess,
            string.Join(Environment.NewLine, result.Diagnostics.Select(static item => item.ToString())));
        Assert.DoesNotContain(result.Diagnostics, static item => item.Code == "CMP004");
        var transitions = result.Model!.Transitions;
        Assert.Equal(4, transitions.RuleCount);
        Assert.Equal(2, transitions.InverseRuleCount);
        Assert.Equal(4, transitions.Rules.Select(static rule => rule.RuleGeometryId).Distinct().Count());
        Assert.All(
            transitions.Rules,
            rule => Assert.Equal(rule.DirectionIndices.Length, rule.DirectionIndices.Distinct().Count()));
    }

    [Fact]
    public void SameSymbolDifferentChargePairMirrorsByParticleIdAndMatchesExplicitPair()
    {
        var explicitPair = CreateChargeStateMetropolisProject(includeReverse: true);
        var single = WithSingleStableChange(explicitPair, "Charge exchange");

        var singleResult = new ModelCompiler().Compile(single);
        var explicitResult = new ModelCompiler().Compile(explicitPair);

        Assert.True(
            singleResult.IsSuccess,
            string.Join(Environment.NewLine, singleResult.Diagnostics.Select(static item => item.ToString())));
        Assert.True(
            explicitResult.IsSuccess,
            string.Join(Environment.NewLine, explicitResult.Diagnostics.Select(static item => item.ToString())));
        Assert.Equal(explicitResult.Model!.ModelSignature, singleResult.Model!.ModelSignature);
        Assert.Equal(4, singleResult.Model.Transitions.RuleCount);
        Assert.Equal(2, singleResult.Model.Transitions.InverseRuleCount);
        Assert.Equal(
            singleResult.Model.Transitions.RuleCount,
            singleResult.Model.Transitions.Rules.Select(static rule => rule.RuleGeometryId).Distinct().Count());
        Assert.Contains(
            singleResult.Model.Transitions.Rules,
            static rule => rule.ChargeTransportVector.X != 0.0
                || rule.ChargeTransportVector.Y != 0.0
                || rule.ChargeTransportVector.Z != 0.0);
    }

    [Fact]
    public void VoidStablePairIsNotMirroredInCompilation()
    {
        var project = CreateVoidPairMigrationProject();

        var result = new ModelCompiler().Compile(project);

        Assert.False(result.IsSuccess);
        Assert.Null(result.Model);
        var diagnostic = Assert.Single(result.Diagnostics, static item => item.Code == "CMP005");
        Assert.Contains("mass", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SelfPairAtSpectatorCompilesWithoutSelfMirror()
    {
        var project = StageTestSupport.WithFirstSimulationTransition(
            await StageTestSupport.LoadProjectAsync("samples/transitions/interstitialcy5.mocprj"),
            kinetic: true);

        var result = new ModelCompiler().Compile(project);

        Assert.True(
            result.IsSuccess,
            string.Join(Environment.NewLine, result.Diagnostics.Select(static item => item.ToString())));
        Assert.Equal(0, result.Model!.Transitions.InverseRuleCount);
        var rule = Assert.Single(result.Model.Transitions.Rules.Where(static candidate => !candidate.IsInverse));
        var spectatorState0 = (rule.State0 >> 12) & 63UL;
        var spectatorState2 = (rule.State2 >> 12) & 63UL;
        Assert.NotEqual(0UL, spectatorState0);
        Assert.Equal(spectatorState0, spectatorState2);
    }

    private static ProjectModel WithSingleStableChange(ProjectModel project, string groupName)
    {
        var group = project.Model.StateChangeGroups.Single(candidate => candidate.Name == groupName);
        var single = group with { StateChangeIds = [group.StateChangeIds[0]] };
        return project with
        {
            Model = project.Model with
            {
                StateChangeGroups =
                [
                    .. project.Model.StateChangeGroups.Select(candidate =>
                        candidate.Id == group.Id ? single : candidate),
                ],
            },
        };
    }

    private static ProjectModel CreateMetropolisProject(bool includeReverse, bool sameSite)
    {
        var oxygen = new Particle(ParticleId.New(), "O2-", "O", new ChargeElementary(-2.0), false);
        var vacancy = new Particle(ParticleId.New(), "Vacancy", "Vc", new ChargeElementary(0.0), true);
        var set = new ParticleSet(ParticleSetId.New(), "O/V", [oxygen.Id, vacancy.Id]);
        var s0 = new CellSite(CellSiteId.New(), "O0", new Fractional3(0.1, 0.1, 0.1), set.Id, SiteStability.Stable);
        var s1 = new CellSite(CellSiteId.New(), "O1", new Fractional3(0.4, 0.2, 0.1), set.Id, SiteStability.Stable);
        var forward = new StateChange(StateChangeId.New(), "O -> vacancy", oxygen.Id, vacancy.Id);
        var reverse = new StateChange(StateChangeId.New(), "vacancy -> O", vacancy.Id, oxygen.Id);
        var changes = includeReverse ? new[] { forward, reverse } : [forward];
        var group = new StateChangeGroup(
            StateChangeGroupId.New(),
            "O/V",
            [.. changes.Select(static change => change.Id)]);
        var chain = new TransitionChain(
            TransitionChainId.New(),
            "Exchange chain",
            TransitionPattern.Metropolis2,
            [group.Id, group.Id],
            [TransitionLinker.Dynamic],
            GeneratesReverse: true);
        var transition = new MetropolisTransition(
            MetropolisTransitionId.New(),
            "Exchange",
            chain.Id,
            s0.Id,
            sameSite ? s0.Id : s1.Id,
            ReverseTransitionId: null);
        var simulation = new MetropolisSimulation
        {
            Id = SimulationId.New(),
            Name = "MMC",
            TransitionIds = [TransitionRef.From(transition.Id)],
        };
        return CreateProject(
            [oxygen, vacancy],
            [set],
            [s0, s1],
            [.. changes],
            [group],
            [chain],
            kineticTransitions: [],
            metropolisTransitions: [transition],
            simulations: [simulation]);
    }

    private static ProjectModel CreateMigrationProject(bool includeReverse)
    {
        var oxygen = new Particle(ParticleId.New(), "O2-", "O", new ChargeElementary(-2.0), false);
        var vacancy = new Particle(ParticleId.New(), "Vacancy", "Vc", new ChargeElementary(0.0), true);
        var set = new ParticleSet(ParticleSetId.New(), "O/V", [oxygen.Id, vacancy.Id]);
        var s0 = new CellSite(CellSiteId.New(), "O0", new Fractional3(0.1, 0.1, 0.1), set.Id, SiteStability.Stable);
        var s1 = new CellSite(CellSiteId.New(), "O1", new Fractional3(0.2, 0.3, 0.1), set.Id, SiteStability.Unstable);
        var s2 = new CellSite(CellSiteId.New(), "O2", new Fractional3(0.4, 0.2, 0.1), set.Id, SiteStability.Stable);
        var forward = new StateChange(StateChangeId.New(), "O -> vacancy", oxygen.Id, vacancy.Id);
        var reverse = new StateChange(StateChangeId.New(), "vacancy -> O", vacancy.Id, oxygen.Id);
        var unstable = new StateChange(StateChangeId.New(), "O -> void", oxygen.Id, ParticleId.Void);
        var stableChanges = includeReverse ? new[] { forward, reverse } : [forward];
        var stableGroup = new StateChangeGroup(
            StateChangeGroupId.New(),
            "Stable",
            [.. stableChanges.Select(static change => change.Id)]);
        var unstableGroup = new StateChangeGroup(StateChangeGroupId.New(), "Unstable", [unstable.Id]);
        var chain = new TransitionChain(
            TransitionChainId.New(),
            "Migration",
            TransitionPattern.Migration3,
            [stableGroup.Id, unstableGroup.Id, stableGroup.Id],
            [TransitionLinker.Dynamic, TransitionLinker.Dynamic],
            GeneratesReverse: true);
        var transition = new KineticTransition(
            KineticTransitionId.New(),
            "Migration",
            chain.Id,
            [s0.Fractional, s1.Fractional, s2.Fractional],
            ReverseTransitionId: null);
        var simulation = new KineticSimulation
        {
            Id = SimulationId.New(),
            Name = "KMC",
            TransitionIds = [TransitionRef.From(transition.Id)],
        };
        return CreateProject(
            [oxygen, vacancy],
            [set],
            [s0, s1, s2],
            [.. stableChanges, unstable],
            [stableGroup, unstableGroup],
            [chain],
            kineticTransitions: [transition],
            metropolisTransitions: [],
            simulations: [simulation]);
    }

    private static ProjectModel CreateChargeStateMetropolisProject(bool includeReverse)
    {
        var aPlus = new Particle(ParticleId.New(), "A+", "A", new ChargeElementary(1.0), false);
        var aNeutral = new Particle(ParticleId.New(), "A0", "A", new ChargeElementary(0.0), false);
        var set = new ParticleSet(ParticleSetId.New(), "A site", [aPlus.Id, aNeutral.Id]);
        var s0 = new CellSite(CellSiteId.New(), "A site 0", new Fractional3(0.1, 0.1, 0.1), set.Id, SiteStability.Stable);
        var s1 = new CellSite(CellSiteId.New(), "A site 1", new Fractional3(0.4, 0.2, 0.1), set.Id, SiteStability.Stable);
        var forward = new StateChange(StateChangeId.New(), "A+ -> A0", aPlus.Id, aNeutral.Id);
        var reverse = new StateChange(StateChangeId.New(), "A0 -> A+", aNeutral.Id, aPlus.Id);
        var changes = includeReverse ? new[] { forward, reverse } : [forward];
        var group = new StateChangeGroup(
            StateChangeGroupId.New(),
            "Charge exchange",
            [.. changes.Select(static change => change.Id)]);
        var chain = new TransitionChain(
            TransitionChainId.New(),
            "Charge exchange chain",
            TransitionPattern.Metropolis2,
            [group.Id, group.Id],
            [TransitionLinker.Dynamic],
            GeneratesReverse: true);
        var transition = new MetropolisTransition(
            MetropolisTransitionId.New(),
            "Charge exchange",
            chain.Id,
            s0.Id,
            s1.Id,
            ReverseTransitionId: null);
        var simulation = new MetropolisSimulation
        {
            Id = SimulationId.New(),
            Name = "MMC",
            TransitionIds = [TransitionRef.From(transition.Id)],
        };
        return CreateProject(
            [aPlus, aNeutral],
            [set],
            [s0, s1],
            [.. changes],
            [group],
            [chain],
            kineticTransitions: [],
            metropolisTransitions: [transition],
            simulations: [simulation]);
    }

    private static ProjectModel CreateVoidPairMigrationProject()
    {
        var oxygen = new Particle(ParticleId.New(), "O2-", "O", new ChargeElementary(-2.0), false);
        var vacancy = new Particle(ParticleId.New(), "Vacancy", "Vc", new ChargeElementary(0.0), true);
        var set = new ParticleSet(ParticleSetId.New(), "O/V", [oxygen.Id, vacancy.Id]);
        var s0 = new CellSite(CellSiteId.New(), "O0", new Fractional3(0.1, 0.1, 0.1), set.Id, SiteStability.Stable);
        var s1 = new CellSite(CellSiteId.New(), "O1", new Fractional3(0.2, 0.3, 0.1), set.Id, SiteStability.Unstable);
        var s2 = new CellSite(CellSiteId.New(), "O2", new Fractional3(0.4, 0.2, 0.1), set.Id, SiteStability.Stable);
        var voidToVacancy = new StateChange(
            StateChangeId.New(),
            "void -> vacancy",
            ParticleId.Void,
            vacancy.Id);
        var unstable = new StateChange(StateChangeId.New(), "O -> void", oxygen.Id, ParticleId.Void);
        var stableGroup = new StateChangeGroup(
            StateChangeGroupId.New(),
            "Void stable",
            [voidToVacancy.Id]);
        var unstableGroup = new StateChangeGroup(StateChangeGroupId.New(), "Unstable", [unstable.Id]);
        var chain = new TransitionChain(
            TransitionChainId.New(),
            "Void migration",
            TransitionPattern.Migration3,
            [stableGroup.Id, unstableGroup.Id, stableGroup.Id],
            [TransitionLinker.Dynamic, TransitionLinker.Dynamic],
            GeneratesReverse: true);
        var forwardId = KineticTransitionId.New();
        var reverseId = KineticTransitionId.New();
        var forward = new KineticTransition(
            forwardId,
            "Void migration",
            chain.Id,
            [s0.Fractional, s1.Fractional, s2.Fractional],
            reverseId);
        var reverse = new KineticTransition(
            reverseId,
            "Void migration reverse",
            chain.Id,
            [s0.Fractional, s1.Fractional, s2.Fractional],
            forwardId);
        var simulation = new KineticSimulation
        {
            Id = SimulationId.New(),
            Name = "KMC",
            TransitionIds = [TransitionRef.From(forwardId)],
        };
        return CreateProject(
            [oxygen, vacancy],
            [set],
            [s0, s1, s2],
            [voidToVacancy, unstable],
            [stableGroup, unstableGroup],
            [chain],
            kineticTransitions: [forward, reverse],
            metropolisTransitions: [],
            simulations: [simulation]);
    }

    private static ProjectModel CreateProject(
        ImmutableArray<Particle> particles,
        ImmutableArray<ParticleSet> sets,
        ImmutableArray<CellSite> sites,
        ImmutableArray<StateChange> stateChanges,
        ImmutableArray<StateChangeGroup> groups,
        ImmutableArray<TransitionChain> chains,
        ImmutableArray<KineticTransition> kineticTransitions,
        ImmutableArray<MetropolisTransition> metropolisTransitions,
        ImmutableArray<Simulation> simulations) => new(
        schema: null,
        schemaVersion: Core.Project.ProjectSchema.CurrentVersion,
        metadata: new Core.Project.ProjectMetadata(
            Guid.NewGuid(),
            new string('0', 64),
            "state-change pair symmetry test",
            Description: null,
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UnixEpoch),
        model: ModelDefinition.Empty with
        {
            Particles = particles,
            ParticleSets = sets,
            Structure = StructureModel.Default with
            {
                SpaceGroup = new SpaceGroupRef(1, AxisSetting.None, OriginChoice.None),
                Cell = new CellParameters(
                    new LengthAngstrom(5.0),
                    new LengthAngstrom(5.0),
                    new LengthAngstrom(5.0),
                    new AngleDegrees(90.0),
                    new AngleDegrees(90.0),
                    new AngleDegrees(90.0)),
                Sites = sites,
            },
            StateChanges = stateChanges,
            StateChangeGroups = groups,
            Chains = chains,
            KineticTransitions = kineticTransitions,
            MetropolisTransitions = metropolisTransitions,
            Simulations = simulations,
            StableEnvironment = new Core.Model.Energy.StableEnvironment(new LengthAngstrom(2.0), []),
        },
        parameterizations: [],
        jobTemplates: [],
        buildTemplates: [],
        viewSettings: ViewSettings.Default);
}
