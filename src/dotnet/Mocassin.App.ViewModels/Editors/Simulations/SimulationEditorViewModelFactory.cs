// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Diagnostics;
using Mocassin.App.ViewModels.Editors.Lattice.Preview;
using Mocassin.App.ViewModels.Editors.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Symmetry.Transitions;

namespace Mocassin.App.ViewModels.Editors.Simulations;

/// <summary>
/// Creates the simulation editor for a project session.
/// </summary>
internal sealed class SimulationEditorViewModelFactory : IModelEditorFactory
{
    private readonly ITransitionPreviewService transitionPreview;
    private readonly ISimulationPreviewSource previewSource;
    private readonly IProjectModelHasher modelHasher;
    private readonly ISimulationDependencyHasher dependencyHasher;
    private readonly IUiDispatcher dispatcher;
    private readonly ProblemsChannelOpener problemsChannelOpener;

    /// <summary>
    /// Initializes the factory.
    /// </summary>
    public SimulationEditorViewModelFactory(
        ITransitionPreviewService transitionPreview,
        ISimulationPreviewSource previewSource,
        IProjectModelHasher modelHasher,
        ISimulationDependencyHasher dependencyHasher,
        IUiDispatcher dispatcher,
        ProblemsChannelOpener problemsChannelOpener)
    {
        this.transitionPreview = transitionPreview ?? throw new ArgumentNullException(nameof(transitionPreview));
        this.previewSource = previewSource ?? throw new ArgumentNullException(nameof(previewSource));
        this.modelHasher = modelHasher ?? throw new ArgumentNullException(nameof(modelHasher));
        this.dependencyHasher = dependencyHasher ?? throw new ArgumentNullException(nameof(dependencyHasher));
        this.dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        this.problemsChannelOpener = problemsChannelOpener
            ?? throw new ArgumentNullException(nameof(problemsChannelOpener));
    }

    /// <inheritdoc />
    public ModelEditorDescriptor Descriptor => ModelEditorDomains.SimulationsEditor;

    /// <inheritdoc />
    public ModelEditorViewModel Create(ProjectSession session, IEditorPaneLayout layout) =>
        new SimulationEditorViewModel(
            session,
            layout,
            transitionPreview,
            previewSource,
            modelHasher,
            dependencyHasher,
            dispatcher,
            problemsChannelOpener.Open);
}
