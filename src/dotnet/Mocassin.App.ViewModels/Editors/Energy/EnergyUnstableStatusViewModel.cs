// SPDX-License-Identifier: MIT

using CommunityToolkit.Mvvm.ComponentModel;

namespace Mocassin.App.ViewModels.Editors.Energy;

/// <summary>
/// A small status card for unstable-environment table actions that have no selected detail row.
/// </summary>
internal sealed class EnergyUnstableStatusViewModel : ObservableObject
{
    private string text = string.Empty;

    /// <summary>Gets or sets the status text.</summary>
    public string Text
    {
        get => text;
        set => SetProperty(ref text, value ?? string.Empty);
    }
}
