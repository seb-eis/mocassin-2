// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.ViewModels.Viewer.Scene;
using Mocassin.Symmetry.Energy;

namespace Mocassin.App.ViewModels.Editors.Energy;

/// <summary>
/// Creates the unstable-environments master-detail editor.
/// </summary>
internal sealed class EnergyUnstableEditorViewModelFactory : IModelEditorFactory
{
    private readonly IEnergyPreviewService previewService;
    private readonly IEnergyGeometryPreviewService geometryService;
    private readonly EnergyGeometryValidator geometryValidator;
    private readonly ViewerSceneService viewerSceneService;

    /// <summary>
    /// Initializes the factory.
    /// </summary>
    /// <param name="previewService">The shared pair preview service.</param>
    /// <param name="geometryService">The shell geometry service.</param>
    /// <param name="geometryValidator">The shared geometry validator.</param>
    /// <param name="viewerSceneService">The shared viewer scene service.</param>
    public EnergyUnstableEditorViewModelFactory(
        IEnergyPreviewService previewService,
        IEnergyGeometryPreviewService geometryService,
        EnergyGeometryValidator geometryValidator,
        ViewerSceneService viewerSceneService)
    {
        this.previewService = previewService ?? throw new ArgumentNullException(nameof(previewService));
        this.geometryService = geometryService ?? throw new ArgumentNullException(nameof(geometryService));
        this.geometryValidator = geometryValidator ?? throw new ArgumentNullException(nameof(geometryValidator));
        this.viewerSceneService = viewerSceneService ?? throw new ArgumentNullException(nameof(viewerSceneService));
    }

    /// <inheritdoc />
    public ModelEditorDescriptor Descriptor => ModelEditorDomains.UnstableEnvironmentsEditor;

    /// <inheritdoc />
    public ModelEditorViewModel Create(ProjectSession session, IEditorPaneLayout layout) =>
        new EnergyUnstableEditorViewModel(session, layout, previewService, geometryService, geometryValidator, viewerSceneService);
}
