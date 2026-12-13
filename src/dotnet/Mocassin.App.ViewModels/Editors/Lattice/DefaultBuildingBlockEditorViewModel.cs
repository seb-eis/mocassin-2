// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.App.ViewModels.Editors.ModelTable;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Lattice;
using Mocassin.Core.Model.Structure;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Lattice;

/// <summary>
/// The read-only default-building-block master-detail editor. The table projects every reference site; the
/// detail shows the derived default, its source rule, the explanation, and the particle-set/site links.
/// </summary>
internal sealed class DefaultBuildingBlockEditorViewModel : ModelEditorViewModel
{
    /// <summary>
    /// The building-block table's column policy.
    /// </summary>
    public static readonly IReadOnlyList<ModelColumn> Columns =
    [
        new("Site", ModelColumnWidth.Star(1.6d)),
        new("Stability", ModelColumnWidth.Fixed(90d)),
        new("Default", ModelColumnWidth.Star(1.6d)),
        new("Source", ModelColumnWidth.Star(2.2d)),
        new("Set", ModelColumnWidth.Star(1.5d)),
        new("Status", ModelColumnWidth.Fixed(90d), IsSortable: false),
    ];

    /// <summary>
    /// Initializes the default-building-block editor.
    /// </summary>
    /// <param name="session">The project session.</param>
    /// <param name="layout">The shell-owned editor pane layout.</param>
    public DefaultBuildingBlockEditorViewModel(ProjectSession session, IEditorPaneLayout layout)
        : base(session, ModelEditorDomains.DefaultBuildingBlockEditor, layout)
    {
        Table.SetColumns(Columns);
        RebuildRows();
    }

    /// <inheritdoc />
    protected override IReadOnlyCollection<string> Domains => [ModelEditorDomains.BuildingBlock];

    /// <inheritdoc />
    protected override bool CanAdd => false;

    /// <inheritdoc />
    protected override bool IsReadOnlyObject(Guid objectId) => true;

    /// <inheritdoc />
    protected override ImmutableArray<ModelTableRow> BuildRows(ProjectModel project)
    {
        var sites = project.Structure.Sites.IsDefault
            ? ImmutableArray<CellSite>.Empty
            : project.Structure.Sites;
        var entries = new Dictionary<CellSiteId, BuildingBlockEntry>();
        foreach (var entry in project.DefaultBuildingBlock)
        {
            entries.TryAdd(entry.SiteId, entry);
        }

        var rows = ImmutableArray.CreateBuilder<ModelTableRow>(sites.Length);
        foreach (var site in sites)
        {
            entries.TryGetValue(site.Id, out var entry);
            var model = BuildingBlockRowModel.Create(project, site, entry);
            var warning = !model.HasDerivedDefault && !model.IsUnstable;
            var severity = warning ? ModelRowSeverity.Warning : ModelRowSeverity.None;
            rows.Add(new ModelTableRow(
                site.Id.Value,
                [
                    ModelTableCell.OfText(model.SiteName),
                    ModelTableCell.OfText(model.StabilityText),
                    ModelTableCell.OfText(model.DefaultText),
                    ModelTableCell.OfText(model.SourceText),
                    ModelTableCell.OfText(model.SetName),
                    ModelTableCell.OfText(warning ? "No default" : string.Empty),
                ],
                severity,
                warning ? "Warning: no default" : string.Empty));
        }

        return rows.ToImmutable();
    }

    /// <inheritdoc />
    protected override ModelDetailViewModel? CreateDetail(ProjectModel project, Guid objectId)
    {
        var site = project.Find(CellSiteId.Create(objectId));
        return site is null
            ? null
            : new BuildingBlockDetailViewModel(project, BuildingBlockRowModel.Create(project, site));
    }

    /// <inheritdoc />
    protected override bool IsValueChanged(ProjectModel previous, ProjectModel current, Guid objectId) =>
        false;

    /// <inheritdoc />
    protected override string? GetDetailMessage(Guid objectId) =>
        "Select a site to see its derived default and links.";

    /// <inheritdoc />
    protected override IReadOnlyList<string> GetInspectorDetails(ModelTableRow row)
    {
        var model = FindRow(row.ObjectId);
        return model is null
            ? []
            :
            [
                $"Site: {model.SiteName}",
                $"Stability: {model.StabilityText}",
                $"Default: {model.DefaultText}",
                $"Source: {model.SourceText}",
                $"Particle set: {model.SetName}",
                $"Default charge: {model.ChargeText}",
                "Read-only derived value; open the particle set to change the first member.",
            ];
    }

    private BuildingBlockRowModel? FindRow(Guid siteId)
    {
        var site = Project.Find(CellSiteId.Create(siteId));
        return site is null ? null : BuildingBlockRowModel.Create(Project, site);
    }
}
