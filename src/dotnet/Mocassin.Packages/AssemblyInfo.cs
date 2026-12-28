// SPDX-License-Identifier: MIT

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Mocassin.Packages.Tests")]

[assembly: SuppressMessage(
    "Naming",
    "CA1716:Identifiers should not match keywords",
    Justification = "ViewerOccupancyRequest.Default is the documented scene occupancy variant name.",
    Scope = "type",
    Target = "~T:Mocassin.Packages.Visualization.ViewerOccupancyRequest.Default")]
