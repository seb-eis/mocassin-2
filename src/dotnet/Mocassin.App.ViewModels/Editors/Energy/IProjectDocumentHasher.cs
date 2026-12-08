// SPDX-License-Identifier: MIT

using Project = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Energy;

/// <summary>
/// App-local seam for the canonical document hash used by the compile-preview cache.
/// </summary>
internal interface IProjectDocumentHasher
{
    /// <summary>
    /// Computes the canonical document hash.
    /// </summary>
    public string ComputeDocument(Project project);
}
