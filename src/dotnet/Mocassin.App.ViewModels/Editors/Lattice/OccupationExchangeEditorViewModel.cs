// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.ModelTable;
using Mocassin.App.ViewModels.Editors.Usage;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Lattice;
using Mocassin.Core.Model.Structure;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Lattice;

/// <summary>
/// The editable occupation-exchange master-detail editor. The table shows the site, source/target, derived
/// charge delta, usage, and status; the detail edits the four authored fields with raw-id pickers.
/// </summary>
internal sealed class OccupationExchangeEditorViewModel : ModelEditorViewModel<OccupationExchange>
{
    /// <summary>
    /// The exchange table's column policy.
    /// </summary>
    public static readonly IReadOnlyList<ModelColumn> Columns =
    [
        new("Name", ModelColumnWidth.Star(1.8d)),
        new("Site", ModelColumnWidth.Star(1.1d)),
        new("Source", ModelColumnWidth.Star(1.3d)),
        new("Target", ModelColumnWidth.Star(1.3d)),
        new("Δq (e)", ModelColumnWidth.Fixed(90d), SortKind: ModelSortKind.Number),
        new("Usage", ModelColumnWidth.Fixed(70d), SortKind: ModelSortKind.Number),
        new("Status", ModelColumnWidth.Fixed(90d), IsSortable: false),
    ];

    private string? lastEditError;

    /// <summary>
    /// Initializes the occupation-exchange editor.
    /// </summary>
    /// <param name="session">The project session.</param>
    /// <param name="layout">The shell-owned editor pane layout.</param>
    public OccupationExchangeEditorViewModel(ProjectSession session, IEditorPaneLayout layout)
        : base(session, ModelEditorDomains.OccupationExchangesEditor, layout)
    {
        Table.SetColumns(Columns);
        RebuildRows();
    }

    /// <summary>Gets the most recent Add/Duplicate refusal message.</summary>
    public string? LastEditError
    {
        get => lastEditError;
        private set
        {
            if (SetProperty(ref lastEditError, value))
            {
                OnPropertyChanged(nameof(HasLastEditError));
                AuxiliaryPanel = HasLastEditError ? LastEditError : null;
            }
        }
    }

    /// <summary>Gets a value indicating whether the last Add/Duplicate attempt was refused.</summary>
    public bool HasLastEditError => !string.IsNullOrWhiteSpace(LastEditError);

    /// <inheritdoc />
    protected override ImmutableArray<OccupationExchange> GetModels(ProjectModel project) =>
        project.OccupationExchanges.IsDefault
            ? ImmutableArray<OccupationExchange>.Empty
            :
            [
                .. project.OccupationExchanges
                    .OrderBy(static exchange => exchange.Name, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(static exchange => exchange.Id.Value),
            ];

    /// <inheritdoc />
    protected override Guid GetId(OccupationExchange model) => model.Id.Value;

    /// <inheritdoc />
    protected override ModelTableRow ToRow(OccupationExchange model)
    {
        var site = Project.Find(model.SiteId);
        var source = Project.Find(model.SourceParticleId);
        var target = Project.Find(model.TargetParticleId);
        var delta = source is null || target is null
            ? (double?)null
            : target.Charge.Value - source.Charge.Value;
        var diagnostics = DiagnosticsFor(model.Id.Value);
        var advisory = HasSourceNotDefault(model) || HasChargedVacancy(model);
        var severity = diagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            ? ModelRowSeverity.Error
            : diagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Warning) || advisory
                ? ModelRowSeverity.Warning
                : ModelRowSeverity.None;
        return new ModelTableRow(
            model.Id.Value,
            [
                ModelTableCell.OfText(model.Name),
                ModelTableCell.OfText(site?.Name ?? "—"),
                ModelTableCell.OfText(
                    source is null ? "—" : LatticeText.Particle(Project, model.SourceParticleId)),
                ModelTableCell.OfText(
                    target is null ? "—" : LatticeText.Particle(Project, model.TargetParticleId)),
                ModelTableCell.OfNumber(
                    delta ?? 0d,
                    delta is null ? "—" : LatticeText.FormatDelta(delta.Value)),
                ModelTableCell.OfNumber(
                    Usages.Count(ModelObjectRef.OccupationExchange(model.Id))),
                ModelTableCell.OfText(severity == ModelRowSeverity.None ? string.Empty : severity.ToString()),
            ],
            severity,
            severity == ModelRowSeverity.None ? string.Empty : severity.ToString());
    }

    /// <inheritdoc />
    protected override ModelDetailViewModel? CreateDetailFor(OccupationExchange model) =>
        new OccupationExchangeDetailViewModel(model, Project);

    /// <inheritdoc />
    protected override void AddCore()
    {
        LastEditError = null;
        var candidate = Project.Structure.Sites.IsDefault
            ? null
            : Project.Structure.Sites.FirstOrDefault(HasTwoParticleSetFor);
        if (candidate is null)
        {
            LastEditError = "Add a stable site whose particle set has at least two particles first.";
            return;
        }

        var set = Project.Find(candidate.ParticleSetId)!;
        var source = set.ParticleIds[0];
        var target = set.ParticleIds.First(id => id != source);
        AddExchange(candidate.Id, source, target, NextName());
    }

    /// <inheritdoc />
    protected override void DuplicateCore(Guid objectId)
    {
        LastEditError = null;
        var source = Project.Find(OccupationExchangeId.Create(objectId));
        if (source is null)
        {
            return;
        }

        AddExchange(source.SiteId, source.SourceParticleId, source.TargetParticleId, UniqueName(source.Name + " copy"));
    }

    /// <inheritdoc />
    protected override bool RemoveCore(Guid objectId)
    {
        LastEditError = null;
        var result = Coordinator.Apply(
            "Remove occupation exchange",
            (editor, project) => editor.RemoveOccupationExchange(
                project,
                OccupationExchangeId.Create(objectId)));
        if (result.Outcome != EditApplyOutcome.Applied || !result.HasChange)
        {
            LastEditError = result.Message;
            return false;
        }

        return true;
    }

    /// <inheritdoc />
    protected override IReadOnlyList<string> GetInspectorDetails(ModelTableRow row)
    {
        var exchange = Project.Find(OccupationExchangeId.Create(row.ObjectId));
        if (exchange is null)
        {
            return [];
        }

        var site = Project.Find(exchange.SiteId);
        var source = Project.Find(exchange.SourceParticleId);
        var target = Project.Find(exchange.TargetParticleId);
        var delta = source is null || target is null
            ? "—"
            : LatticeText.FormatDelta(target.Charge.Value - source.Charge.Value);
        var reference = ModelObjectRef.OccupationExchange(exchange.Id);
        var direct = Usages.GetDependents(reference).Count(static usage => usage.Kind == ModelUsageKind.Doping);
        var indirect = Usages.GetTransitiveDependents(reference)
            .Where(static usage => usage.Kind == ModelUsageKind.JobTemplate)
            .Select(static usage => usage.Reference.ObjectId)
            .Distinct()
            .Count();
        return
        [
            $"Site: {(site is null ? "—" : site.Name)}",
            $"Source: {LatticeText.Particle(Project, exchange.SourceParticleId)}",
            $"Target: {LatticeText.Particle(Project, exchange.TargetParticleId)}",
            $"Charge delta: {delta}",
            $"Site default: {(DefaultParticle(exchange) is { } id ? LatticeText.Particle(Project, id) : "—")}",
            $"Usages: {direct} doping(s), {indirect} job template(s)",
        ];
    }

    private void AddExchange(
        CellSiteId site,
        ParticleId source,
        ParticleId target,
        string name)
    {
        var id = OccupationExchangeId.New();
        var exchange = new OccupationExchange(id, name, site, source, target);
        var result = Coordinator.Apply(
            "Add occupation exchange",
            (editor, project) => editor.AddOccupationExchange(project, exchange));
        if (result.Outcome != EditApplyOutcome.Applied || !result.HasChange)
        {
            LastEditError = result.Message ?? "The occupation exchange was refused.";
            return;
        }

        LastEditError = null;
        RequestSelection(id.Value);
    }

    private bool HasTwoParticleSetFor(CellSite site) =>
        site.Stability == SiteStability.Stable
        && Project.Find(site.ParticleSetId) is { ParticleIds: { IsDefaultOrEmpty: false } particleIds }
        && particleIds.Distinct().Count() >= 2;

    private bool HasSourceNotDefault(OccupationExchange exchange)
    {
        var site = Project.Find(exchange.SiteId);
        if (site is null
            || site.Stability != SiteStability.Stable
            || Project.Find(site.ParticleSetId) is not { ParticleIds: { IsDefaultOrEmpty: false } })
        {
            return false;
        }

        var defaultParticle = DefaultParticle(exchange);
        return defaultParticle is { } id && exchange.SourceParticleId != id;
    }

    private bool HasChargedVacancy(OccupationExchange exchange)
    {
        return IsChargedVacancy(exchange.SourceParticleId) || IsChargedVacancy(exchange.TargetParticleId);
    }

    private bool IsChargedVacancy(ParticleId id) =>
        Project.Find(id) is { IsVacancy: true } particle && particle.Charge.Value != 0d;

    private ParticleId? DefaultParticle(OccupationExchange exchange) =>
        Project.DefaultBuildingBlock
            .FirstOrDefault(candidate => candidate.SiteId == exchange.SiteId)
            ?.ParticleId;

    private ImmutableArray<Diagnostic> DiagnosticsFor(Guid objectId) =>
        [
            .. Session.ValidationCoordinator.Diagnostics
                .Concat(DiagnosticSummary.Diagnostics)
                .Where(diagnostic => diagnostic.Path is { } path
                    && path.ObjectId == objectId
                    && string.Equals(path.Domain, ModelEditorDomains.OccupationExchange, StringComparison.Ordinal)),
        ];

    private string NextName()
    {
        var names = Names();
        for (var index = 1; ; index++)
        {
            var candidate = string.Create(CultureInfo.InvariantCulture, $"Occupation exchange {index}");
            if (!names.Contains(candidate))
            {
                return candidate;
            }
        }
    }

    private string UniqueName(string baseName)
    {
        var names = Names();
        if (!names.Contains(baseName))
        {
            return baseName;
        }

        for (var suffix = 2; ; suffix++)
        {
            var candidate = string.Create(CultureInfo.InvariantCulture, $"{baseName} {suffix}");
            if (!names.Contains(candidate))
            {
                return candidate;
            }
        }
    }

    private HashSet<string> Names() =>
        Project.OccupationExchanges.IsDefault
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : Project.OccupationExchanges
                .Select(static exchange => exchange.Name)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
}
