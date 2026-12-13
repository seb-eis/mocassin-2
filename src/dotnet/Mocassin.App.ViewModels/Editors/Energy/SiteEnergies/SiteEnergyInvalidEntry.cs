// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Ids;

namespace Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;

/// <summary>The kind of invalid stored site-energy data shown in the card.</summary>
internal enum SiteEnergyInvalidKind
{
    /// <summary>A set names a site that no longer exists.</summary>
    UnknownSite,

    /// <summary>An entry names a particle that no longer exists.</summary>
    UnknownParticle,

    /// <summary>A site repeats a particle entry.</summary>
    DuplicateEntry,

    /// <summary>A site has more than one set.</summary>
    DuplicateSet,

    /// <summary>A value is non-finite or outside the accepted range.</summary>
    OutOfRange,

    /// <summary>A particle cannot occupy the site.</summary>
    Forbidden,

    /// <summary>An occupation set contains the implicit void particle.</summary>
    VoidSet,
}

/// <summary>
/// One invalid stored site-energy item. The card lists these; the remove-all action omits them.
/// </summary>
internal sealed record SiteEnergyInvalidEntry(
    SiteEnergyInvalidKind Kind,
    string Code,
    string Message,
    CellSiteId? SiteId = null,
    ParticleId? ParticleId = null,
    ParticleSetId? ParticleSetId = null,
    ImmutableArray<double> Values = default)
{
    /// <summary>Gets a value indicating whether the item belongs to the void-set structure repair.</summary>
    public bool IsVoidSet => Kind == SiteEnergyInvalidKind.VoidSet;

    /// <summary>Gets the display values joined for the card.</summary>
    public string ValuesText => Values.IsDefaultOrEmpty
        ? string.Empty
        : string.Join(", ", Values.Select(static value => value.ToString(
            System.Globalization.CultureInfo.InvariantCulture)));
}
