// SPDX-License-Identifier: MIT

using Mocassin.Core.Ids;
using Mocassin.Core.Model.Lattice;
using Mocassin.Core.Model.Structure;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Lattice;

/// <summary>
/// One read-only default-building-block row. The derived entry is looked up from the project's
/// <see cref="ProjectModel.DefaultBuildingBlock"/>; this projection never re-derives the first-particle or void
/// rule.
/// </summary>
/// <param name="SiteId">The reference-site id.</param>
/// <param name="SiteName">The site name.</param>
/// <param name="StabilityText">The stability text.</param>
/// <param name="DefaultText">The derived default particle text, or <c>—</c>.</param>
/// <param name="SourceText">The rule that produced the default.</param>
/// <param name="SetName">The owning particle-set name, or <c>—</c>.</param>
/// <param name="ParticleSetId">The owning particle-set id, if it exists.</param>
/// <param name="DefaultParticleId">The derived default particle id, or <see langword="null"/>.</param>
/// <param name="ChargeText">The derived default particle charge text.</param>
/// <param name="HasDerivedDefault">Whether the project derived a default for this site.</param>
/// <param name="IsUnstable">Whether the site is unstable.</param>
internal sealed record BuildingBlockRowModel(
    CellSiteId SiteId,
    string SiteName,
    string StabilityText,
    string DefaultText,
    string SourceText,
    string SetName,
    ParticleSetId? ParticleSetId,
    ParticleId? DefaultParticleId,
    string ChargeText,
    bool HasDerivedDefault,
    bool IsUnstable)
{
    /// <summary>
    /// Projects one site from the project's derived building block.
    /// </summary>
    /// <param name="project">The current project.</param>
    /// <param name="site">The reference site.</param>
    /// <param name="entry">The derived entry, or <see langword="null"/>.</param>
    /// <returns>The row.</returns>
    public static BuildingBlockRowModel Create(
        ProjectModel project,
        CellSite site,
        BuildingBlockEntry? entry)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(site);

        var particleSet = project.Find(site.ParticleSetId);
        var unstable = site.Stability == SiteStability.Unstable;
        var defaultText = entry is null ? "—" : LatticeText.Particle(project, entry.ParticleId);
        var chargeText = entry is null
            ? "—"
            : LatticeText.FormatCharge(project.Find(entry.ParticleId)?.Charge.Value ?? 0d) + " e";
        var sourceText = unstable
            ? "void (unstable site)"
            : entry is null
                ? "no usable particle set"
                : string.Create(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"first particle of {particleSet?.Name ?? "unknown particle set"}");

        return new BuildingBlockRowModel(
            site.Id,
            site.Name,
            site.Stability.ToString(),
            defaultText,
            sourceText,
            particleSet?.Name ?? "—",
            particleSet?.Id,
            entry?.ParticleId,
            chargeText,
            entry is not null,
            unstable);
    }

    /// <summary>
    /// Projects one site with a single lookup in the project's derived building block.
    /// </summary>
    /// <param name="project">The current project.</param>
    /// <param name="site">The reference site.</param>
    /// <returns>The row.</returns>
    public static BuildingBlockRowModel Create(ProjectModel project, CellSite site)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(site);
        var entry = project.DefaultBuildingBlock.FirstOrDefault(candidate => candidate.SiteId == site.Id);
        return Create(project, site, entry);
    }
}
