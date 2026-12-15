// SPDX-License-Identifier: MIT

using CommunityToolkit.Mvvm.Input;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;

namespace Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;

internal sealed class SiteEnergyInvalidEntryViewModel
{
    public SiteEnergyInvalidEntryViewModel(
        SiteEnergyInvalidEntry entry,
        ParameterizationId? templateId = null,
        Action<ModelPath>? navigate = null)
    {
        Entry = entry ?? throw new ArgumentNullException(nameof(entry));
        RepairPath = entry.Kind switch
        {
            SiteEnergyInvalidKind.UnknownSite => null,
            _ when entry.SiteId is { } siteId && templateId is { } id =>
                new ModelPath(
                    ModelEditorDomains.Parameterization,
                    id.Value,
                    entry.ParticleId is { } particleId
                        ? $"siteEnergies/{siteId.Value:D}/{particleId.Value:D}/energyEv"
                        : $"siteEnergies/{siteId.Value:D}"),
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

    public SiteEnergyInvalidEntry Entry { get; }
    public ModelPath? RepairPath { get; }
    public IRelayCommand OpenRepairCommand { get; }
    public bool HasRepair => RepairPath is not null;
    public string Code => Entry.Code;
    public string Message => Entry.Message;
    public string DisplayText => string.IsNullOrWhiteSpace(Entry.ValuesText)
        ? Entry.Message
        : $"{Entry.Message} Values: {Entry.ValuesText}.";
}
