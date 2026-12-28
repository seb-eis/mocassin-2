// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.ViewModels.Viewer.Scene;

using Mocassin.App.ViewModels.Editors.Lattice.Preview;

namespace Mocassin.App.ViewModels.Editors.Lattice;

/// <summary>
/// Creates the doping editor for a project session.
/// </summary>
internal sealed class DopingEditorViewModelFactory : IModelEditorFactory
{
    private readonly ILatticePreviewSource previewSource;
    private readonly IProjectModelHasher modelHasher;
    private readonly TimeProvider timeProvider;
    private readonly IUiDispatcher dispatcher;
    private readonly ViewerSceneService viewerSceneService;

    /// <summary>
    /// Initializes the factory.
    /// </summary>
    /// <param name="previewSource">The app-local preview source.</param>
    /// <param name="modelHasher">The app-local model-hash seam.</param>
    /// <param name="timeProvider">The debounce clock.</param>
    /// <param name="dispatcher">The UI dispatcher.</param>
    /// <param name="viewerSceneService">The shared viewer scene service.</param>
    public DopingEditorViewModelFactory(
        ILatticePreviewSource previewSource,
        IProjectModelHasher modelHasher,
        TimeProvider timeProvider,
        IUiDispatcher dispatcher,
        ViewerSceneService viewerSceneService)
    {
        this.previewSource = previewSource ?? throw new ArgumentNullException(nameof(previewSource));
        this.modelHasher = modelHasher ?? throw new ArgumentNullException(nameof(modelHasher));
        this.timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        this.dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        this.viewerSceneService = viewerSceneService ?? throw new ArgumentNullException(nameof(viewerSceneService));
    }

    /// <inheritdoc />
    public ModelEditorDescriptor Descriptor => ModelEditorDomains.DopingsEditor;

    /// <inheritdoc />
    public ModelEditorViewModel Create(ProjectSession session, IEditorPaneLayout layout) =>
        new DopingEditorViewModel(session, layout, previewSource, modelHasher, timeProvider, dispatcher, viewerSceneService);
}
