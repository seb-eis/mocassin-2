// SPDX-License-Identifier: MIT

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Editors.ReferencePicker;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Structure;
using Mocassin.Core.Model.Transitions;

namespace Mocassin.App.ViewModels.Editors.Transitions.Kmc;

/// <summary>
/// One ordered kinetic reference-path point. The three fractional components are expression-capable text fields;
/// a reference-site picker fills them with the site's authored fractional position.
/// </summary>
internal sealed class KineticPathPointViewModel : ObservableObject
{
    private readonly Action changed;
    private IReadOnlyList<CellSite> sites = [];
    private int index;
    private string aText;
    private string bText;
    private string cText;
    private string? fieldError;
    private bool isSelected;
    private SiteStability? stability;
    private string siteName = "unresolved";
    private ResolvedPathPosition? resolved;

    /// <summary>
    /// Initializes a path point.
    /// </summary>
    /// <param name="index">The zero-based display index.</param>
    /// <param name="point">The authored fractional point.</param>
    /// <param name="sites">The reference sites offered by the use-site picker.</param>
    /// <param name="changed">The change callback.</param>
    public KineticPathPointViewModel(
        int index,
        Mocassin.Core.Geometry.Fractional3 point,
        IReadOnlyList<CellSite> sites,
        Action changed)
    {
        this.index = index;
        this.changed = changed ?? throw new ArgumentNullException(nameof(changed));
        aText = KineticTransitionRules.Format(point.A);
        bText = KineticTransitionRules.Format(point.B);
        cText = KineticTransitionRules.Format(point.C);
        SitePicker = new ReferencePickerViewModel<CellSiteId>("Use a reference site");
        SetSites(sites);
        UseSiteCommand = new RelayCommand(UseSite, () => SitePicker.Selected is not null);
        SitePicker.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ReferencePickerViewModel<CellSiteId>.Selected))
            {
                UseSiteCommand.NotifyCanExecuteChanged();
            }
        };
    }

    /// <summary>Gets or sets the zero-based display index.</summary>
    public int Index
    {
        get => index;
        set => SetProperty(ref index, value);
    }

    /// <summary>Gets or sets the a component expression.</summary>
    public string AText
    {
        get => aText;
        set
        {
            if (SetProperty(ref aText, value ?? string.Empty))
            {
                changed();
            }
        }
    }

    /// <summary>Gets or sets the b component expression.</summary>
    public string BText
    {
        get => bText;
        set
        {
            if (SetProperty(ref bText, value ?? string.Empty))
            {
                changed();
            }
        }
    }

    /// <summary>Gets or sets the c component expression.</summary>
    public string CText
    {
        get => cText;
        set
        {
            if (SetProperty(ref cText, value ?? string.Empty))
            {
                changed();
            }
        }
    }

    /// <summary>Gets the reference-site picker used by "Use site".</summary>
    public ReferencePickerViewModel<CellSiteId> SitePicker { get; }

    /// <summary>Gets the command that fills the three components from the selected site.</summary>
    public IRelayCommand UseSiteCommand { get; }

    /// <summary>Gets or sets the exact-field parse error.</summary>
    public string? FieldError
    {
        get => fieldError;
        private set
        {
            if (SetProperty(ref fieldError, value))
            {
                OnPropertyChanged(nameof(HasFieldError));
            }
        }
    }

    /// <summary>Gets a value indicating whether the field has an error.</summary>
    public bool HasFieldError => !string.IsNullOrWhiteSpace(FieldError);

    /// <summary>Gets or sets a value indicating whether this point is selected.</summary>
    public bool IsSelected
    {
        get => isSelected;
        set => SetProperty(ref isSelected, value);
    }

    /// <summary>Gets the resolved stability glyph, or an open circle when unresolved.</summary>
    public string StabilityGlyph => stability is { } value ? KineticTransitionRules.Glyph(value) : "○";

    /// <summary>Gets the resolved stability word.</summary>
    public string StabilityWord => stability is { } value ? KineticTransitionRules.Word(value) : "unresolved";

    /// <summary>Gets the resolved owning reference-site name.</summary>
    public string SiteName
    {
        get => siteName;
        private set => SetProperty(ref siteName, value);
    }

    /// <summary>Gets the resolved position, or null when the point is unresolved.</summary>
    public ResolvedPathPosition? Resolved => resolved;

    /// <summary>Gets a value indicating whether the point resolved to one canonical position.</summary>
    public bool IsResolved => resolved is not null;

    /// <summary>
    /// Replaces the reference-site options and preserves the selected value where possible.
    /// </summary>
    /// <param name="value">The offered sites.</param>
    public void SetSites(IReadOnlyList<CellSite> value)
    {
        sites = value ?? throw new ArgumentNullException(nameof(value));
        SitePicker.SetOptions(value.Select(static site => new ReferenceOption<CellSiteId>(site.Id, site.Name)));
    }

    /// <summary>
    /// Applies the resolved position and its stability/owning-site text.
    /// </summary>
    /// <param name="position">The resolved position, or null.</param>
    public void SetResolved(ResolvedPathPosition? position)
    {
        resolved = position;
        stability = position?.Stability;
        SiteName = position is null ? "unresolved" : FindSiteName(position.SiteId);
        OnPropertyChanged(nameof(StabilityGlyph));
        OnPropertyChanged(nameof(StabilityWord));
        OnPropertyChanged(nameof(IsResolved));
    }

    /// <summary>
    /// Sets the exact-field parse error.
    /// </summary>
    /// <param name="message">The error, or null.</param>
    public void SetFieldError(string? message) => FieldError = message;

    private void UseSite()
    {
        if (SitePicker.Selected?.Value is not { } id)
        {
            return;
        }

        var site = sites.FirstOrDefault(candidate => candidate.Id == id);
        if (site is null)
        {
            return;
        }

        aText = KineticTransitionRules.Format(site.Fractional.A);
        bText = KineticTransitionRules.Format(site.Fractional.B);
        cText = KineticTransitionRules.Format(site.Fractional.C);
        OnPropertyChanged(nameof(AText));
        OnPropertyChanged(nameof(BText));
        OnPropertyChanged(nameof(CText));
        changed();
    }

    private string FindSiteName(CellSiteId id) =>
        sites.FirstOrDefault(site => site.Id == id)?.Name ?? id.Value.ToString("D");
}
