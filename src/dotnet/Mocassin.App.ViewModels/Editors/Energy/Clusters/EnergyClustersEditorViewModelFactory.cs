// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.ViewModels.Viewer.Scene;
using Mocassin.Symmetry.Energy;

namespace Mocassin.App.ViewModels.Editors.Energy.Clusters;

/// <summary>
/// Creates the cluster editor.
/// </summary>
internal sealed class EnergyClustersEditorViewModelFactory : IModelEditorFactory
{
    private readonly IEnergyPreviewService previewService;
    private readonly IEnergyGeometryPreviewService geometryService;
    private readonly EnergyGeometryValidator geometryValidator;
    private readonly TimeProvider timeProvider;
    private readonly IUiDispatcher uiDispatcher;
    private readonly IEnergyCompilePreviewSource compileSource;
    private readonly EnergyPreviewController compileController;
    private readonly IProjectDocumentHasher documentHasher;
    private readonly ViewerSceneService viewerSceneService;

    /// <summary>
    /// Initializes the factory.
    /// </summary>
    public EnergyClustersEditorViewModelFactory(
        IEnergyPreviewService previewService,
        IEnergyGeometryPreviewService geometryService,
        EnergyGeometryValidator geometryValidator,
        TimeProvider timeProvider,
        IUiDispatcher uiDispatcher,
        IEnergyCompilePreviewSource compileSource,
        EnergyPreviewController compileController,
        IProjectDocumentHasher documentHasher,
        ViewerSceneService viewerSceneService)
    {
        this.previewService = previewService ?? throw new ArgumentNullException(nameof(previewService));
        this.geometryService = geometryService ?? throw new ArgumentNullException(nameof(geometryService));
        this.geometryValidator = geometryValidator ?? throw new ArgumentNullException(nameof(geometryValidator));
        this.timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        this.uiDispatcher = uiDispatcher ?? throw new ArgumentNullException(nameof(uiDispatcher));
        this.compileSource = compileSource ?? throw new ArgumentNullException(nameof(compileSource));
        this.compileController = compileController ?? throw new ArgumentNullException(nameof(compileController));
        this.documentHasher = documentHasher ?? throw new ArgumentNullException(nameof(documentHasher));
        this.viewerSceneService = viewerSceneService ?? throw new ArgumentNullException(nameof(viewerSceneService));
    }

    /// <inheritdoc />
    public ModelEditorDescriptor Descriptor => ModelEditorDomains.ClustersEditor;

    /// <inheritdoc />
    public ModelEditorViewModel Create(ProjectSession session, IEditorPaneLayout layout) =>
        new EnergyClustersEditorViewModel(
            session,
            layout,
            previewService,
            geometryService,
            geometryValidator,
            timeProvider,
            uiDispatcher,
            compileSource,
            compileController,
            documentHasher,
            viewerSceneService);
}
