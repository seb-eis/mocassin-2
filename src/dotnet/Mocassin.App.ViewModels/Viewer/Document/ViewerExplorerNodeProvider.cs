// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.Core.Diagnostics;

namespace Mocassin.App.ViewModels.Viewer.Document;

/// <summary>
/// Contributes the top-level Viewer explorer node.
/// </summary>
internal sealed class ViewerExplorerNodeProvider : IExplorerNodeProvider
{
    /// <inheritdoc />
    public IEnumerable<ExplorerNode> CreateNodes(ProjectWorkspaceEntry project)
    {
        ArgumentNullException.ThrowIfNull(project);
        yield return new ExplorerNode(
            "project.viewer",
            "Viewer",
            "viewer",
            new ModelPath("viewer", project.Id))
        {
            HelpText = "Open the interactive 3D crystal and parameterization viewer.",
        };
    }
}
