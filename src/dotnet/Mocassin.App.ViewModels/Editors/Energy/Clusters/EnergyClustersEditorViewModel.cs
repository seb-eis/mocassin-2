// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.ModelTable;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.ViewModels.Viewer.Scene;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Energy;
using Mocassin.Core.Model.Structure;
using Mocassin.Symmetry.Energy;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Energy.Clusters;

/// <summary>
/// The clusters master-detail editor: name, centre, ordered offsets, geometry, mini preview, and permutations.
/// </summary>
internal sealed class EnergyClustersEditorViewModel : ModelEditorViewModel<Cluster>
{
    /// <summary>The cluster table's column policy.</summary>
    public static readonly IReadOnlyList<ModelColumn> Columns =
    [
        new("Name", ModelColumnWidth.Star(2d)),
        new("Centre", ModelColumnWidth.Star(2d)),
        new("Offsets", ModelColumnWidth.Fixed(70d), SortKind: ModelSortKind.Number),
        new("Raw permutations", ModelColumnWidth.Fixed(110d), SortKind: ModelSortKind.Number),
        new("Unique permutations", ModelColumnWidth.Fixed(120d), SortKind: ModelSortKind.Number),
        new("Status", ModelColumnWidth.Fixed(80d), IsSortable: false),
    ];

    private readonly IEnergyPreviewService previewService;
    private readonly IEnergyGeometryPreviewService geometryService;
    private readonly EnergyGeometryValidator geometryValidator;
    private readonly TimeProvider timeProvider;
    private readonly IUiDispatcher uiDispatcher;
    private readonly IEnergyCompilePreviewSource compileSource;
    private readonly EnergyPreviewController compileController;
    private readonly IProjectDocumentHasher documentHasher;
    private readonly ViewerSceneService? viewerSceneService;
    private ProjectModel? costSnapshot;
    private Dictionary<Guid, ClusterCostPreview> costs = [];

    /// <summary>
    /// Initializes the cluster editor.
    /// </summary>
    public EnergyClustersEditorViewModel(
        ProjectSession session,
        IEditorPaneLayout layout,
        IEnergyPreviewService previewService,
        IEnergyGeometryPreviewService geometryService,
        EnergyGeometryValidator geometryValidator,
        TimeProvider timeProvider,
        IUiDispatcher uiDispatcher,
        IEnergyCompilePreviewSource compileSource,
        EnergyPreviewController compileController,
        IProjectDocumentHasher documentHasher,
        ViewerSceneService? viewerSceneService = null)
        : base(session, ModelEditorDomains.ClustersEditor, layout)
    {
        this.previewService = previewService ?? throw new ArgumentNullException(nameof(previewService));
        this.geometryService = geometryService ?? throw new ArgumentNullException(nameof(geometryService));
        this.geometryValidator = geometryValidator ?? throw new ArgumentNullException(nameof(geometryValidator));
        this.timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        this.uiDispatcher = uiDispatcher ?? throw new ArgumentNullException(nameof(uiDispatcher));
        this.compileSource = compileSource ?? throw new ArgumentNullException(nameof(compileSource));
        this.compileController = compileController ?? throw new ArgumentNullException(nameof(compileController));
        this.documentHasher = documentHasher ?? throw new ArgumentNullException(nameof(documentHasher));
        this.viewerSceneService = viewerSceneService;
        CompilePreview = new EnergyCompilePreviewViewModel(compileSource, compileController, uiDispatcher, documentHasher);
        CompilePreview.RefreshDocument(session.Project);
        Table.SetColumns(Columns);
        Table.SetRows(GetModels(session.Project).Select(ToRow), null);
    }

    /// <summary>Gets the shared compiled-model panel.</summary>
    public EnergyCompilePreviewViewModel CompilePreview { get; }

    /// <inheritdoc />
    protected override IReadOnlyCollection<string> Domains => [ModelEditorDomains.Cluster];

    /// <inheritdoc />
    protected override ImmutableArray<Cluster> GetModels(ProjectModel project)
    {
        if (previewService is not null && !ReferenceEquals(costSnapshot, project))
        {
            costSnapshot = project;
            costs = BuildCosts(project);
        }

        return project.Model.Clusters.IsDefault ? [] : project.Model.Clusters;
    }

    /// <inheritdoc />
    protected override Guid GetId(Cluster model) => model.Id.Value;

    /// <inheritdoc />
    protected override ModelTableRow ToRow(Cluster model)
    {
        var sites = Project.Structure.Sites.IsDefault ? [] : Project.Structure.Sites;
        var center = sites.FirstOrDefault(site => site.Id == model.CenterSiteId);
        var cost = costs.GetValueOrDefault(model.Id.Value);
        var severity = SeverityFor(model.Id.Value);
        return new ModelTableRow(
            model.Id.Value,
            [
                ModelTableCell.OfText(model.Name),
                ModelTableCell.OfText(center?.Name ?? model.CenterSiteId.Value.ToString("D", CultureInfo.InvariantCulture)),
                ModelTableCell.OfNumber(model.OffsetVectors.IsDefault ? 0 : model.OffsetVectors.Length),
                ModelTableCell.OfNumber(cost?.RawPermutationCount ?? 0, cost is null ? "—" : null),
                ModelTableCell.OfNumber(cost?.UniquePermutationCount ?? 0, cost is null ? "—" : null),
                ModelTableCell.OfText(severity == ModelRowSeverity.None ? string.Empty : severity.ToString()),
            ],
            severity,
            severity.ToString());
    }

    /// <inheritdoc />
    protected override ModelDetailViewModel? CreateDetailFor(Cluster model) =>
        new ClusterDetailViewModel(
            model,
            isNew: false,
            Session,
            previewService,
            geometryService,
            geometryValidator,
            timeProvider,
            uiDispatcher,
            SelectAfterAdd,
            CompilePreview,
            viewerSceneService);

    /// <inheritdoc />
    protected override bool IsReadOnlyObject(Guid objectId) => false;

    /// <inheritdoc />
    protected override void AddCore()
    {
        if (!CanEdit)
        {
            return;
        }

        var project = Session.Project;
        var center = project.Structure.Sites.IsDefault
            ? (CellSiteId?)null
            : project.Structure.Sites.FirstOrDefault(static site => site.Stability == SiteStability.Stable)?.Id
                ?? project.Structure.Sites[0].Id;
        if (center is null)
        {
            return;
        }

        var cluster = new Cluster(
            ClusterId.New(),
            NextName(project),
            center.Value,
            []);
        ShowDetail(new ClusterDetailViewModel(
            cluster,
            isNew: true,
            Session,
            previewService,
            geometryService,
            geometryValidator,
            timeProvider,
            uiDispatcher,
            SelectAfterAdd,
            CompilePreview,
            viewerSceneService));
    }

    /// <inheritdoc />
    protected override void DuplicateCore(Guid objectId)
    {
        var source = Session.Project.Model.Clusters.IsDefault
            ? null
            : Session.Project.Model.Clusters.FirstOrDefault(cluster => cluster.Id.Value == objectId);
        if (source is null)
        {
            return;
        }

        var copy = source with
        {
            Id = ClusterId.New(),
            Name = UniqueName(Session.Project, source.Name),
        };
        var result = Coordinator.Apply(
            "Duplicate cluster",
            (editor, project) => editor.AddCluster(project, copy));
        if (result.Outcome == EditApplyOutcome.Applied && result.HasChange)
        {
            RequestSelection(copy.Id.Value);
        }
    }

    /// <inheritdoc />
    protected override bool RemoveCore(Guid objectId)
    {
        var result = Coordinator.Apply(
            "Remove cluster",
            (editor, project) => editor.RemoveCluster(project, ClusterId.Create(objectId)));
        return result.Outcome == EditApplyOutcome.Applied && result.HasChange;
    }

    /// <inheritdoc />
    protected override IReadOnlyList<string> GetInspectorDetails(ModelTableRow row)
    {
        var cluster = Session.Project.Model.Clusters.IsDefault
            ? null
            : Session.Project.Model.Clusters.FirstOrDefault(candidate => candidate.Id.Value == row.ObjectId);
        if (cluster is null)
        {
            return [];
        }

        var cost = costs.GetValueOrDefault(cluster.Id.Value);
        var templates = Session.Project.Parameterizations.IsDefault
            ? []
            : Session.Project.Parameterizations
                .Where(template => (template.GroupSets.IsDefault ? [] : template.GroupSets)
                    .Any(group => group.ClusterId == cluster.Id))
                .Select(static template => template.Name)
                .ToArray();
        return
        [
            $"Centre: {cluster.CenterSiteId.Value:D}",
            $"Offsets: {(cluster.OffsetVectors.IsDefault ? 0 : cluster.OffsetVectors.Length)}",
            $"Raw permutations: {cost?.RawPermutationCount ?? 0}",
            $"Unique permutations: {cost?.UniquePermutationCount ?? 0}",
            $"Templates: {(templates.Length == 0 ? "none" : string.Join(", ", templates))}",
        ];
    }

    /// <inheritdoc />
    protected override void RefreshOptions(ProjectModel project)
    {
        CompilePreview.RefreshDocument(project);
        base.RefreshOptions(project);
    }

    /// <inheritdoc />
    protected override void OnDetailReleased(ModelDetailViewModel? detail)
    {
        if (detail is ClusterDetailViewModel clusterDetail)
        {
            clusterDetail.Dispose();
        }

        base.OnDetailReleased(detail);
    }

    /// <inheritdoc />
    protected override void OnDisposed()
    {
        CompilePreview.Dispose();
        base.OnDisposed();
    }

    private void SelectAfterAdd(ClusterId id) => RequestSelection(id.Value);

    private Dictionary<Guid, ClusterCostPreview> BuildCosts(ProjectModel project)
    {
        if (previewService is null)
        {
            return [];
        }

        var preview = previewService.TryCreatePreview(project.Model, 1, 1, 1, out _);
        if (preview is null || preview.ClusterCosts.IsDefault)
        {
            return [];
        }

        return preview.ClusterCosts.ToDictionary(
            static cost => cost.ClusterId.Value,
            static cost => cost);
    }

    private ModelRowSeverity SeverityFor(Guid clusterId)
    {
        var diagnostics = Session.ValidationCoordinator.Diagnostics
            .Concat(DiagnosticSummary.Diagnostics)
            .Where(diagnostic => diagnostic.Path is { } path
                && path.ObjectId == clusterId
                && path.Domain == ModelEditorDomains.Cluster)
            .ToArray();
        if (diagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
        {
            return ModelRowSeverity.Error;
        }

        if (diagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Warning))
        {
            return ModelRowSeverity.Warning;
        }

        return diagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Info)
            ? ModelRowSeverity.Info
            : ModelRowSeverity.None;
    }

    private static string NextName(ProjectModel project)
    {
        var clusters = project.Model.Clusters.IsDefault ? [] : project.Model.Clusters;
        return string.Create(CultureInfo.InvariantCulture, $"Cluster {clusters.Length + 1}");
    }

    private static string UniqueName(ProjectModel project, string source)
    {
        var names = project.Model.Clusters.IsDefault
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : project.Model.Clusters.Select(static cluster => cluster.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var candidate = $"{source} copy";
        var index = 2;
        while (!names.Add(candidate))
        {
            candidate = $"{source} copy {index++}";
        }

        return candidate;
    }
}
