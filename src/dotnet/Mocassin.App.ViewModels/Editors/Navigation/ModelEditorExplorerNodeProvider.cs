// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Projects;

namespace Mocassin.App.ViewModels.Editors.Navigation;

/// <summary>
/// Adds one explorer root with the editor children of one descriptor set. The 24A provider owns the
/// <c>Model</c> root; the 24B provider owns the <c>Transitions</c> root.
/// </summary>
internal sealed class ModelEditorExplorerNodeProvider : IExplorerNodeProvider
{
    private readonly IReadOnlyList<ModelEditorDescriptor> descriptors;
    private readonly string rootKey;
    private readonly string rootLabel;

    /// <summary>
    /// Initializes the provider for one descriptor set.
    /// </summary>
    /// <param name="descriptors">The descriptors whose children this root owns.</param>
    /// <param name="rootKey">The stable root node key.</param>
    /// <param name="rootLabel">The visible root label.</param>
    public ModelEditorExplorerNodeProvider(
        IReadOnlyList<ModelEditorDescriptor> descriptors,
        string rootKey,
        string rootLabel)
    {
        this.descriptors = descriptors ?? throw new ArgumentNullException(nameof(descriptors));
        this.rootKey = rootKey ?? throw new ArgumentNullException(nameof(rootKey));
        this.rootLabel = rootLabel ?? throw new ArgumentNullException(nameof(rootLabel));
    }

    /// <inheritdoc />
    public IEnumerable<ExplorerNode> CreateNodes(ProjectWorkspaceEntry project)
    {
        ArgumentNullException.ThrowIfNull(project);
        var children = descriptors
            .Select(descriptor => new ExplorerNode(
                $"model.{descriptor.Domain}",
                descriptor.Title,
                Path: descriptor.ActivationPath(project.Id)))
            .ToArray();
        yield return new ExplorerNode(rootKey, rootLabel, Children: children);
    }
}
