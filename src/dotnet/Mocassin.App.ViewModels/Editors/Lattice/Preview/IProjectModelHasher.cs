// SPDX-License-Identifier: MIT

using Project = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Lattice.Preview;

/// <summary>
/// App-local seam for the canonical model hash used by the doping-preview staleness state.
/// </summary>
/// <remarks>
/// The implementation lives in <c>Mocassin.App</c>. Keeping the hash call behind this interface keeps the
/// view-model assembly free of the Core hashing token and matches the energy panel's document-hash seam.
/// </remarks>
internal interface IProjectModelHasher
{
    /// <summary>
    /// Computes the canonical model hash.
    /// </summary>
    /// <param name="project">The current project.</param>
    /// <returns>The canonical model hash.</returns>
    public string ComputeModel(Project project);
}
