// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.App.ViewModels.Editors.ModelTable;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.ViewModels.Viewer.Scene;
using Mocassin.Core.Diagnostics;
using Mocassin.Symmetry.Energy;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Energy;

/// <summary>
/// The stable-environment form document: cutoff, filters, radial shell, live totals, and the advisory cost panel.
/// </summary>
internal sealed class EnergyStableEditorViewModel : ModelEditorViewModel
{
    /// <summary>
    /// Initializes the stable-environment form editor.
    /// </summary>
    /// <param name="session">The project session.</param>
    /// <param name="layout">The shell-owned editor pane layout.</param>
    /// <param name="previewService">The shared energy preview service.</param>
    /// <param name="geometryService">The geometry shell preview service.</param>
    /// <param name="geometryValidator">The shared geometry validator.</param>
    /// <param name="timeProvider">The optional preview clock.</param>
    /// <param name="uiDispatcher">The optional preview dispatcher.</param>
    /// <param name="viewerSceneService">The optional shared viewer scene service.</param>
    public EnergyStableEditorViewModel(
        ProjectSession session,
        IEditorPaneLayout layout,
        IEnergyPreviewService previewService,
        IEnergyGeometryPreviewService geometryService,
        EnergyGeometryValidator geometryValidator,
        TimeProvider? timeProvider = null,
        IUiDispatcher? uiDispatcher = null,
        ViewerSceneService? viewerSceneService = null)
        : base(session, ModelEditorDomains.StableEnvironmentEditor, layout)
    {
        ArgumentNullException.ThrowIfNull(geometryValidator);
        Stable = new StableEnvironmentFormViewModel(
            session,
            previewService,
            geometryService,
            geometryValidator,
            timeProvider,
            uiDispatcher,
            viewerSceneService);
        Stable.Attach(Coordinator);
    }

    /// <summary>Gets the stable-environment form.</summary>
    public StableEnvironmentFormViewModel Stable { get; }

    /// <inheritdoc />
    protected override IReadOnlyCollection<string> Domains =>
        [ModelEditorDomains.StableEnvironment, ModelEditorDomains.InteractionFilter];

    /// <inheritdoc />
    protected override ImmutableArray<ModelTableRow> BuildRows(ProjectModel project) => [];

    /// <inheritdoc />
    protected override ModelDetailViewModel? CreateDetail(ProjectModel project, Guid objectId) => null;

    /// <inheritdoc />
    protected override bool IsValueChanged(ProjectModel previous, ProjectModel current, Guid objectId) => false;

    /// <inheritdoc />
    protected override void RefreshOptions(ProjectModel project) => Stable.RefreshFromProject(project);

    /// <inheritdoc />
    public override bool TryNavigate(ModelPath path, NavigationIntent intent)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (path.Domain == ModelEditorDomains.StableEnvironment)
        {
            if (intent == NavigationIntent.Activate)
            {
                return true;
            }

            if (!string.IsNullOrWhiteSpace(path.Property))
            {
                RequestFocus(path.Property);
            }

            return true;
        }

        if (path.Domain == ModelEditorDomains.InteractionFilter)
        {
            if (intent == NavigationIntent.Activate)
            {
                return true;
            }

            Stable.SelectFilterByCentre(path.ObjectId);
            RequestFocus("filters");
            return true;
        }

        return base.TryNavigate(path, intent);
    }

    /// <inheritdoc />
    protected override IReadOnlyList<string> GetInspectorDetails()
    {
        return
        [
            $"Cutoff: {Stable.CutoffText} Å",
            $"Filters: {Stable.Filters.Rows.Count}",
            $"Stable P1 positions: {Stable.Summary.StableP1Positions}",
            $"Stable pair images: {Stable.Summary.PairImages}",
            $"Stable pair geometries: {Stable.Summary.PairGeometries}",
            $"Unique pair tables: {Stable.Summary.UniquePairTables}",
            $"Estimated memory: {Stable.Summary.MemoryText}",
        ];
    }

    /// <inheritdoc />
    protected override void OnDisposed()
    {
        Stable.Dispose();
        base.OnDisposed();
    }
}

/// <summary>
/// The stable-environment form document.
/// </summary>
internal sealed class EnergyStableEditorDocumentViewModel : ModelEditorDocumentViewModel
{
    /// <summary>
    /// Initializes the form document.
    /// </summary>
    /// <param name="descriptor">The stable-environment descriptor.</param>
    /// <param name="editor">The stable-environment editor.</param>
    public EnergyStableEditorDocumentViewModel(ModelEditorDescriptor descriptor, ModelEditorViewModel editor)
        : base(descriptor, editor)
    {
    }

    /// <summary>Gets the typed stable-environment editor.</summary>
    public EnergyStableEditorViewModel Stable => (EnergyStableEditorViewModel)Editor;
}
