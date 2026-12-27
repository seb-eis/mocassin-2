// SPDX-License-Identifier: MIT

using Mocassin.Core.Diagnostics;

namespace Mocassin.App.ViewModels.Editors.Usage;

/// <summary>
/// One dependent object discovered by the usage index.
/// </summary>
/// <param name="Reference">The dependent object's typed reference.</param>
/// <param name="Kind">The dependency kind.</param>
/// <param name="DisplayName">The object's user-visible name.</param>
/// <param name="Description">A short description used by the dependents list and the inspector.</param>
/// <param name="IsBlocking">Whether this dependent blocks deletion of the target.</param>
/// <param name="IsNavigable">Whether the usage entry has an implemented navigation target.</param>
/// <param name="Property">The optional model-path property/section carried by navigation.</param>
internal sealed record ModelUsageEntry(
    ModelObjectRef Reference,
    ModelUsageKind Kind,
    string DisplayName,
    string Description,
    bool IsBlocking = true,
    bool IsNavigable = true,
    string? Property = null)
{
    /// <summary>
    /// Gets a value indicating whether this is a model energy reference. The site-deletion cascade is offered only
    /// when every blocking dependent is an energy reference and at least one exists; advisory non-blocking
    /// template site-energy usage does not affect eligibility.
    /// </summary>
    public bool IsEnergyReference => Kind == ModelUsageKind.EnergyReference;

    /// <summary>
    /// Gets the navigation path for this usage entry, carrying its optional section/property.
    /// </summary>
    /// <returns>The navigation path.</returns>
    public ModelPath ToPath() => Reference.ToPath(Property);
}
