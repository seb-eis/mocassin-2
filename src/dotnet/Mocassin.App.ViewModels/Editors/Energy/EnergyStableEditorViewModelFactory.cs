// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.ViewModels.Viewer.Scene;
using Mocassin.Symmetry.Energy;

namespace Mocassin.App.ViewModels.Editors.Energy;

/// <summary>
/// Creates the stable-environment form editor.
/// </summary>
internal sealed class EnergyStableEditorViewModelFactory : IModelEditorFactory
{
    private readonly IEnergyPreviewService previewService;
    private readonly IEnergyGeometryPreviewService geometryService;
    private readonly EnergyGeometryValidator geometryValidator;
    private readonly TimeProvider timeProvider;
    private readonly IUiDispatcher uiDispatcher;
    private readonly ViewerSceneService viewerSceneService;

    /// <summary>
    /// Initializes the factory.
    /// </summary>
    /// <param name="previewService">The shared energy preview service.</param>
    /// <param name="geometryService">The geometry shell preview service.</param>
    /// <param name="geometryValidator">The shared geometry validator.</param>
    /// <param name="timeProvider">The preview clock.</param>
    /// <param name="uiDispatcher">The preview dispatcher.</param>
    /// <param name="viewerSceneService">The shared viewer scene service.</param>
    public EnergyStableEditorViewModelFactory(
        IEnergyPreviewService previewService,
        IEnergyGeometryPreviewService geometryService,
        EnergyGeometryValidator geometryValidator,
        TimeProvider timeProvider,
        IUiDispatcher uiDispatcher,
        ViewerSceneService viewerSceneService)
    {
        this.previewService = previewService ?? throw new ArgumentNullException(nameof(previewService));
        this.geometryService = geometryService ?? throw new ArgumentNullException(nameof(geometryService));
        this.geometryValidator = geometryValidator ?? throw new ArgumentNullException(nameof(geometryValidator));
        this.timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        this.uiDispatcher = uiDispatcher ?? throw new ArgumentNullException(nameof(uiDispatcher));
        this.viewerSceneService = viewerSceneService ?? throw new ArgumentNullException(nameof(viewerSceneService));
    }

    /// <inheritdoc />
    public ModelEditorDescriptor Descriptor => ModelEditorDomains.StableEnvironmentEditor;

    /// <inheritdoc />
    public ModelEditorViewModel Create(ProjectSession session, IEditorPaneLayout layout) =>
        new EnergyStableEditorViewModel(
            session,
            layout,
            previewService,
            geometryService,
            geometryValidator,
            timeProvider,
            uiDispatcher,
            viewerSceneService);
}
