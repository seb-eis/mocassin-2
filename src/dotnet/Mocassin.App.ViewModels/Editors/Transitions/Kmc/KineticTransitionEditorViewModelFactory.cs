// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors.Navigation;
using Mocassin.App.ViewModels.Editors.Transitions.Preview;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.ViewModels.Viewer.Scene;
using Mocassin.Symmetry.Transitions;

namespace Mocassin.App.ViewModels.Editors.Transitions.Kmc;

/// <summary>
/// Creates the kinetic-transition editor.
/// </summary>
internal sealed class KineticTransitionEditorViewModelFactory : IModelEditorFactory
{
    private readonly ITransitionPreviewService previewService;
    private readonly TransitionPathValidator pathValidator;
    private readonly TimeProvider timeProvider;
    private readonly IUiDispatcher uiDispatcher;
    private readonly ITransitionRulePreviewSource rulePreviewSource;
    private readonly ViewerSceneService viewerSceneService;

    /// <summary>
    /// Initializes the factory.
    /// </summary>
    /// <param name="previewService">The shared transition preview service.</param>
    /// <param name="pathValidator">The symmetry path validator.</param>
    /// <param name="timeProvider">The preview clock.</param>
    /// <param name="uiDispatcher">The preview apply dispatcher.</param>
    /// <param name="rulePreviewSource">The app-internal compiler-preview source.</param>
    /// <param name="viewerSceneService">The shared viewer scene service.</param>
    public KineticTransitionEditorViewModelFactory(
        ITransitionPreviewService previewService,
        TransitionPathValidator pathValidator,
        TimeProvider timeProvider,
        IUiDispatcher uiDispatcher,
        ITransitionRulePreviewSource rulePreviewSource,
        ViewerSceneService viewerSceneService)
    {
        this.previewService = previewService ?? throw new ArgumentNullException(nameof(previewService));
        this.pathValidator = pathValidator ?? throw new ArgumentNullException(nameof(pathValidator));
        this.timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        this.uiDispatcher = uiDispatcher ?? throw new ArgumentNullException(nameof(uiDispatcher));
        this.rulePreviewSource = rulePreviewSource ?? throw new ArgumentNullException(nameof(rulePreviewSource));
        this.viewerSceneService = viewerSceneService ?? throw new ArgumentNullException(nameof(viewerSceneService));
    }

    /// <inheritdoc />
    public ModelEditorDescriptor Descriptor => ModelEditorDomains.KineticTransitions;

    /// <inheritdoc />
    public ModelEditorViewModel Create(ProjectSession session, IEditorPaneLayout layout) =>
        new KineticTransitionEditorViewModel(
            session,
            layout,
            previewService,
            pathValidator,
            new PreviewScheduler(timeProvider, uiDispatcher),
            rulePreviewSource,
            viewerSceneService);
}
