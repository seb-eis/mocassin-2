// SPDX-License-Identifier: MIT

namespace Mocassin.App.ViewModels.Viewer.Scene;

/// <summary>
/// Energy overlay options for a scene request.
/// </summary>
/// <param name="Enabled">Whether energy coloring is active.</param>
/// <param name="TemplateId">The selected parameterization template, if any.</param>
/// <param name="TemplateName">The selected template display name, if any.</param>
/// <param name="MinimumEnergyEv">The legend minimum in eV.</param>
/// <param name="MaximumEnergyEv">The legend maximum in eV.</param>
internal sealed record ViewerEnergyOverlayOptions(
    bool Enabled = false,
    Guid? TemplateId = null,
    string? TemplateName = null,
    double MinimumEnergyEv = 0,
    double MaximumEnergyEv = 0)
{
    /// <summary>
    /// Gets the disabled overlay option.
    /// </summary>
    public static ViewerEnergyOverlayOptions Disabled { get; } = new();
}
