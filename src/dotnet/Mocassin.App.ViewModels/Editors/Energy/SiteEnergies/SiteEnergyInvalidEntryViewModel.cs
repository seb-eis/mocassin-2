// SPDX-License-Identifier: MIT

using CommunityToolkit.Mvvm.Input;
using Mocassin.Core.Diagnostics;

namespace Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;

/// <summary>
/// One invalid-entry card row. The optional repair command navigates to the real owning editor.
/// </summary>
internal sealed class SiteEnergyInvalidEntryViewModel
{
    /// <summary>
    /// Initializes a card row.
    /// </summary>
    /// <param name="entry">The invalid entry.</param>
    /// <param name="navigate">The navigation callback, or null in a headless test.</param>
    public SiteEnergyInvalidEntryViewModel(SiteEnergyInvalidEntry entry, Action<ModelPath>? navigate = null)
    {
        Entry = entry ?? throw new ArgumentNullException(nameof(entry));
        RepairPath = entry.Kind switch
        {
            SiteEnergyInvalidKind.VoidSet when entry.ParticleSetId is { } setId =>
                new ModelPath(ModelEditorDomains.ParticleSet, setId.Value),
            SiteEnergyInvalidKind.UnknownSite => null,
            _ when entry.SiteId is { } siteId =>
                new ModelPath(ModelEditorDomains.SiteEnergySet, siteId.Value),
            _ => null,
        };
        OpenRepairCommand = new RelayCommand(
            () =>
            {
                if (RepairPath is not null)
                {
                    navigate?.Invoke(RepairPath);
                }
            },
            () => RepairPath is not null && navigate is not null);
    }

    /// <summary>Gets the invalid entry.</summary>
    public SiteEnergyInvalidEntry Entry { get; }

    /// <summary>Gets the navigation path to the real repair surface, when one exists.</summary>
    public ModelPath? RepairPath { get; }

    /// <summary>Gets the repair command.</summary>
    public IRelayCommand OpenRepairCommand { get; }

    /// <summary>Gets a value indicating whether a repair navigation is available.</summary>
    public bool HasRepair => RepairPath is not null;

    /// <summary>Gets the stable code.</summary>
    public string Code => Entry.Code;

    /// <summary>Gets the message.</summary>
    public string Message => Entry.Message;

    /// <summary>Gets the display text including values.</summary>
    public string DisplayText => string.IsNullOrWhiteSpace(Entry.ValuesText)
        ? Entry.Message
        : $"{Entry.Message} Values: {Entry.ValuesText}.";
}
