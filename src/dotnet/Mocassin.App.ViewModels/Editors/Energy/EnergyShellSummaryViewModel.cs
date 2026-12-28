// SPDX-License-Identifier: MIT

using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Mocassin.Symmetry.Energy;

namespace Mocassin.App.ViewModels.Editors.Energy;

/// <summary>
/// Lightweight summary and selected-filter state for the embedded radial-shell preview.
/// </summary>
internal sealed partial class EnergyShellSummaryViewModel : ObservableObject
{
    private EnergyNeighbourShell? shell;
    private double cutoff;
    private IReadOnlyDictionary<Guid, string> siteNames = new Dictionary<Guid, string>();
    private int? selectedFilterIndex;
    private string summaryText = "No shell available.";
    private bool hasData;

    /// <summary>Gets the selected filter index, if any.</summary>
    public int? SelectedFilterIndex => selectedFilterIndex;

    /// <summary>Gets the summary/accessible text.</summary>
    public string SummaryText
    {
        get => summaryText;
        private set => SetProperty(ref summaryText, value);
    }

    /// <summary>Gets a value indicating whether a shell is displayed.</summary>
    public bool HasData
    {
        get => hasData;
        private set => SetProperty(ref hasData, value);
    }

    /// <summary>
    /// Replaces the shell and cutoff.
    /// </summary>
    public void Update(
        EnergyNeighbourShell? value,
        double environmentCutoff,
        IReadOnlyDictionary<Guid, string> names)
    {
        shell = value;
        cutoff = environmentCutoff;
        siteNames = names;
        UpdateSummary();
    }

    /// <summary>
    /// Selects the filter index used to highlight removed points.
    /// </summary>
    public void SelectFilter(int? index)
    {
        selectedFilterIndex = index;
        UpdateSummary();
    }

    private void UpdateSummary()
    {
        if (shell is null)
        {
            HasData = false;
            SummaryText = "No shell available.";
            return;
        }

        HasData = true;
        var removed = selectedFilterIndex is { } selected
            ? shell.Points.Count(point => point.FilterIndices.Contains(selected))
            : 0;
        var distinct = shell.Points
            .GroupBy(point => (point.SiteId, Math.Round(point.DistanceAngstrom, 3)))
            .Count();
        SummaryText = string.Format(
            CultureInfo.InvariantCulture,
            "Cutoff {0:0.###} Å; {1} image(s), {2} site/distance point(s), {3} centre position(s){4}",
            cutoff,
            shell.Points.Length,
            distinct,
            shell.CenterPs.Length,
            removed == 0 ? "." : $"; {removed} removed by the selected filter.");
    }
}
