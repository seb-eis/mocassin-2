// SPDX-License-Identifier: MIT

using Avalonia.Controls;
using Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;

namespace Mocassin.App.Views.Editors.Energy.SiteEnergies;

/// <summary>
/// The hosted site-energy section view. The site table selection synchronizes the visible matrix site.
/// </summary>
internal sealed partial class SiteEnergiesSectionView : UserControl
{
    /// <summary>
    /// Initializes the view.
    /// </summary>
    public SiteEnergiesSectionView()
    {
        InitializeComponent();
        siteTable.SelectionChanged += OnTableSelectionChanged;
    }

    private void OnTableSelectionChanged(object? sender, SelectionChangedEventArgs args)
    {
        if (DataContext is not SiteEnergiesSectionViewModel section)
        {
            return;
        }

        if (siteTable.SelectedItem is Mocassin.App.ViewModels.Editors.ModelTable.ModelTableRow row)
        {
            section.Table.UpdateSelection([row]);
        }
    }
}
