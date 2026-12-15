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
    private readonly string rootIconKey;
    private readonly string rootHelpText;

    /// <summary>
    /// Initializes the provider for one descriptor set.
    /// </summary>
    /// <param name="descriptors">The descriptors whose children this root owns.</param>
    /// <param name="rootKey">The stable root node key.</param>
    /// <param name="rootLabel">The visible root label.</param>
    /// <param name="rootIconKey">The root's icon key.</param>
    /// <param name="rootHelpText">The root's inspector and accessible help text.</param>
    public ModelEditorExplorerNodeProvider(
        IReadOnlyList<ModelEditorDescriptor> descriptors,
        string rootKey,
        string rootLabel,
        string rootIconKey,
        string rootHelpText)
    {
        this.descriptors = descriptors ?? throw new ArgumentNullException(nameof(descriptors));
        this.rootKey = rootKey ?? throw new ArgumentNullException(nameof(rootKey));
        this.rootLabel = rootLabel ?? throw new ArgumentNullException(nameof(rootLabel));
        this.rootIconKey = rootIconKey ?? throw new ArgumentNullException(nameof(rootIconKey));
        this.rootHelpText = rootHelpText ?? throw new ArgumentNullException(nameof(rootHelpText));
    }

    /// <inheritdoc />
    public IEnumerable<ExplorerNode> CreateNodes(ProjectWorkspaceEntry project)
    {
        ArgumentNullException.ThrowIfNull(project);
        var children = descriptors
            .Select(descriptor => new ExplorerNode(
                $"model.{descriptor.Domain}",
                descriptor.Title,
                descriptor.IconKey,
                descriptor.ActivationPath(project.Id))
            {
                HelpText = descriptor.Description,
            })
            .ToArray();
        yield return new ExplorerNode(rootKey, rootLabel, rootIconKey, Children: children)
        {
            HelpText = rootHelpText,
        };
    }
}
