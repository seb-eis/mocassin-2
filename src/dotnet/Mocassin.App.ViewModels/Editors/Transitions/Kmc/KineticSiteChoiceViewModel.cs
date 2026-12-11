// SPDX-License-Identifier: MIT

using Mocassin.Core.Ids;

namespace Mocassin.App.ViewModels.Editors.Transitions.Kmc;

/// <summary>
/// One ordered reference site in the auto-fill source list.
/// </summary>
/// <param name="Id">The reference-site id.</param>
/// <param name="Name">The user-visible site name.</param>
internal sealed record KineticSiteChoiceViewModel(CellSiteId Id, string Name)
{
    /// <summary>Gets the display text.</summary>
    public string DisplayName => Name;
}
