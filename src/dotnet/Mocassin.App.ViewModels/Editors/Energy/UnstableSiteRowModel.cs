// SPDX-License-Identifier: MIT

using Mocassin.Core.Model.Energy;
using Mocassin.Core.Model.Structure;

namespace Mocassin.App.ViewModels.Editors.Energy;

/// <summary>
/// One unstable-site row: the site and its authored environment, or null when it inherits the stable cutoff.
/// Comparing the record detects a foreign environment edit as well as a site edit.
/// </summary>
/// <param name="Site">The unstable reference site.</param>
/// <param name="Environment">The authored environment, or null for the inherited state.</param>
internal sealed record UnstableSiteRowModel(CellSite Site, UnstableEnvironment? Environment);
