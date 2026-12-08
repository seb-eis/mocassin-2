// SPDX-License-Identifier: MIT

using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Mocassin.Core.Ids;
using Mocassin.Symmetry.Energy;

namespace Mocassin.App.ViewModels.Editors.Energy;

/// <summary>
/// One aggregated shell point: a site and distance with every filter index that removes it.
/// </summary>
internal sealed class EnergyRingPointViewModel : ObservableObject
{
    private bool isFilteredBySelection;

    /// <summary>
    /// Initializes a shell point.
    /// </summary>
    /// <param name="siteId">The partner site id.</param>
    /// <param name="siteName">The partner site name.</param>
    /// <param name="distance">The distance in ångström.</param>
    /// <param name="angleDegrees">The deterministic display angle.</param>
    /// <param name="filterIndices">The matching filter indices.</param>
    public EnergyRingPointViewModel(
        CellSiteId siteId,
        string siteName,
        double distance,
        double angleDegrees,
        IReadOnlyList<int> filterIndices)
    {
        SiteId = siteId;
        SiteName = siteName;
        Distance = distance;
        AngleDegrees = angleDegrees;
        FilterIndices = filterIndices;
    }

    /// <summary>Gets the partner site id.</summary>
    public CellSiteId SiteId { get; }

    /// <summary>Gets the partner site name.</summary>
    public string SiteName { get; }

    /// <summary>Gets the distance in ångström.</summary>
    public double Distance { get; }

    /// <summary>Gets the deterministic display angle in degrees.</summary>
    public double AngleDegrees { get; }

    /// <summary>Gets the environment filter indices that remove the point.</summary>
    public IReadOnlyList<int> FilterIndices { get; }

    /// <summary>Gets or sets whether the selected filter removes the point.</summary>
    public bool IsFilteredBySelection
    {
        get => isFilteredBySelection;
        set => SetProperty(ref isFilteredBySelection, value);
    }

    /// <summary>Gets the accessible point text.</summary>
    public string AccessibleName => string.Create(
        CultureInfo.InvariantCulture,
        $"{SiteName}, {Distance:0.###} Å{(IsFilteredBySelection ? ", removed by the selected filter" : string.Empty)}");
}

/// <summary>
/// One distance ring label.
/// </summary>
/// <param name="Distance">The ring distance in ångström.</param>
internal sealed record EnergyRingDistanceViewModel(double Distance)
{
    /// <summary>Gets the ring label.</summary>
    public string Label => string.Create(CultureInfo.InvariantCulture, $"{Distance:0.###} Å");
}

/// <summary>
/// The radial environment diagram state. Points are grouped by site and distance; the numeric filter table is
/// authoritative and the summary text is the non-visual equivalent.
/// </summary>
internal sealed partial class EnergyRingDiagramViewModel : ObservableObject
{
    private EnergyNeighbourShell? shell;
    private double cutoff;
    private IReadOnlyDictionary<Guid, string> siteNames = new Dictionary<Guid, string>();
    private int? selectedFilterIndex;
    private string summaryText = "No shell available.";
    private bool hasData;

    /// <summary>Gets the aggregated shell points.</summary>
    public ObservableCollection<EnergyRingPointViewModel> Points { get; } = [];

    /// <summary>Gets the distinct distance rings.</summary>
    public ObservableCollection<EnergyRingDistanceViewModel> Rings { get; } = [];

    /// <summary>Gets the cutoff in ångström.</summary>
    public double Cutoff => cutoff;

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
    /// <param name="value">The shell, or null.</param>
    /// <param name="environmentCutoff">The environment cutoff.</param>
    /// <param name="names">The site-name lookup.</param>
    public void Update(
        EnergyNeighbourShell? value,
        double environmentCutoff,
        IReadOnlyDictionary<Guid, string> names)
    {
        shell = value;
        cutoff = environmentCutoff;
        siteNames = names;
        Rebuild();
    }

    /// <summary>
    /// Selects the filter index used to highlight removed points.
    /// </summary>
    /// <param name="index">The staged filter index, or null.</param>
    public void SelectFilter(int? index)
    {
        selectedFilterIndex = index;
        foreach (var point in Points)
        {
            point.IsFilteredBySelection = index is { } selected && point.FilterIndices.Contains(selected);
        }

        UpdateSummary();
    }

    private void Rebuild()
    {
        Points.Clear();
        Rings.Clear();
        if (shell is null)
        {
            HasData = false;
            SummaryText = "No shell available.";
            return;
        }

        var groups = shell.Points
            .GroupBy(point => new { point.SiteId, Bucket = Math.Round(point.DistanceAngstrom, 3) })
            .Select(group => new
            {
                group.Key.SiteId,
                group.Key.Bucket,
                FilterIndices = group.SelectMany(static point => point.FilterIndices).Distinct().Order().ToArray(),
            })
            .OrderBy(static item => item.Bucket)
            .ThenBy(static item => item.SiteId.Value)
            .ToArray();

        var byDistance = groups.GroupBy(static item => item.Bucket).OrderBy(static group => group.Key).ToArray();
        foreach (var distanceGroup in byDistance)
        {
            Rings.Add(new EnergyRingDistanceViewModel(distanceGroup.Key));
            var items = distanceGroup.ToArray();
            for (var index = 0; index < items.Length; index++)
            {
                var item = items[index];
                var angle = 360d * index / items.Length;
                var point = new EnergyRingPointViewModel(
                    item.SiteId,
                    siteNames.GetValueOrDefault(item.SiteId.Value, item.SiteId.Value.ToString("D", CultureInfo.InvariantCulture)),
                    item.Bucket,
                    angle,
                    item.FilterIndices);
                point.IsFilteredBySelection = selectedFilterIndex is { } selected
                    && item.FilterIndices.Contains(selected);
                Points.Add(point);
            }
        }

        HasData = true;
        UpdateSummary();
    }

    private void UpdateSummary()
    {
        if (shell is null)
        {
            SummaryText = "No shell available.";
            return;
        }

        var removed = Points.Count(static point => point.IsFilteredBySelection);
        SummaryText = string.Format(
            CultureInfo.InvariantCulture,
            "Cutoff {0:0.###} Å; {1} image(s), {2} site/distance point(s), {3} centre position(s){4}",
            cutoff,
            shell.Points.Length,
            Points.Count,
            shell.CenterPs.Length,
            removed == 0 ? "." : $"; {removed} removed by the selected filter.");
    }
}
