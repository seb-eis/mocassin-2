// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text;
using Mocassin.App.ViewModels.Editors.Simulations;
using Mocassin.Core.Model.Simulations;
using Mocassin.Core.Project;
using Project = Mocassin.Core.Project.Project;

namespace Mocassin.App.Composition;

/// <summary>
/// Production adapter for the simulation dependency signature. This is the only place the view-model dependency
/// signature calls <see cref="ProjectHasher"/>.
/// </summary>
internal sealed class SimulationDependencyHasher : ISimulationDependencyHasher
{
    /// <inheritdoc />
    public string ComputeDependencySignature(Project project, Simulation simulation)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(simulation);
        var builder = new StringBuilder();
        builder.Append(ProjectHasher.ComputeStructure(project.Model.Structure)).Append('\n');
        builder.Append(ProjectHasher.ComputeParticles(project)).Append('\n');
        builder.Append(ProjectHasher.ComputeEnergy(project.Model));
        if (!simulation.TransitionIds.IsDefault)
        {
            foreach (var transition in simulation.TransitionIds)
            {
                builder.Append('\n')
                    .Append(transition.IsKinetic ? "kinetic" : "metropolis")
                    .Append(':')
                    .Append(transition.Id.ToString("D", CultureInfo.InvariantCulture))
                    .Append('\n')
                    .Append(ProjectHasher.ComputeTransition(project, transition));
            }
        }

        return builder.ToString();
    }
}
