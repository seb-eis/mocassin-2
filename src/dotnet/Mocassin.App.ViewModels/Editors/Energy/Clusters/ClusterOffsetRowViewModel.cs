// SPDX-License-Identifier: MIT

using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Mocassin.App.ViewModels.Editors.Expressions;
using Mocassin.App.ViewModels.Editors.ReferencePicker;
using Mocassin.Core.Geometry;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Structure;
using Mocassin.Symmetry.Energy;

namespace Mocassin.App.ViewModels.Editors.Energy.Clusters;

/// <summary>
/// One ordered cluster offset row. The fractional fields are authoritative; the site picker is a convenience.
/// </summary>
internal sealed class ClusterOffsetRowViewModel : ObservableObject
{
    private string aText;
    private string bText;
    private string cText;
    private string resolvedSiteText = "—";
    private string distanceText = "—";
    private string statusText = "Not resolved";
    private string? error;
    private bool hasError;
    private bool isSelected;
    private CellSite? center;

    /// <summary>
    /// Initializes an offset row.
    /// </summary>
    /// <param name="index">The stable display index.</param>
    /// <param name="offset">The fractional offset.</param>
    /// <param name="onChanged">The row-change callback.</param>
    public ClusterOffsetRowViewModel(
        int index,
        Fractional3 offset,
        Action? onChanged = null)
    {
        Index = index;
        aText = Format(offset.A);
        bText = Format(offset.B);
        cText = Format(offset.C);
        Changed = onChanged;
        SitePicker = new ReferencePickerViewModel<CellSiteId>("Pick a site");
        SitePicker.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ReferencePickerViewModel<CellSiteId>.Selected)
                && SitePicker.Selected is { } option
                && center is { } site)
            {
                ApplyPick(option.Value, site);
            }
        };
    }

    /// <summary>Gets or sets the display index.</summary>
    public int Index { get; set; }

    /// <summary>Gets or sets the fractional a expression.</summary>
    public string AText
    {
        get => aText;
        set => SetField(ref aText, value);
    }

    /// <summary>Gets or sets the fractional b expression.</summary>
    public string BText
    {
        get => bText;
        set => SetField(ref bText, value);
    }

    /// <summary>Gets or sets the fractional c expression.</summary>
    public string CText
    {
        get => cText;
        set => SetField(ref cText, value);
    }

    /// <summary>Gets the site picker.</summary>
    public ReferencePickerViewModel<CellSiteId> SitePicker { get; }

    /// <summary>Gets the resolved site text.</summary>
    public string ResolvedSiteText
    {
        get => resolvedSiteText;
        private set => SetProperty(ref resolvedSiteText, value);
    }

    /// <summary>Gets the minimum-image distance text.</summary>
    public string DistanceText
    {
        get => distanceText;
        private set => SetProperty(ref distanceText, value);
    }

    /// <summary>Gets the status/error text.</summary>
    public string StatusText
    {
        get => statusText;
        private set => SetProperty(ref statusText, value);
    }

    /// <summary>Gets the first row error.</summary>
    public string? Error
    {
        get => error;
        private set => SetProperty(ref error, value);
    }

    /// <summary>Gets a value indicating whether this row has an error.</summary>
    public bool HasError
    {
        get => hasError;
        private set => SetProperty(ref hasError, value);
    }

    /// <summary>Gets or sets whether this row is selected.</summary>
    public bool IsSelected
    {
        get => isSelected;
        set => SetProperty(ref isSelected, value);
    }

    /// <summary>Gets the row-change callback.</summary>
    public Action? Changed { get; }

    /// <summary>
    /// Sets the current centre and picker options.
    /// </summary>
    public void SetContext(CellSite? value, IReadOnlyList<CellSite> sites)
    {
        center = value;
        SitePicker.SetOptions(sites.Select(static site => new ReferenceOption<CellSiteId>(site.Id, site.Name)));
    }

    /// <summary>
    /// Parses the current expression fields.
    /// </summary>
    public bool TryGetOffset(out Fractional3 offset, out string? message)
    {
        var aOk = NumericExpression.TryParse(AText, out var a, out var aError);
        var bOk = NumericExpression.TryParse(BText, out var b, out var bError);
        var cOk = NumericExpression.TryParse(CText, out var c, out var cError);
        if (!aOk || !bOk || !cOk)
        {
            offset = default;
            message = aError ?? bError ?? cError ?? "Enter a finite fractional offset.";
            return false;
        }

        offset = new Fractional3(a, b, c);
        message = offset.IsFinite ? null : "The offset must be finite.";
        return message is null;
    }

    /// <summary>
    /// Applies one resolved preview point to the row.
    /// </summary>
    public void ApplyPreview(ClusterGeometryPoint point, string? siteName)
    {
        ResolvedSiteText = point.SiteId is { } id
            ? siteName ?? id.Value.ToString("D", CultureInfo.InvariantCulture)
            : "—";
        DistanceText = point.DistanceAngstrom is { } distance
            ? distance.ToString("0.###", CultureInfo.InvariantCulture) + " Å"
            : "—";
        Error = point.Status switch
        {
            ClusterGeometryPointStatus.Unresolved => "ENM010: the offset does not resolve to one periodic position.",
            ClusterGeometryPointStatus.Unstable => "ENM010: the offset resolves to an unstable site.",
            ClusterGeometryPointStatus.OutOfRange => "ENM010: the offset is outside the centre cutoff.",
            ClusterGeometryPointStatus.Filtered => "ENM010: the offset is removed by a centre filter.",
            ClusterGeometryPointStatus.Duplicate => "ENM009: duplicate surrounding position.",
            ClusterGeometryPointStatus.CentreEquivalent => "ENM011: position equivalent to the centre.",
            _ => null,
        };
        HasError = point.Status != ClusterGeometryPointStatus.Resolved;
        StatusText = point.Status switch
        {
            ClusterGeometryPointStatus.Resolved => "Resolved",
            ClusterGeometryPointStatus.Unresolved => "Unresolved",
            ClusterGeometryPointStatus.Unstable => "Unstable",
            ClusterGeometryPointStatus.OutOfRange => "Out of range",
            ClusterGeometryPointStatus.Filtered => "Filtered",
            ClusterGeometryPointStatus.Duplicate => "Duplicate",
            ClusterGeometryPointStatus.CentreEquivalent => "Centre-equivalent",
            _ => "Unknown",
        };
    }

    /// <summary>
    /// Clears the resolved status.
    /// </summary>
    public void ClearPreview(string? message = null)
    {
        ResolvedSiteText = "—";
        DistanceText = "—";
        StatusText = message ?? "Not resolved";
        Error = message;
        HasError = message is not null;
    }

    private void ApplyPick(CellSiteId siteId, CellSite centre)
    {
        // The picker resolves a reference site, not a P1 image. The detail resolves the site and writes the
        // raw fractional difference; the geometry preview resolves the nearest periodic image.
        PickRequested?.Invoke(this, new ClusterPickRequest(siteId, centre));
    }

    /// <summary>
    /// Raised when the picker selects a site.
    /// </summary>
    public event EventHandler<ClusterPickRequest>? PickRequested;

    /// <summary>
    /// Applies the picked site's fractional offset.
    /// </summary>
    public void ApplyPickedSite(CellSite target, CellSite centre)
    {
        var offset = target.Fractional - centre.Fractional;
        AText = Format(offset.A);
        BText = Format(offset.B);
        CText = Format(offset.C);
    }

    private void SetField(ref string field, string? value)
    {
        if (SetProperty(ref field, value ?? string.Empty))
        {
            Changed?.Invoke();
        }
    }

    private static string Format(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);
}

/// <summary>
/// A request to resolve one picked reference site in a cluster offset row.
/// </summary>
internal sealed record ClusterPickRequest(CellSiteId SiteId, CellSite Centre);
