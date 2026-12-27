// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.ComponentModel;
using System.Globalization;
using Mocassin.App.ViewModels.Editors.ReferencePicker;
using Mocassin.App.ViewModels.Editors.Usage;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Lattice;
using Mocassin.Core.Model.Particles;
using Mocassin.Core.Model.Structure;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Lattice;

/// <summary>
/// The occupation-exchange detail form. The four fields are local until Apply; the raw site and particle ids are
/// kept separately from the picker display so a loaded invalid value is never silently replaced.
/// </summary>
internal sealed class OccupationExchangeDetailViewModel : ModelDetailViewModel
{
    private ProjectModel project;
    private string name;
    private CellSiteId? siteId;
    private ParticleId? sourceParticleId;
    private ParticleId? targetParticleId;
    private string? nameError;
    private string? siteError;
    private string? sourceError;
    private string? targetError;
    private string siteDefaultText = "—";
    private string chargeDeltaText = "—";
    private string usageText = string.Empty;
    private string? sourceDefaultWarning;
    private string? chargedVacancyWarning;
    private bool loading;

    /// <summary>
    /// Initializes an exchange detail.
    /// </summary>
    /// <param name="exchange">The exchange to edit.</param>
    /// <param name="project">The current project snapshot.</param>
    public OccupationExchangeDetailViewModel(OccupationExchange exchange, ProjectModel project)
        : base(exchange.Id.Value)
    {
        this.project = project ?? throw new ArgumentNullException(nameof(project));
        name = exchange.Name;
        siteId = exchange.SiteId;
        sourceParticleId = exchange.SourceParticleId;
        targetParticleId = exchange.TargetParticleId;
        SitePicker = new ReferencePickerViewModel<CellSiteId>("Select a stable site");
        SourcePicker = new ReferencePickerViewModel<ParticleId>("Select a source particle");
        TargetPicker = new ReferencePickerViewModel<ParticleId>("Select a target particle");
        SitePicker.PropertyChanged += OnPickerPropertyChanged;
        SourcePicker.PropertyChanged += OnPickerPropertyChanged;
        TargetPicker.PropertyChanged += OnPickerPropertyChanged;
        RefreshOptionsCore(project);
    }

    /// <summary>Gets the exchange name.</summary>
    public string Name
    {
        get => name;
        set
        {
            var next = value ?? string.Empty;
            if (SetProperty(ref name, next))
            {
                HasUncommittedChanges = true;
                Recompute();
            }
        }
    }

    /// <summary>Gets the stable-site picker.</summary>
    public ReferencePickerViewModel<CellSiteId> SitePicker { get; }

    /// <summary>Gets the source-particle picker.</summary>
    public ReferencePickerViewModel<ParticleId> SourcePicker { get; }

    /// <summary>Gets the target-particle picker.</summary>
    public ReferencePickerViewModel<ParticleId> TargetPicker { get; }

    /// <summary>Gets the raw committed site id, or <see langword="null"/>.</summary>
    public CellSiteId? RawSiteId => siteId;

    /// <summary>Gets the raw committed source-particle id, or <see langword="null"/>.</summary>
    public ParticleId? RawSourceParticleId => sourceParticleId;

    /// <summary>Gets the raw committed target-particle id, or <see langword="null"/>.</summary>
    public ParticleId? RawTargetParticleId => targetParticleId;

    /// <summary>Gets the inline name error.</summary>
    public string? NameError
    {
        get => nameError;
        private set
        {
            if (SetProperty(ref nameError, value))
            {
                OnPropertyChanged(nameof(HasNameError));
            }
        }
    }

    /// <summary>Gets the inline site error.</summary>
    public string? SiteError
    {
        get => siteError;
        private set
        {
            if (SetProperty(ref siteError, value))
            {
                OnPropertyChanged(nameof(HasSiteError));
            }
        }
    }

    /// <summary>Gets the inline source error.</summary>
    public string? SourceError
    {
        get => sourceError;
        private set
        {
            if (SetProperty(ref sourceError, value))
            {
                OnPropertyChanged(nameof(HasSourceError));
            }
        }
    }

    /// <summary>Gets the inline target error.</summary>
    public string? TargetError
    {
        get => targetError;
        private set
        {
            if (SetProperty(ref targetError, value))
            {
                OnPropertyChanged(nameof(HasTargetError));
            }
        }
    }

    /// <summary>Gets the derived site-default text.</summary>
    public string SiteDefaultText
    {
        get => siteDefaultText;
        private set => SetProperty(ref siteDefaultText, value);
    }

    /// <summary>Gets the derived charge-delta text.</summary>
    public string ChargeDeltaText
    {
        get => chargeDeltaText;
        private set => SetProperty(ref chargeDeltaText, value);
    }

    /// <summary>Gets the usage summary.</summary>
    public string UsageText
    {
        get => usageText;
        private set => SetProperty(ref usageText, value);
    }

    /// <summary>Gets the source-not-default advisory, or <see langword="null"/>.</summary>
    public string? SourceDefaultWarning
    {
        get => sourceDefaultWarning;
        private set
        {
            if (SetProperty(ref sourceDefaultWarning, value))
            {
                OnPropertyChanged(nameof(HasSourceDefaultWarning));
            }
        }
    }

    /// <summary>Gets the charged-vacancy advisory, or <see langword="null"/>.</summary>
    public string? ChargedVacancyWarning
    {
        get => chargedVacancyWarning;
        private set
        {
            if (SetProperty(ref chargedVacancyWarning, value))
            {
                OnPropertyChanged(nameof(HasChargedVacancyWarning));
            }
        }
    }

    /// <summary>Gets a value indicating whether the name has an error.</summary>
    public bool HasNameError => !string.IsNullOrWhiteSpace(NameError);

    /// <summary>Gets a value indicating whether the site has an error.</summary>
    public bool HasSiteError => !string.IsNullOrWhiteSpace(SiteError);

    /// <summary>Gets a value indicating whether the source has an error.</summary>
    public bool HasSourceError => !string.IsNullOrWhiteSpace(SourceError);

    /// <summary>Gets a value indicating whether the target has an error.</summary>
    public bool HasTargetError => !string.IsNullOrWhiteSpace(TargetError);

    /// <summary>Gets a value indicating whether the source-not-default advisory is present.</summary>
    public bool HasSourceDefaultWarning => !string.IsNullOrWhiteSpace(SourceDefaultWarning);

    /// <summary>Gets a value indicating whether the charged-vacancy advisory is present.</summary>
    public bool HasChargedVacancyWarning => !string.IsNullOrWhiteSpace(ChargedVacancyWarning);

    /// <summary>Gets a value indicating whether the form fields are editable.</summary>
    public bool CanEditForm => Coordinator?.CanEdit == true && !IsRemoved;

    /// <inheritdoc />
    public override bool CanApply =>
        base.CanApply
        && !HasNameError
        && !HasSiteError
        && !HasSourceError
        && !HasTargetError
        && siteId is not null
        && sourceParticleId is not null
        && targetParticleId is not null;

    /// <inheritdoc />
    protected override string Description => "Update occupation exchange";

    /// <inheritdoc />
    protected override ProjectEditResult ApplyCore(ProjectEditor editor, ProjectModel projectSnapshot)
    {
        if (!CanApply
            || siteId is not { } site
            || sourceParticleId is not { } source
            || targetParticleId is not { } target)
        {
            return new ProjectEditResult(projectSnapshot, null, []);
        }

        return editor.UpdateOccupationExchange(
            projectSnapshot,
            new OccupationExchange(
                OccupationExchangeId.Create(ObjectId),
                Name,
                site,
                source,
                target));
    }

    /// <inheritdoc />
    protected override void RevertCore()
    {
        var exchange = Coordinator?.Document.Project.Find(OccupationExchangeId.Create(ObjectId));
        if (exchange is null)
        {
            return;
        }

        project = Coordinator!.Document.Project;
        name = exchange.Name;
        siteId = exchange.SiteId;
        sourceParticleId = exchange.SourceParticleId;
        targetParticleId = exchange.TargetParticleId;
        OnPropertyChanged(nameof(Name));
        RefreshOptionsCore(project);
    }

    /// <inheritdoc />
    protected override void RefreshOptionsCore(ProjectModel projectSnapshot)
    {
        project = projectSnapshot;
        loading = true;
        try
        {
            var sites = project.Structure.Sites.IsDefault
                ? ImmutableArray<CellSite>.Empty
                : project.Structure.Sites;
            SitePicker.SetOptions(sites
                .Where(static site => site.Stability == SiteStability.Stable)
                .Select(site => new ReferenceOption<CellSiteId>(
                    site.Id,
                    site.Name,
                    project.Find(site.ParticleSetId)?.Name)));
            SetSelection(SitePicker, siteId);
            RefreshParticleOptions();
            SetSelection(SourcePicker, sourceParticleId);
            SetSelection(TargetPicker, targetParticleId);
        }
        finally
        {
            loading = false;
        }

        RefreshUsage();
        Recompute();
    }

    /// <inheritdoc />
    protected override void OnAttached()
    {
        OnPropertyChanged(nameof(CanEditForm));
        NotifyCanApplyChanged();
    }

    /// <inheritdoc />
    protected override void OnCanApplyChanged() => OnPropertyChanged(nameof(CanApply));

    private void OnPickerPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (loading || args.PropertyName != nameof(ReferencePickerViewModel<CellSiteId>.Selected))
        {
            return;
        }

        if (ReferenceEquals(sender, SitePicker) && SitePicker.Selected is { } site)
        {
            if (siteId != site.Value)
            {
                siteId = site.Value;
                ResetParticlesForSite(site.Value);
                loading = true;
                try
                {
                    RefreshParticleOptions();
                    SetSelection(SourcePicker, sourceParticleId);
                    SetSelection(TargetPicker, targetParticleId);
                }
                finally
                {
                    loading = false;
                }
            }
        }
        else if (ReferenceEquals(sender, SourcePicker) && SourcePicker.Selected is { } source)
        {
            sourceParticleId = source.Value;
        }
        else if (ReferenceEquals(sender, TargetPicker) && TargetPicker.Selected is { } target)
        {
            targetParticleId = target.Value;
        }
        else
        {
            return;
        }

        HasUncommittedChanges = true;
        Recompute();
    }

    private void ResetParticlesForSite(CellSiteId site)
    {
        var set = ParticleSetFor(site);
        if (set is null || set.ParticleIds.IsDefaultOrEmpty || set.ParticleIds.Length < 2)
        {
            sourceParticleId = null;
            targetParticleId = null;
            return;
        }

        sourceParticleId = set.ParticleIds[0];
        targetParticleId = set.ParticleIds.FirstOrDefault(id => id != sourceParticleId);
        if (targetParticleId == sourceParticleId || targetParticleId is null)
        {
            targetParticleId = null;
        }
    }

    private void RefreshParticleOptions()
    {
        var options = ParticleOptions();
        SourcePicker.SetOptions(options);
        TargetPicker.SetOptions(options);
    }

    private IEnumerable<ReferenceOption<ParticleId>> ParticleOptions()
    {
        var set = siteId is { } id ? ParticleSetFor(id) : null;
        if (set is null || set.ParticleIds.IsDefaultOrEmpty)
        {
            return [];
        }

        return set.ParticleIds.Select(id => new ReferenceOption<ParticleId>(
            id,
            LatticeText.Particle(project, id)));
    }

    private ParticleSet? ParticleSetFor(CellSiteId site) =>
        project.Find(site) is { } cellSite ? project.Find(cellSite.ParticleSetId) : null;

    private static void SetSelection<TReference>(
        ReferencePickerViewModel<TReference> picker,
        TReference? value)
        where TReference : struct
    {
        picker.Selected = value is { } id
            ? picker.FilteredOptions.FirstOrDefault(option => EqualityComparer<TReference>.Default.Equals(option.Value, id))
            : null;
    }

    private void Recompute()
    {
        NameError = ValidateName();
        var site = siteId is { } siteValue ? project.Find(siteValue) : null;
        var stable = site?.Stability == SiteStability.Stable;
        var set = site is null ? null : project.Find(site.ParticleSetId);
        var hasUsableSet = stable && set is not null && !set.ParticleIds.IsDefaultOrEmpty;

        SiteError = siteId is null
            ? "Choose a stable site."
            : site is null
                ? "LAT001: occupation exchange references an unknown site."
                : !stable
                    ? "LAT002: occupation exchange references an unstable site."
                    : !hasUsableSet
                        ? "This site has no usable particle set; fix it in the Sites or Particle sets editor."
                        : null;

        SourceError = sourceParticleId is null
            ? "Choose a source particle."
            : project.Find(sourceParticleId.Value) is null
                ? "LAT001: occupation exchange references an unknown source particle."
                : hasUsableSet && !set!.ParticleIds.Contains(sourceParticleId.Value)
                    ? "LAT003: occupation-exchange source particle is not in the site's particle set."
                    : null;

        TargetError = targetParticleId is null
            ? "Choose a target particle."
            : project.Find(targetParticleId.Value) is null
                ? "LAT001: occupation exchange references an unknown target particle."
                : hasUsableSet && !set!.ParticleIds.Contains(targetParticleId.Value)
                    ? "LAT004: occupation-exchange target particle is not in the site's particle set."
                    : sourceParticleId is not null && sourceParticleId == targetParticleId
                        ? "LAT005: occupation-exchange source and target particles must differ."
                        : null;

        var defaultParticle = hasUsableSet
            ? project.DefaultBuildingBlock.FirstOrDefault(candidate => candidate.SiteId == siteId)
                ?.ParticleId
            : null;
        SiteDefaultText = hasUsableSet && defaultParticle is { } defaultId
            ? LatticeText.Particle(project, defaultId)
            : "—";

        SourceDefaultWarning = hasUsableSet
            && defaultParticle is { } baseline
            && sourceParticleId is { } source
            && source != baseline
            ? "The source is not this site's default occupation; this is legal, but it replaces a minority particle."
            : null;

        ChargedVacancyWarning = BuildChargedVacancyWarning();
        ChargeDeltaText = BuildChargeDeltaText();
        NotifyCanApplyChanged();
    }

    private string? BuildChargedVacancyWarning()
    {
        var parts = new List<string>();
        if (sourceParticleId is { } source && IsChargedVacancy(source))
        {
            parts.Add("the source particle is a charged vacancy");
        }

        if (targetParticleId is { } target && IsChargedVacancy(target))
        {
            parts.Add("the target particle is a charged vacancy");
        }

        return parts.Count == 0
            ? null
            : $"Charged vacancy: {string.Join(" and ", parts)}. The particle editor's PAR004 warning is the related particle check.";
    }

    private bool IsChargedVacancy(ParticleId id) =>
        project.Find(id) is { IsVacancy: true } particle && particle.Charge.Value != 0d;

    private string BuildChargeDeltaText()
    {
        if (sourceParticleId is not { } source || targetParticleId is not { } target)
        {
            return "—";
        }

        var sourceCharge = project.Find(source)?.Charge.Value;
        var targetCharge = project.Find(target)?.Charge.Value;
        return sourceCharge is null || targetCharge is null
            ? "—"
            : string.Create(
                CultureInfo.InvariantCulture,
                $"{LatticeText.FormatDelta(targetCharge.Value - sourceCharge.Value)} (target {LatticeText.FormatCharge(targetCharge.Value)} e − source {LatticeText.FormatCharge(sourceCharge.Value)} e)");
    }

    private string? ValidateName()
    {
        if (string.IsNullOrWhiteSpace(Name))
        {
            return "LAT011: an occupation-exchange name must not be empty.";
        }

        var duplicate = !project.OccupationExchanges.IsDefault
            && project.OccupationExchanges.Any(candidate =>
                candidate.Id.Value != ObjectId
                && string.Equals(candidate.Name, Name, StringComparison.OrdinalIgnoreCase));
        return duplicate
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"LAT011: the occupation-exchange name '{Name}' is already used.")
            : null;
    }

    private void RefreshUsage()
    {
        var reference = ModelObjectRef.OccupationExchange(OccupationExchangeId.Create(ObjectId));
        var index = ModelUsageIndex.Create(project);
        var direct = index.GetDependents(reference).Count(static usage => usage.Kind == ModelUsageKind.Doping);
        var indirect = index.GetTransitiveDependents(reference)
            .Where(static usage => usage.Kind == ModelUsageKind.JobTemplate)
            .Select(static usage => usage.Reference.ObjectId)
            .Distinct()
            .Count();
        UsageText = string.Create(
            CultureInfo.InvariantCulture,
            $"{direct} doping(s), {indirect} job template(s)");
    }
}
