// SPDX-License-Identifier: MIT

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
/// Covers the abstract-rule/materialized-direction split for symmetry-expanded rotational directions.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class TransitionDirectionSplitTests
{
    [Fact]
    public async Task Sg225CeriaUserGuideCompilesTwoAbstractRulesAndTwelveDirections()
    {
        var project = await StageTestSupport.LoadProjectAsync("samples/ceria/ceria-sg225.mocprj");

        var result = new ModelCompiler().Compile(project);

        Assert.True(
            result.IsSuccess,
            string.Join(Environment.NewLine, result.Diagnostics.Select(static item => item.ToString())));
        Assert.DoesNotContain(result.Diagnostics, static diagnostic => diagnostic.Code == "CMP004");
        var transitions = result.Model!.Transitions;
        var collection = Assert.Single(transitions.Collections);
        Assert.Equal(12, transitions.DirectionCount);
        Assert.Equal(2, transitions.RuleCount);
        Assert.Equal(12, collection.DirectionIndices.Length);
        Assert.Equal(2, collection.RuleIndices.Length);
        Assert.Equal(
            transitions.Rules.Length,
            transitions.Rules.Select(static rule => (rule.CollectionIndex, rule.State0)).Distinct().Count());

        // Rotational directions from one start position share the same abstract rule but carry different
        // direction geometry.
        var sharedStart = transitions.Directions
            .GroupBy(static direction => direction.PositionId)
            .Where(static group => group.Count() > 1)
            .ToArray();
        Assert.NotEmpty(sharedStart);
        Assert.Contains(
            sharedStart,
            group => group.Any(static direction => direction.NodeDisplacements.Any(static value => value.A != 0.0))
                && group.Any(static direction => direction.NodeDisplacements.Any(static value => value.A == 0.0)));

        foreach (var rule in transitions.Rules)
        {
            var transports = transitions.Directions
                .Select(direction => StageTestSupport.TransportVector(result.Model, rule, direction))
                .ToArray();
            Assert.Contains(transports, static value => Math.Abs(value.X) > 1e-9);
            Assert.Contains(transports, static value => Math.Abs(value.Y) > 1e-9);
            Assert.Contains(transports, static value => Math.Abs(value.Z) > 1e-9);
            Assert.Contains(transports, static value => Math.Abs(value.X) > 1e-9 && Math.Abs(value.Y) < 1e-9);
            Assert.Contains(transports, static value => Math.Abs(value.X) < 1e-9 && Math.Abs(value.Y) > 1e-9);
            Assert.Contains(transports, static value => Math.Abs(value.X) < 1e-9 && Math.Abs(value.Z) > 1e-9);
        }

        var repeated = new ModelCompiler().Compile(project);
        Assert.True(repeated.IsSuccess);
        Assert.Equal(result.Model.ModelSignature, repeated.Model!.ModelSignature);
    }

    [Fact]
    public void OrthorhombicPmmmRotationalDirectionsShareOneStartAndState0()
    {
        var project = CreateOrthorhombicMigrationProject();

        var result = new ModelCompiler().Compile(project);

        Assert.True(
            result.IsSuccess,
            string.Join(Environment.NewLine, result.Diagnostics.Select(static item => item.ToString())));
        Assert.DoesNotContain(result.Diagnostics, static diagnostic => diagnostic.Code == "CMP004");
        var transitions = result.Model!.Transitions;
        var collection = Assert.Single(transitions.Collections);
        Assert.Equal(4, transitions.PositionCount);
        Assert.Equal(4, transitions.DirectionCount);
        Assert.Equal(2, transitions.RuleCount);
        Assert.Equal(4, collection.DirectionIndices.Length);

        var directions = transitions.Directions;
        var rotationalGroups = directions
            .GroupBy(static direction => direction.PositionId)
            .ToArray();
        Assert.Equal(2, rotationalGroups.Length);
        Assert.All(rotationalGroups, group =>
        {
            Assert.Equal(2, group.Count());
            var separates = group.Select(static direction => direction.NodeDisplacements[2].A).ToArray();
            Assert.Contains(separates, static value => value > 0.0);
            Assert.Contains(separates, static value => value < 0.0);
        });

        var rule = transitions.Rules[0];
        var transports = directions
            .Select(direction => StageTestSupport.TransportVector(result.Model, rule, direction))
            .ToArray();
        Assert.Contains(transports, static value => value.X > 1e-9);
        Assert.Contains(transports, static value => value.X < -1e-9);
        Assert.All(transports, static value =>
        {
            Assert.Equal(0.0, value.Y, 12);
            Assert.Equal(0.0, value.Z, 12);
        });
    }

    private static ProjectModel CreateOrthorhombicMigrationProject()
    {
        var oxygen = new Particle(ParticleId.New(), "O2-", "O", new ChargeElementary(-2.0), false);
        var vacancy = new Particle(ParticleId.New(), "Vacancy", "Vc", new ChargeElementary(0.0), true);
        var set = new ParticleSet(ParticleSetId.New(), "O/V", [oxygen.Id, vacancy.Id]);
        var s0 = new CellSite(CellSiteId.New(), "O0", new Fractional3(0.0, 0.0, 0.0), set.Id, SiteStability.Stable);
        var s1 = new CellSite(CellSiteId.New(), "U0", new Fractional3(0.25, 0.0, 0.0), set.Id, SiteStability.Unstable);
        var s2 = new CellSite(CellSiteId.New(), "O1", new Fractional3(0.5, 0.0, 0.0), set.Id, SiteStability.Stable);
        var forward = new StateChange(StateChangeId.New(), "O -> vacancy", oxygen.Id, vacancy.Id);
        var unstable = new StateChange(StateChangeId.New(), "O -> void", oxygen.Id, ParticleId.Void);
        var stableGroup = new StateChangeGroup(
            StateChangeGroupId.New(),
            "Stable",
            [forward.Id]);
        var unstableGroup = new StateChangeGroup(StateChangeGroupId.New(), "Unstable", [unstable.Id]);
        var chain = new TransitionChain(
            TransitionChainId.New(),
            "Orthorhombic migration",
            TransitionPattern.Migration3,
            [stableGroup.Id, unstableGroup.Id, stableGroup.Id],
            [TransitionLinker.Dynamic, TransitionLinker.Dynamic],
            GeneratesReverse: true);
        var transition = new KineticTransition(
            KineticTransitionId.New(),
            "Orthorhombic migration",
            chain.Id,
            [s0.Fractional, s1.Fractional, s2.Fractional],
            ReverseTransitionId: null);
        var simulation = new KineticSimulation
        {
            Id = SimulationId.New(),
            Name = "KMC",
            TransitionIds = [TransitionRef.From(transition.Id)],
        };
        return new ProjectModel(
            schema: null,
            schemaVersion: ProjectSchema.CurrentVersion,
            metadata: new ProjectMetadata(
                Guid.NewGuid(),
                new string('0', 64),
                "orthorhombic direction split test",
                Description: null,
                DateTimeOffset.UnixEpoch,
                DateTimeOffset.UnixEpoch),
            model: ModelDefinition.Empty with
            {
                Particles = [oxygen, vacancy],
                ParticleSets = [set],
                Structure = StructureModel.Default with
                {
                    SpaceGroup = new SpaceGroupRef(47, AxisSetting.None, OriginChoice.None),
                    Cell = new CellParameters(
                        new LengthAngstrom(5.0),
                        new LengthAngstrom(6.0),
                        new LengthAngstrom(7.0),
                        new AngleDegrees(90.0),
                        new AngleDegrees(90.0),
                        new AngleDegrees(90.0)),
                    Sites = [s0, s1, s2],
                },
                StateChanges = [forward, unstable],
                StateChangeGroups = [stableGroup, unstableGroup],
                Chains = [chain],
                KineticTransitions = [transition],
                MetropolisTransitions = [],
                Simulations = [simulation],
                StableEnvironment = new Core.Model.Energy.StableEnvironment(new LengthAngstrom(2.0), []),
            },
            parameterizations: [],
            jobTemplates: [],
            buildTemplates: [],
            viewSettings: ViewSettings.Default);
    }
}
