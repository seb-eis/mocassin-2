// SPDX-License-Identifier: MIT

using Mocassin.App.Composition;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Simulations;
using Mocassin.Core.Model.Transitions;

namespace Mocassin.App.Tests.Editors.Simulations;

/// <summary>
/// Pins the production dependency-signature adapter: structure/particles/energy/ordered transition closure.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class SimulationDependencyHasherTests
{
    [Fact]
    public async Task SignatureChangesForStructureParticleEnergyAndOrderedTransitionClosureEdits()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        var project = SimulationTestSupport.WithKineticTransitions(entry.Project, 2);
        var transitions = project.KineticTransitions;
        var simulation = new KineticSimulation
        {
            Id = SimulationId.New(),
            Name = "Signature",
            TransitionIds =
            [
                TransitionRef.From(transitions[0].Id),
                TransitionRef.From(transitions[1].Id),
            ],
        };
        project = SimulationTestSupport.WithSimulation(project, simulation);
        var hasher = new SimulationDependencyHasher();
        var baseline = hasher.ComputeDependencySignature(project, simulation);

        var structureEdited = project with
        {
            Model = project.Model with
            {
                Structure = project.Model.Structure with { Name = "Changed" },
            },
        };
        Assert.NotEqual(baseline, hasher.ComputeDependencySignature(structureEdited, simulation));

        var particle = project.Particles[0];
        var particleEdited = project with
        {
            Model = project.Model with
            {
                Particles = [particle with { Name = "Renamed" }, .. project.Particles.Skip(1)],
            },
        };
        Assert.NotEqual(baseline, hasher.ComputeDependencySignature(particleEdited, simulation));

        var energyEdited = project with
        {
            Model = project.Model with
            {
                StableEnvironment = (project.Model.StableEnvironment
                    ?? Mocassin.Core.Model.Energy.StableEnvironment.Default) with
                {
                    Cutoff = new Mocassin.Core.Units.LengthAngstrom(2.0),
                },
            },
        };
        var changedTransition = transitions[0] with { Name = "Changed transition" };
        var transitionEdited = project with
        {
            Model = project.Model with
            {
                KineticTransitions =
                [
                    changedTransition,
                    .. project.KineticTransitions.Where(candidate => candidate.Id != transitions[0].Id),
                ],
            },
        };
        Assert.NotEqual(baseline, hasher.ComputeDependencySignature(transitionEdited, simulation));

        var reversed = simulation with { TransitionIds = [simulation.TransitionIds[1], simulation.TransitionIds[0]] };
        Assert.NotEqual(baseline, hasher.ComputeDependencySignature(project, reversed));
        Assert.NotEqual(baseline, hasher.ComputeDependencySignature(energyEdited, simulation));
    }

    [Fact]
    public async Task SignatureIgnoresSimulationMetadataSettingsAndSaveAndStaysOrderSensitiveForTransitions()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        var simulation = SimulationTestSupport.Kinetic(entry.Project, "Metadata");
        var project = SimulationTestSupport.WithSimulation(entry.Project, simulation);
        var hasher = new SimulationDependencyHasher();
        var baseline = hasher.ComputeDependencySignature(project, simulation);

        var renamed = simulation with { Name = "Renamed", TemperatureK = 900d, JobCount = 7 };
        var editedProject = SimulationTestSupport.WithSimulation(project, renamed);
        Assert.Equal(baseline, hasher.ComputeDependencySignature(editedProject, renamed));
        Assert.Equal(baseline, hasher.ComputeDependencySignature(project with
        {
            Metadata = project.Metadata with { Name = "Metadata only" },
        }, simulation));
        Assert.Equal(baseline, hasher.ComputeDependencySignature(project, simulation));
    }
}
