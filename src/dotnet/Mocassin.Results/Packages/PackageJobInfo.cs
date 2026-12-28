// SPDX-License-Identifier: MIT

namespace Mocassin.Results.Packages;

/// <summary>
/// One denormalized job row read from a published <c>.msl</c> package without decoding its payload.
/// </summary>
/// <param name="JobId">The 1-based full-expansion job identifier.</param>
/// <param name="Kind">The simulation kind (<c>kmc</c> or <c>mmc</c>).</param>
/// <param name="CollectionName">The authored collection name.</param>
/// <param name="ConfigName">The authored configuration name.</param>
/// <param name="TemperatureK">The resolved job temperature in kelvin.</param>
/// <param name="LatticeA">The supercell count along a.</param>
/// <param name="LatticeB">The supercell count along b.</param>
/// <param name="LatticeC">The supercell count along c.</param>
/// <param name="DopingInfo">The canonical <c>doping_info</c> summary, or an empty string.</param>
public sealed record PackageJobInfo(
    int JobId,
    string Kind,
    string CollectionName,
    string ConfigName,
    double TemperatureK,
    int LatticeA,
    int LatticeB,
    int LatticeC,
    string DopingInfo);
