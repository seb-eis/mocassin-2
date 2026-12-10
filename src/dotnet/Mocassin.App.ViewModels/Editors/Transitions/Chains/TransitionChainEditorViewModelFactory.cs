// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Symmetry.Transitions;

namespace Mocassin.App.ViewModels.Editors.Transitions.Chains;

/// <summary>
/// Creates the transition-chain editor.
/// </summary>
internal sealed class TransitionChainEditorViewModelFactory : IModelEditorFactory
{
    private readonly ITransitionPreviewService previewService;

    /// <summary>
    /// Initializes the factory.
    /// </summary>
    public TransitionChainEditorViewModelFactory(ITransitionPreviewService previewService)
    {
        this.previewService = previewService ?? throw new ArgumentNullException(nameof(previewService));
    }

    /// <inheritdoc />
    public ModelEditorDescriptor Descriptor => ModelEditorDomains.Chains;

    /// <inheritdoc />
    public ModelEditorViewModel Create(ProjectSession session, IEditorPaneLayout layout) =>
        new TransitionChainEditorViewModel(session, layout, previewService);
}
