// SPDX-License-Identifier: MIT

using System.Collections.ObjectModel;
using System.Collections.Immutable;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Mocassin.App.ViewModels.Editors.Sites;
using Mocassin.Symmetry.Energy;

namespace Mocassin.App.ViewModels.Editors.Energy.Clusters;

/// <summary>
/// One point in the deterministic 2D cluster projection.
/// </summary>
internal sealed record ClusterMiniPreviewPointViewModel(
    int P,
    double X,
    double Y,
    string Glyph,
    string Label,
    string DistanceText,
    bool IsSelected,
    bool HasWarning);

/// <summary>
/// The read-only 2D cluster preview state. The numeric offset table is authoritative.
/// </summary>
internal sealed partial class ClusterMiniPreviewViewModel : ObservableObject
{
    private string selectedPlane = "a–b";
    private string summaryText = "No cluster geometry to preview.";
    private bool hasData;

    /// <summary>Gets the projected points.</summary>
    public ObservableCollection<ClusterMiniPreviewPointViewModel> Points { get; } = [];

    /// <summary>Gets the plane choices.</summary>
    public IReadOnlyList<string> PlaneChoices { get; } = ["a–b", "a–c", "b–c"];

    /// <summary>Gets or sets the projection plane.</summary>
    public string SelectedPlane
    {
        get => selectedPlane;
        set
        {
            if (SetProperty(ref selectedPlane, value) && lastPreview is not null)
            {
                Apply(lastPreview, lastSites, lastSelectedOffset);
            }
        }
    }

    /// <summary>Gets the accessible summary.</summary>
    public string SummaryText
    {
        get => summaryText;
        private set => SetProperty(ref summaryText, value);
    }

    /// <summary>Gets a value indicating whether a preview is available.</summary>
    public bool HasData
    {
        get => hasData;
        private set => SetProperty(ref hasData, value);
    }

    private ClusterGeometryPreview? lastPreview;
    private IReadOnlyDictionary<Guid, string> lastSites = new Dictionary<Guid, string>();
    private int? lastSelectedOffset;

    /// <summary>
    /// Replaces the preview.
    /// </summary>
    public void Update(
        ClusterGeometryPreview? preview,
        IReadOnlyDictionary<Guid, string> siteNames,
        int? selectedOffset)
    {
        lastPreview = preview;
        lastSites = siteNames;
        lastSelectedOffset = selectedOffset;
        Apply(preview, siteNames, selectedOffset);
    }

    /// <summary>
    /// Selects one offset row.
    /// </summary>
    public void SelectOffset(int? index)
    {
        lastSelectedOffset = index;
        if (lastPreview is not null)
        {
            Apply(lastPreview, lastSites, index);
        }
    }

    private void Apply(
        ClusterGeometryPreview? preview,
        IReadOnlyDictionary<Guid, string> siteNames,
        int? selectedOffset)
    {
        Points.Clear();
        if (preview is null)
        {
            HasData = false;
            SummaryText = "No cluster geometry to preview.";
            return;
        }

        var projected = new List<(int Index, int P, double U, double V, ClusterGeometryPoint Point)>();
        var center = preview.CenterCartesian;
        var (centerU, centerV) = SiteProjection.Project(center.X, center.Y, center.Z, SelectedPlane);
        projected.Add((-1, preview.CenterP, centerU, centerV, new ClusterGeometryPoint(
            -1,
            preview.CenterFractional,
            ClusterGeometryPointStatus.Resolved,
            preview.CenterP,
            preview.CenterSiteId,
            center,
            0d,
            false,
            false,
            false)));
        foreach (var point in preview.Points)
        {
            if (point.Cartesian is not { } cartesian)
            {
                continue;
            }

            var (u, v) = SiteProjection.Project(cartesian.X, cartesian.Y, cartesian.Z, SelectedPlane);
            projected.Add((point.OffsetIndex, point.P, u, v, point));
        }

        if (projected.Count == 0)
        {
            HasData = false;
            SummaryText = "No cluster geometry to preview.";
            return;
        }

        var minU = projected.Min(static item => item.U);
        var maxU = projected.Max(static item => item.U);
        var minV = projected.Min(static item => item.V);
        var maxV = projected.Max(static item => item.V);
        var span = SiteProjection.Canvas - (2 * SiteProjection.Margin);
        foreach (var item in projected)
        {
            var x = SiteProjection.Normalize(item.U, minU, maxU, span);
            var y = SiteProjection.Canvas - SiteProjection.Normalize(item.V, minV, maxV, span);
            var isCenter = item.Index < 0;
            var warning = !isCenter && item.Point.Status != ClusterGeometryPointStatus.Resolved;
            var distance = isCenter
                ? "centre"
                : item.Point.DistanceAngstrom is { } value
                    ? value.ToString("0.###", CultureInfo.InvariantCulture) + " Å"
                    : "unresolved";
            var label = isCenter
                ? "Centre"
                : siteNames.GetValueOrDefault(
                    item.Point.SiteId?.Value ?? Guid.Empty,
                    "site");
            Points.Add(new ClusterMiniPreviewPointViewModel(
                item.P,
                x,
                y,
                isCenter ? "●" : warning ? "!" : "○",
                label,
                distance,
                !isCenter && selectedOffset == item.Index,
                warning));
        }

        var surrounding = preview.Points.Length;
        var warnings = preview.Points.Count(static point => point.Status != ClusterGeometryPointStatus.Resolved);
        var distances = preview.Points
            .Where(static point => point.DistanceAngstrom is not null)
            .Select(static point => point.DistanceAngstrom!.Value)
            .ToArray();
        var range = distances.Length == 0
            ? "no resolved distances"
            : string.Create(
                CultureInfo.InvariantCulture,
                $"distances {distances.Min():0.###}–{distances.Max():0.###} Å");
        SummaryText = string.Create(
            CultureInfo.InvariantCulture,
            $"{surrounding} surrounding point(s), {range}; {warnings} warning(s).");
        HasData = true;
    }
}
