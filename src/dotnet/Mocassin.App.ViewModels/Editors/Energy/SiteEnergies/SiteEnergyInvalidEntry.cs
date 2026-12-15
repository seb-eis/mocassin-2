// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Ids;

namespace Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;

internal enum SiteEnergyInvalidKind
{
    UnknownSite,
    UnknownParticle,
    DuplicateEntry,
    OutOfRange,
    Forbidden,
}

internal sealed record SiteEnergyInvalidEntry(
    SiteEnergyInvalidKind Kind,
    string Code,
    string Message,
    CellSiteId? SiteId = null,
    ParticleId? ParticleId = null,
    ImmutableArray<double> Values = default)
{
    public string ValuesText => Values.IsDefaultOrEmpty
        ? string.Empty
        : string.Join(", ", Values.Select(static value => value.ToString(
            System.Globalization.CultureInfo.InvariantCulture)));
}
