// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors.Energy;
using Mocassin.Core.Project;

namespace Mocassin.App.Composition;

/// <summary>
/// Production adapter for the canonical document hash.
/// </summary>
internal sealed class ProjectDocumentHasher : IProjectDocumentHasher
{
    /// <inheritdoc />
    public string ComputeDocument(Project project) => ProjectHasher.ComputeDocument(project);
}
