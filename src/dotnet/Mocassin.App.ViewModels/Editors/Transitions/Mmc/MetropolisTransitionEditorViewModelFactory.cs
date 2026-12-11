// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Symmetry.Transitions;

namespace Mocassin.App.ViewModels.Editors.Transitions.Mmc;

/// <summary>
/// Creates the Metropolis-transition editor.
/// </summary>
internal sealed class MetropolisTransitionEditorViewModelFactory : IModelEditorFactory
{
    private readonly ITransitionPreviewService previewService;
    private readonly TransitionPathValidator pathValidator;

    /// <summary>
    /// Initializes the factory.
    /// </summary>
    /// <param name="previewService">The shared transition preview service.</param>
    /// <param name="pathValidator">The symmetry path validator.</param>
    public MetropolisTransitionEditorViewModelFactory(
        ITransitionPreviewService previewService,
        TransitionPathValidator pathValidator)
    {
        this.previewService = previewService ?? throw new ArgumentNullException(nameof(previewService));
        this.pathValidator = pathValidator ?? throw new ArgumentNullException(nameof(pathValidator));
    }

    /// <inheritdoc />
    public ModelEditorDescriptor Descriptor => ModelEditorDomains.MetropolisTransitions;

    /// <inheritdoc />
    public ModelEditorViewModel Create(ProjectSession session, IEditorPaneLayout layout) =>
        new MetropolisTransitionEditorViewModel(session, layout, previewService, pathValidator);
}
