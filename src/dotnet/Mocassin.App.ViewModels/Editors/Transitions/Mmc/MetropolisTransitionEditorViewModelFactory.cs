// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors.Navigation;
using Mocassin.App.ViewModels.Editors.Transitions.Preview;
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
    private readonly ITransitionRulePreviewSource rulePreviewSource;

    /// <summary>
    /// Initializes the factory.
    /// </summary>
    /// <param name="previewService">The shared transition preview service.</param>
    /// <param name="pathValidator">The symmetry path validator.</param>
    /// <param name="rulePreviewSource">The app-internal compiler-preview source.</param>
    public MetropolisTransitionEditorViewModelFactory(
        ITransitionPreviewService previewService,
        TransitionPathValidator pathValidator,
        ITransitionRulePreviewSource rulePreviewSource)
    {
        this.previewService = previewService ?? throw new ArgumentNullException(nameof(previewService));
        this.pathValidator = pathValidator ?? throw new ArgumentNullException(nameof(pathValidator));
        this.rulePreviewSource = rulePreviewSource ?? throw new ArgumentNullException(nameof(rulePreviewSource));
    }

    /// <inheritdoc />
    public ModelEditorDescriptor Descriptor => ModelEditorDomains.MetropolisTransitions;

    /// <inheritdoc />
    public ModelEditorViewModel Create(ProjectSession session, IEditorPaneLayout layout) =>
        new MetropolisTransitionEditorViewModel(session, layout, previewService, pathValidator, rulePreviewSource);
}
