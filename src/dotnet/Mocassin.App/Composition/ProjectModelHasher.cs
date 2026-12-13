// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors.Lattice.Preview;
using Mocassin.Core.Project;

namespace Mocassin.App.Composition;

/// <summary>
/// Production adapter for the canonical model hash used by the doping preview.
/// </summary>
internal sealed class ProjectModelHasher : IProjectModelHasher
{
    /// <inheritdoc />
    public string ComputeModel(Project project) => ProjectHasher.Compute(project);
}
