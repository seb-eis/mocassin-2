// SPDX-License-Identifier: MIT

using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Editors.ReferencePicker;
using Mocassin.App.ViewModels.Editors.Usage;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Lattice;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Lattice;

/// <summary>
/// The doping detail form. Name, priority, primary exchange, dependent exchange, and the compensation toggle are
/// local until Apply; the raw exchange ids stay separate from the picker display so a loaded invalid value is never
/// silently replaced. The derived charge deltas and required ratio are display only.
/// </summary>
internal sealed class DopingDetailViewModel : ModelDetailViewModel
{
    /// <inheritdoc />
    protected override string? ViewerDomain => ModelEditorDomains.Doping;

    private ProjectModel project;
    private string name;
    private string priorityText;
    private OccupationExchangeId? primaryExchangeId;
    private OccupationExchangeId? dependentExchangeId;
    private bool chargeCompensation;
    private string? nameError;
    private string? priorityError;
    private string? primaryError;
    private string? dependentError;
    private string primaryDeltaText = "—";
    private string dependentDeltaText = "—";
    private string ratioText = "—";
    private string usageText = string.Empty;
    private bool loading;

    /// <summary>
    /// Initializes a doping detail.
    /// </summary>
    /// <param name="doping">The doping to edit.</param>
    /// <param name="project">The current project snapshot.</param>
    public DopingDetailViewModel(Doping doping, ProjectModel project)
        : base(doping.Id.Value)
    {
        this.project = project ?? throw new ArgumentNullException(nameof(project));
        name = doping.Name;
        priorityText = doping.Priority.ToString(CultureInfo.InvariantCulture);
        primaryExchangeId = doping.PrimaryExchangeId;
        dependentExchangeId = doping.DependentExchangeId;
        chargeCompensation = doping.ChargeCompensation;
        PrimaryPicker = new ReferencePickerViewModel<OccupationExchangeId>("Select a primary exchange");
        DependentPicker = new ReferencePickerViewModel<OccupationExchangeId>("Select a dependent exchange");
        PrimaryPicker.PropertyChanged += OnPickerPropertyChanged;
        DependentPicker.PropertyChanged += OnPickerPropertyChanged;
        ClearDependentCommand = new RelayCommand(ClearDependent, () => CanClearDependent);
        RefreshOptionsCore(project);
    }

    /// <summary>Gets or sets the doping name.</summary>
    public string Name
    {
        get => name;
        set
        {
            if (SetProperty(ref name, value ?? string.Empty))
            {
                HasUncommittedChanges = true;
                Recompute();
            }
        }
    }

    /// <summary>Gets or sets the priority text.</summary>
    public string PriorityText
    {
        get => priorityText;
        set
        {
            if (SetProperty(ref priorityText, value ?? string.Empty))
            {
                HasUncommittedChanges = true;
                Recompute();
            }
        }
    }

    /// <summary>Gets or sets a value indicating whether charge compensation is enabled.</summary>
    public bool ChargeCompensation
    {
        get => chargeCompensation;
        set
        {
            if (!SetProperty(ref chargeCompensation, value))
            {
                return;
            }

            if (!value)
            {
                dependentExchangeId = null;
            }

            loading = true;
            try
            {
                SetSelection(DependentPicker, dependentExchangeId);
            }
            finally
            {
                loading = false;
            }

            HasUncommittedChanges = true;
            Recompute();
        }
    }

    /// <summary>Gets the primary-exchange picker.</summary>
    public ReferencePickerViewModel<OccupationExchangeId> PrimaryPicker { get; }

    /// <summary>Gets the dependent-exchange picker.</summary>
    public ReferencePickerViewModel<OccupationExchangeId> DependentPicker { get; }

    /// <summary>Gets the raw primary-exchange id, or <see langword="null"/>.</summary>
    public OccupationExchangeId? RawPrimaryExchangeId => primaryExchangeId;

    /// <summary>Gets the raw dependent-exchange id, or <see langword="null"/>.</summary>
    public OccupationExchangeId? RawDependentExchangeId => dependentExchangeId;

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

    /// <summary>Gets the inline priority error.</summary>
    public string? PriorityError
    {
        get => priorityError;
        private set
        {
            if (SetProperty(ref priorityError, value))
            {
                OnPropertyChanged(nameof(HasPriorityError));
            }
        }
    }

    /// <summary>Gets the inline primary-exchange error.</summary>
    public string? PrimaryError
    {
        get => primaryError;
        private set
        {
            if (SetProperty(ref primaryError, value))
            {
                OnPropertyChanged(nameof(HasPrimaryError));
            }
        }
    }

    /// <summary>Gets the inline dependent-exchange error.</summary>
    public string? DependentError
    {
        get => dependentError;
        private set
        {
            if (SetProperty(ref dependentError, value))
            {
                OnPropertyChanged(nameof(HasDependentError));
            }
        }
    }

    /// <summary>Gets the derived primary charge delta.</summary>
    public string PrimaryDeltaText
    {
        get => primaryDeltaText;
        private set => SetProperty(ref primaryDeltaText, value);
    }

    /// <summary>Gets the derived dependent charge delta.</summary>
    public string DependentDeltaText
    {
        get => dependentDeltaText;
        private set => SetProperty(ref dependentDeltaText, value);
    }

    /// <summary>Gets the required compensation ratio.</summary>
    public string RatioText
    {
        get => ratioText;
        private set => SetProperty(ref ratioText, value);
    }

    /// <summary>Gets the job-template usage summary.</summary>
    public string UsageText
    {
        get => usageText;
        private set => SetProperty(ref usageText, value);
    }

    /// <summary>Gets a value indicating whether the name has an error.</summary>
    public bool HasNameError => !string.IsNullOrWhiteSpace(NameError);

    /// <summary>Gets a value indicating whether the priority has an error.</summary>
    public bool HasPriorityError => !string.IsNullOrWhiteSpace(PriorityError);

    /// <summary>Gets a value indicating whether the primary exchange has an error.</summary>
    public bool HasPrimaryError => !string.IsNullOrWhiteSpace(PrimaryError);

    /// <summary>Gets a value indicating whether the dependent exchange has an error.</summary>
    public bool HasDependentError => !string.IsNullOrWhiteSpace(DependentError);

    /// <summary>Gets a value indicating whether the form fields are editable.</summary>
    public bool CanEditForm => Coordinator?.CanEdit == true && !IsRemoved;

    /// <summary>Gets a value indicating whether the dependent picker accepts input.</summary>
    public bool CanEditDependent => CanEditForm && ChargeCompensation;

    /// <summary>Gets a value indicating whether a loaded dependent can be cleared while compensation is off.</summary>
    public bool CanClearDependent => CanEditForm && !ChargeCompensation && dependentExchangeId is not null;

    /// <summary>Gets the command that clears a loaded dependent when compensation is off.</summary>
    public IRelayCommand ClearDependentCommand { get; }

    /// <inheritdoc />
    public override bool CanApply =>
        base.CanApply
        && !HasNameError
        && !HasPriorityError
        && !HasPrimaryError
        && !HasDependentError
        && primaryExchangeId is not null;

    /// <inheritdoc />
    protected override string Description => "Update doping";

    /// <inheritdoc />
    protected override ProjectEditResult ApplyCore(ProjectEditor editor, ProjectModel projectSnapshot)
    {
        if (!CanApply
            || primaryExchangeId is not { } primary
            || !int.TryParse(PriorityText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var priority))
        {
            return new ProjectEditResult(projectSnapshot, null, []);
        }

        return editor.UpdateDoping(
            projectSnapshot,
            new Doping(
                DopingId.Create(ObjectId),
                Name,
                priority,
                primary,
                ChargeCompensation ? dependentExchangeId : null,
                ChargeCompensation));
    }

    /// <inheritdoc />
    protected override void RevertCore()
    {
        var doping = Coordinator?.Document.Project.Find(DopingId.Create(ObjectId));
        if (doping is null)
        {
            return;
        }

        project = Coordinator!.Document.Project;
        name = doping.Name;
        priorityText = doping.Priority.ToString(CultureInfo.InvariantCulture);
        primaryExchangeId = doping.PrimaryExchangeId;
        dependentExchangeId = doping.DependentExchangeId;
        chargeCompensation = doping.ChargeCompensation;
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(PriorityText));
        OnPropertyChanged(nameof(ChargeCompensation));
        RefreshOptionsCore(project);
    }

    /// <inheritdoc />
    protected override void RefreshOptionsCore(ProjectModel projectSnapshot)
    {
        project = projectSnapshot;
        loading = true;
        try
        {
            var options = ExchangeOptions();
            PrimaryPicker.SetOptions(options);
            DependentPicker.SetOptions(options);
            SetSelection(PrimaryPicker, primaryExchangeId);
            SetSelection(DependentPicker, dependentExchangeId);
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
        OnPropertyChanged(nameof(CanEditDependent));
        OnPropertyChanged(nameof(CanClearDependent));
        NotifyCanApplyChanged();
    }

    /// <inheritdoc />
    protected override void OnCanApplyChanged() => OnPropertyChanged(nameof(CanApply));

    private void OnPickerPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (loading || args.PropertyName != nameof(ReferencePickerViewModel<OccupationExchangeId>.Selected))
        {
            return;
        }

        if (ReferenceEquals(sender, PrimaryPicker))
        {
            primaryExchangeId = PrimaryPicker.Selected?.Value;
        }
        else if (ReferenceEquals(sender, DependentPicker))
        {
            dependentExchangeId = DependentPicker.Selected?.Value;
        }
        else
        {
            return;
        }

        HasUncommittedChanges = true;
        Recompute();
    }

    private IEnumerable<ReferenceOption<OccupationExchangeId>> ExchangeOptions()
    {
        IEnumerable<OccupationExchange> exchanges = project.OccupationExchanges.IsDefault
            ? Enumerable.Empty<OccupationExchange>()
            : project.OccupationExchanges.OrderBy(static exchange => exchange.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var exchange in exchanges)
        {
            var delta = DopingText.Delta(project, exchange.Id);
            yield return new ReferenceOption<OccupationExchangeId>(
                exchange.Id,
                exchange.Name,
                delta is { } value ? $"Δq {LatticeText.FormatDelta(value)}" : null);
        }
    }

    private static void SetSelection(
        ReferencePickerViewModel<OccupationExchangeId> picker,
        OccupationExchangeId? value)
    {
        picker.Selected = value is { } id
            ? picker.FilteredOptions.FirstOrDefault(option => option.Value == id)
            : null;
    }

    private void ClearDependent()
    {
        if (!CanClearDependent)
        {
            return;
        }

        dependentExchangeId = null;
        loading = true;
        try
        {
            SetSelection(DependentPicker, null);
        }
        finally
        {
            loading = false;
        }

        HasUncommittedChanges = true;
        Recompute();
    }

    private void Recompute()
    {
        NameError = ValidateName();
        PriorityError = ValidatePriority();
        PrimaryError = ValidatePrimary();
        DependentError = ValidateDependent();
        PrimaryDeltaText = DopingText.DeltaText(DopingText.Delta(project, primaryExchangeId));
        DependentDeltaText = DopingText.DeltaText(DopingText.Delta(project, dependentExchangeId));
        RatioText = DopingText.RatioText(
            DopingText.Delta(project, primaryExchangeId),
            DopingText.Delta(project, dependentExchangeId),
            ChargeCompensation);
        OnPropertyChanged(nameof(CanClearDependent));
        ClearDependentCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanEditDependent));
        NotifyCanApplyChanged();
    }

    private string? ValidateName()
    {
        if (string.IsNullOrWhiteSpace(Name))
        {
            return "LAT011: a doping name must not be empty.";
        }

        var duplicate = !project.Dopings.IsDefault
            && project.Dopings.Any(candidate =>
                candidate.Id.Value != ObjectId
                && string.Equals(candidate.Name, Name, StringComparison.OrdinalIgnoreCase));
        return duplicate
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"LAT011: the doping name '{Name}' is already used.")
            : null;
    }

    private string? ValidatePriority()
    {
        if (!int.TryParse(PriorityText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var priority))
        {
            return "LAT010: the priority must be an integer from 0 to 9999.";
        }

        if (priority is < 0 or > 9999)
        {
            return "LAT010: the priority must be an integer from 0 to 9999.";
        }

        var duplicate = !project.Dopings.IsDefault
            && project.Dopings.Any(candidate =>
                candidate.Id.Value != ObjectId
                && candidate.Priority == priority);
        return duplicate
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"LAT006: priority {priority} is already used by another doping.")
            : null;
    }

    private string? ValidatePrimary()
    {
        if (primaryExchangeId is not { } id)
        {
            return "Choose a primary exchange.";
        }

        return project.Find(id) is null
            ? "LAT007: the doping references an unknown primary exchange."
            : null;
    }

    private string? ValidateDependent()
    {
        if (!ChargeCompensation)
        {
            return dependentExchangeId is null
                ? null
                : "LAT008: a dependent exchange requires charge compensation to be enabled.";
        }

        if (dependentExchangeId is not { } id)
        {
            return "LAT008: charge compensation requires a dependent exchange.";
        }

        if (project.Find(id) is null)
        {
            return "LAT007: the doping references an unknown dependent exchange.";
        }

        if (primaryExchangeId is not { } primaryId || project.Find(primaryId) is null)
        {
            return null;
        }

        var primaryDelta = DopingText.Delta(project, primaryId);
        var dependentDelta = DopingText.Delta(project, id);
        if (primaryDelta is not { } p ||
            dependentDelta is not { } d ||
            p == 0.0 ||
            d == 0.0 ||
            Math.Sign(p) == Math.Sign(d))
        {
            return "LAT009: compensating exchanges require non-zero charge deltas with opposite signs.";
        }

        return null;
    }

    private void RefreshUsage()
    {
        var reference = ModelObjectRef.Doping(DopingId.Create(ObjectId));
        var count = ModelUsageIndex.Create(project)
            .GetDependents(reference)
            .Where(static usage => usage.Kind == ModelUsageKind.JobTemplate)
            .Select(static usage => usage.Reference.ObjectId)
            .Distinct()
            .Count();
        UsageText = string.Create(CultureInfo.InvariantCulture, $"{count} job template(s)");
    }
}
