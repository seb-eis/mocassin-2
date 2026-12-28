// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.ModelTable;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.ViewModels.Viewer.Scene;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Model.Energy;
using Mocassin.Core.Model.Structure;
using Mocassin.Symmetry.Energy;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Energy;

/// <summary>
/// The unstable-environments master-detail editor. The table lists every unstable reference site as custom or
/// inherited; the detail edits the authored environment.
/// </summary>
internal sealed class EnergyUnstableEditorViewModel : ModelEditorViewModel<UnstableSiteRowModel>
{
    /// <summary>
    /// The unstable table's column policy.
    /// </summary>
    public static readonly IReadOnlyList<ModelColumn> Columns =
    [
        new("Site", ModelColumnWidth.Star(2d)),
        new("Mode", ModelColumnWidth.Fixed(90d)),
        new("Cutoff", ModelColumnWidth.Fixed(90d), SortKind: ModelSortKind.Number),
        new("Filters", ModelColumnWidth.Fixed(70d), SortKind: ModelSortKind.Number),
        new("Sampled pairs", ModelColumnWidth.Star(2d), IsSortable: false),
        new("Status", ModelColumnWidth.Fixed(80d), IsSortable: false),
    ];

    private readonly IEnergyPreviewService previewService;
    private readonly IEnergyGeometryPreviewService geometryService;
    private readonly EnergyGeometryValidator geometryValidator;
    private readonly ViewerSceneService? viewerSceneService;
    private readonly EnergyUnstableStatusViewModel status = new();
    private ProjectModel? pairSnapshot;
    private Dictionary<Guid, (long Images, long Tables)> pairCounts = [];

    /// <summary>
    /// Initializes the unstable-environments editor.
    /// </summary>
    /// <param name="session">The project session.</param>
    /// <param name="layout">The shell-owned editor pane layout.</param>
    /// <param name="previewService">The shared pair preview service.</param>
    /// <param name="geometryService">The shell geometry service.</param>
    /// <param name="geometryValidator">The shared geometry validator.</param>
    /// <param name="viewerSceneService">The optional shared viewer scene service.</param>
    public EnergyUnstableEditorViewModel(
        ProjectSession session,
        IEditorPaneLayout layout,
        IEnergyPreviewService previewService,
        IEnergyGeometryPreviewService geometryService,
        EnergyGeometryValidator geometryValidator,
        ViewerSceneService? viewerSceneService = null)
        : base(session, ModelEditorDomains.UnstableEnvironmentsEditor, layout)
    {
        this.previewService = previewService ?? throw new ArgumentNullException(nameof(previewService));
        this.geometryService = geometryService ?? throw new ArgumentNullException(nameof(geometryService));
        this.geometryValidator = geometryValidator ?? throw new ArgumentNullException(nameof(geometryValidator));
        this.viewerSceneService = viewerSceneService;
        Table.SetColumns(Columns);
        pairSnapshot = null;
        RebuildRows();
    }

    /// <summary>Gets the last table-action status message.</summary>
    public string? StatusMessage => status.Text;

    /// <summary>Gets a value indicating whether a status message is present.</summary>
    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(StatusMessage);

    /// <inheritdoc />
    protected override IReadOnlyCollection<string> Domains =>
        [ModelEditorDomains.UnstableEnvironment, ModelEditorDomains.InteractionFilter];

    /// <inheritdoc />
    protected override ImmutableArray<UnstableSiteRowModel> GetModels(ProjectModel project)
    {
        EnsurePairCounts(project);
        var sites = project.Structure.Sites.IsDefault
            ? ImmutableArray<CellSite>.Empty
            : project.Structure.Sites;
        return
        [
            .. sites
                .Where(static site => site.Stability == SiteStability.Unstable)
                .Select(site => new UnstableSiteRowModel(site, project.FindEnvironment(site.Id))),
        ];
    }

    /// <inheritdoc />
    protected override Guid GetId(UnstableSiteRowModel model) => model.Site.Id.Value;

    /// <inheritdoc />
    protected override ModelTableRow ToRow(UnstableSiteRowModel model)
    {
        var environment = model.Environment;
        var counts = pairCounts.GetValueOrDefault(model.Site.Id.Value);
        var severity = SeverityFor(model.Site.Id.Value);
        return new ModelTableRow(
            model.Site.Id.Value,
            [
                ModelTableCell.OfText(model.Site.Name),
                ModelTableCell.OfText(environment is null ? "Inherited" : "Custom"),
                ModelTableCell.OfText(
                    (environment?.Cutoff.Value
                        ?? (Project.Model.StableEnvironment ?? StableEnvironment.Default).Cutoff.Value)
                    .ToString("0.###", CultureInfo.InvariantCulture)),
                ModelTableCell.OfNumber(environment?.Filters.IsDefault == false ? environment.Filters.Length : 0),
                ModelTableCell.OfText($"{counts.Images} / {counts.Tables}"),
                ModelTableCell.OfText(severity == ModelRowSeverity.None ? string.Empty : severity.ToString()),
            ],
            severity,
            severity == ModelRowSeverity.None ? string.Empty : severity.ToString());
    }

    /// <inheritdoc />
    protected override ModelDetailViewModel? CreateDetailFor(UnstableSiteRowModel model) =>
        new UnstableEnvironmentDetailViewModel(model, Session, previewService, geometryService, geometryValidator, viewerSceneService);

    /// <inheritdoc />
    protected override bool IsReadOnlyObject(Guid objectId)
    {
        var row = GetModels(Project).FirstOrDefault(candidate => candidate.Site.Id.Value == objectId);
        return row is null || row.Environment is null;
    }

    /// <inheritdoc />
    protected override void AddCore()
    {
        if (!CanEdit)
        {
            return;
        }

        var selectedId = Table.SelectedRow?.ObjectId;
        var target = GetModels(Project)
            .FirstOrDefault(candidate => candidate.Site.Id.Value == selectedId && candidate.Environment is null)
            ?? GetModels(Project).FirstOrDefault(static candidate => candidate.Environment is null);
        if (target is null)
        {
            SetStatus("No inherited unstable site remains; every unstable site already has a custom environment.");
            return;
        }

        SetStatus(null);
        var cutoff = (Project.Model.StableEnvironment ?? StableEnvironment.Default).Cutoff;
        var result = Coordinator.Apply(
            "Add unstable environment",
            (editor, project) => editor.AddUnstableEnvironment(
                project,
                new UnstableEnvironment(target.Site.Id, cutoff, [])));
        if (result.Outcome == EditApplyOutcome.Applied && result.HasChange)
        {
            RequestSelection(target.Site.Id.Value);
        }
    }

    /// <inheritdoc />
    protected override void DuplicateCore(Guid objectId)
    {
        var source = GetModels(Project).FirstOrDefault(candidate => candidate.Site.Id.Value == objectId);
        if (source?.Environment is null)
        {
            return;
        }

        var target = GetModels(Project)
            .FirstOrDefault(candidate => candidate.Environment is null && candidate.Site.Id != source.Site.Id);
        if (target is null)
        {
            SetStatus("No inherited unstable site remains to receive the copied environment.");
            return;
        }

        SetStatus(null);
        var result = Coordinator.Apply(
            "Copy unstable environment",
            (editor, project) => editor.AddUnstableEnvironment(
                project,
                source.Environment with { SiteId = target.Site.Id }));
        if (result.Outcome == EditApplyOutcome.Applied && result.HasChange)
        {
            RequestSelection(target.Site.Id.Value);
        }
    }

    /// <inheritdoc />
    protected override bool RemoveCore(Guid objectId)
    {
        var row = GetModels(Project).FirstOrDefault(candidate => candidate.Site.Id.Value == objectId);
        if (row?.Environment is null)
        {
            return false;
        }

        var result = Coordinator.Apply(
            "Remove unstable environment",
            (editor, project) => editor.RemoveUnstableEnvironment(project, row.Site.Id));
        return result.Outcome == EditApplyOutcome.Applied && result.HasChange;
    }

    /// <inheritdoc />
    public override bool TryNavigate(ModelPath path, NavigationIntent intent)
    {
        var result = base.TryNavigate(path, intent);
        if (result
            && path.Domain == ModelEditorDomains.InteractionFilter
            && Detail is UnstableEnvironmentDetailViewModel detail)
        {
            detail.SelectFilterByCentre(path.ObjectId);
        }

        return result;
    }

    /// <inheritdoc />
    protected override IReadOnlyList<string> GetInspectorDetails(ModelTableRow row)
    {
        var model = GetModels(Project).FirstOrDefault(candidate => candidate.Site.Id.Value == row.ObjectId);
        if (model is null)
        {
            return [];
        }

        var counts = pairCounts.GetValueOrDefault(model.Site.Id.Value);
        return
        [
            $"Mode: {(model.Environment is null ? "Inherited" : "Custom")}",
            $"Cutoff: {(model.Environment?.Cutoff.Value ?? (Project.Model.StableEnvironment ?? StableEnvironment.Default).Cutoff.Value):0.###} Å",
            $"Filters: {model.Environment?.Filters.Length ?? 0}",
            $"Sampled pairs: {counts.Images} image(s), {counts.Tables} table(s)",
        ];
    }

    private void SetStatus(string? message)
    {
        status.Text = message ?? string.Empty;
        AuxiliaryPanel = string.IsNullOrWhiteSpace(message) ? null : status;
        OnPropertyChanged(nameof(StatusMessage));
        OnPropertyChanged(nameof(HasStatusMessage));
    }

    /// <inheritdoc />
    protected override void OnDetailReleased(ModelDetailViewModel? detail)
    {
        if (detail is UnstableEnvironmentDetailViewModel unstableDetail)
        {
            unstableDetail.Dispose();
        }

        base.OnDetailReleased(detail);
    }

    private void EnsurePairCounts(ProjectModel project)
    {
        if (ReferenceEquals(pairSnapshot, project))
        {
            return;
        }

        pairSnapshot = project;
        pairCounts = [];
        if (previewService is null)
        {
            return;
        }

        var pairs = previewService.TryCreatePairPreview(project.Model, 1, 1, 1, out _);
        if (pairs is null)
        {
            return;
        }

        foreach (var group in pairs.Value.GroupBy(static pair => pair.SiteAId))
        {
            var items = group.ToArray();
            pairCounts[group.Key.Value] = (
                items.Sum(static pair => (long)Math.Max(1, pair.EquivalentImages.IsDefault ? 0 : pair.EquivalentImages.Length)),
                items.Select(static pair => pair.EnergyId).Distinct(StringComparer.Ordinal).LongCount());
        }
    }

    private ModelRowSeverity SeverityFor(Guid siteId)
    {
        var diagnostics = Session.ValidationCoordinator.Diagnostics
            .Concat(DiagnosticSummary.Diagnostics)
            .Where(diagnostic => diagnostic.Path is { } path
                && path.ObjectId == siteId
                && path.Domain is ModelEditorDomains.UnstableEnvironment or ModelEditorDomains.InteractionFilter)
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
}
