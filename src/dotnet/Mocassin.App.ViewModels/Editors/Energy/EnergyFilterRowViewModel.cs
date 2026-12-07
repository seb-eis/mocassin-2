// SPDX-License-Identifier: MIT

using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Mocassin.App.ViewModels.Editors.Expressions;
using Mocassin.App.ViewModels.Editors.ReferencePicker;
using Mocassin.Core.Geometry;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Energy;
using Mocassin.Core.Model.Structure;
using Mocassin.Core.Units;

namespace Mocassin.App.ViewModels.Editors.Energy;

/// <summary>
/// One form-local interaction-filter row. The row is staged in the editor and becomes an
/// <see cref="InteractionFilter"/> only when the parent form applies.
/// </summary>
internal sealed class EnergyFilterRowViewModel : ObservableObject
{
    private readonly bool stableEnvironment;
    private readonly CellSiteId? fixedSiteA;
    private string startText;
    private string endText;
    private bool isEnabled = true;
    private string? error;
    private string? warning;

    /// <summary>
    /// Initializes a filter row.
    /// </summary>
    /// <param name="filter">The authored filter to load.</param>
    /// <param name="stableSites">The stable sites offered by the pickers.</param>
    /// <param name="stableEnvironment">Whether this is a symmetric stable-environment row.</param>
    /// <param name="fixedSiteA">The fixed centre site for an unstable environment, or null.</param>
    public EnergyFilterRowViewModel(
        InteractionFilter filter,
        IReadOnlyList<CellSite> stableSites,
        bool stableEnvironment,
        CellSiteId? fixedSiteA)
    {
        this.stableEnvironment = stableEnvironment;
        this.fixedSiteA = fixedSiteA;
        startText = Format(filter.Start.Value);
        endText = Format(filter.End.Value);
        SiteAPicker = new ReferencePickerViewModel<CellSiteId>(
            "Select the centre site",
            isEnabled: !fixedSiteA.HasValue);
        SiteBPicker = new ReferencePickerViewModel<CellSiteId>("Select the partner site");
        SiteAPicker.PropertyChanged += OnPickerChanged;
        SiteBPicker.PropertyChanged += OnPickerChanged;
        SetOptions(stableSites);
        Select(SiteAPicker, fixedSiteA ?? filter.SiteAId);
        Select(SiteBPicker, filter.SiteBId);
    }

    /// <summary>
    /// Gets or sets the inclusive start distance text.
    /// </summary>
    public string StartText
    {
        get => startText;
        set
        {
            if (SetProperty(ref startText, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(HasUncommittedChanges));
            }
        }
    }

    /// <summary>
    /// Gets or sets the inclusive end distance text.
    /// </summary>
    public string EndText
    {
        get => endText;
        set
        {
            if (SetProperty(ref endText, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(HasUncommittedChanges));
            }
        }
    }

    /// <summary>
    /// Gets or sets the form-local enabled staging flag.
    /// </summary>
    public bool IsEnabled
    {
        get => isEnabled;
        set
        {
            if (SetProperty(ref isEnabled, value))
            {
                OnPropertyChanged(nameof(HasUncommittedChanges));
            }
        }
    }

    /// <summary>
    /// Gets the centre-site picker.
    /// </summary>
    public ReferencePickerViewModel<CellSiteId> SiteAPicker { get; }

    /// <summary>
    /// Gets the partner-site picker.
    /// </summary>
    public ReferencePickerViewModel<CellSiteId> SiteBPicker { get; }

    /// <summary>
    /// Gets the current validation error.
    /// </summary>
    public string? Error
    {
        get => error;
        private set
        {
            if (SetProperty(ref error, value))
            {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    /// <summary>
    /// Gets the current duplicate/mirror warning.
    /// </summary>
    public string? Warning
    {
        get => warning;
        private set
        {
            if (SetProperty(ref warning, value))
            {
                OnPropertyChanged(nameof(HasWarning));
            }
        }
    }

    /// <summary>Gets a value indicating whether the row has an error.</summary>
    public bool HasError => !string.IsNullOrWhiteSpace(Error);

    /// <summary>Gets a value indicating whether the row has a warning.</summary>
    public bool HasWarning => !string.IsNullOrWhiteSpace(Warning);

    /// <summary>Gets a value indicating whether the row is valid.</summary>
    public bool IsValid => !HasError;

    /// <summary>Gets a value indicating whether the row has uncommitted form state.</summary>
    public bool HasUncommittedChanges => isEnabled || startText.Length > 0 || endText.Length > 0;

    /// <summary>Gets the display text of the centre site.</summary>
    public string SiteAText => SiteAPicker.Selected?.DisplayName ?? "—";

    /// <summary>Gets the display text of the partner site.</summary>
    public string SiteBText => SiteBPicker.Selected?.DisplayName ?? "—";

    /// <summary>
    /// Replaces the picker options after a foreign project change.
    /// </summary>
    /// <param name="stableSites">The current stable sites.</param>
    public void SetOptions(IReadOnlyList<CellSite> stableSites)
    {
        var options = stableSites
            .Select(static site => new ReferenceOption<CellSiteId>(site.Id, site.Name))
            .ToArray();
        SiteAPicker.SetOptions(options);
        SiteBPicker.SetOptions(options);
        if (fixedSiteA.HasValue)
        {
            Select(SiteAPicker, fixedSiteA.Value);
        }

        OnPropertyChanged(nameof(SiteAText));
        OnPropertyChanged(nameof(SiteBText));
    }

    /// <summary>
    /// Validates the row against the current environment cutoff and marks duplicate warnings.
    /// </summary>
    /// <param name="cutoff">The environment cutoff in ångström.</param>
    public void Validate(double cutoff)
    {
        if (!TryBuild(cutoff, out _, out var message))
        {
            Error = message;
            return;
        }

        Error = null;
    }

    /// <summary>
    /// Sets the duplicate warning text.
    /// </summary>
    /// <param name="message">The warning, or null.</param>
    public void SetDuplicateWarning(string? message) => Warning = message;

    /// <summary>
    /// Tries to build the authored filter.
    /// </summary>
    /// <param name="cutoff">The environment cutoff in ångström.</param>
    /// <param name="filter">The built filter on success.</param>
    /// <param name="message">The validation message on failure.</param>
    /// <returns><see langword="true"/> when the row is a valid filter.</returns>
    public bool TryBuild(double cutoff, out InteractionFilter filter, out string? message)
    {
        filter = null!;
        message = null;
        if (!NumericExpression.TryParse(StartText, out var start, out var startError))
        {
            message = $"Start: {startError}";
            return false;
        }

        if (!NumericExpression.TryParse(EndText, out var end, out var endError))
        {
            message = $"End: {endError}";
            return false;
        }

        if (start < 0d)
        {
            message = "Start must be non-negative.";
            return false;
        }

        if (start > end)
        {
            message = "Start must not exceed end.";
            return false;
        }

        if (end > cutoff + GeometryTolerances.DistanceEqualityTolerance)
        {
            message = "End must stay within the environment cutoff.";
            return false;
        }

        if (SiteAPicker.Selected is not { } siteA || SiteBPicker.Selected is not { } siteB)
        {
            message = "Select both the centre and partner sites.";
            return false;
        }

        if (siteA.Value == siteB.Value)
        {
            message = "The filter must reference two distinct sites.";
            return false;
        }

        filter = new InteractionFilter(
            new LengthAngstrom(start),
            new LengthAngstrom(end),
            siteA.Value,
            siteB.Value);
        return true;
    }

    /// <summary>
    /// Gets the canonical duplicate key for the row, or null when the row is not buildable.
    /// </summary>
    /// <param name="cutoff">The environment cutoff.</param>
    /// <returns>The canonical key, or null.</returns>
    internal string? DuplicateKey(double cutoff)
    {
        if (!TryBuild(cutoff, out var filter, out _))
        {
            return null;
        }

        var a = filter.SiteAId.Value;
        var b = filter.SiteBId.Value;
        if (stableEnvironment && a.CompareTo(b) > 0)
        {
            (a, b) = (b, a);
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{filter.Start.Value:R}|{filter.End.Value:R}|{a:D}|{b:D}");
    }

    /// <summary>
    /// Copies the editable values of another row.
    /// </summary>
    /// <param name="source">The source row.</param>
    public void CopyFrom(EnergyFilterRowViewModel source)
    {
        StartText = source.StartText;
        EndText = source.EndText;
        IsEnabled = source.IsEnabled;
        SiteAPicker.Selected = source.SiteAPicker.Selected;
        SiteBPicker.Selected = source.SiteBPicker.Selected;
    }

    private void OnPickerChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(ReferencePickerViewModel<CellSiteId>.Selected))
        {
            OnPropertyChanged(nameof(SiteAText));
            OnPropertyChanged(nameof(SiteBText));
            OnPropertyChanged(nameof(HasUncommittedChanges));
        }
    }

    private static void Select(ReferencePickerViewModel<CellSiteId> picker, CellSiteId id)
    {
        picker.Selected = picker.FilteredOptions.FirstOrDefault(option => option.Value == id);
    }

    private static string Format(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);
}
