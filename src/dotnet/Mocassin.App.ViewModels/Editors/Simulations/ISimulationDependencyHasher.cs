// SPDX-License-Identifier: MIT

using Mocassin.Core.Model.Simulations;
using Project = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Simulations;

/// <summary>
/// App-local seam for the dependency signature of one simulation. The production implementation lives in
/// <c>Mocassin.App</c>, keeping the Core hashing call out of the view-model assembly.
/// </summary>
internal interface ISimulationDependencyHasher
{
    /// <summary>
    /// Computes an ordinal-comparable signature over the structure, particles, energy model, and the ordered
    /// transition closure assigned to the simulation.
    /// </summary>
    public string ComputeDependencySignature(Project project, Simulation simulation);
}
