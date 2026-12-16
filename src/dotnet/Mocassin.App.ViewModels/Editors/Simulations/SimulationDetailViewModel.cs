// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.Lattice.Preview;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Simulations;
using Mocassin.Core.Model.Transitions;
using Mocassin.Symmetry.Transitions;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Simulations;

/// <summary>
/// The simulation detail form: common/KMC/MMC settings, transition assignment, and the preview panel. The form is
/// local until Apply; kind is chosen only on the uncommitted new form and is immutable afterwards.
/// </summary>
internal sealed partial class SimulationDetailViewModel : ModelDetailViewModel, IDisposable
{
    private static readonly ExecutionFlags authoredMask =
        ExecutionFlags.NoSaving | ExecutionFlags.NoJumpLogging | ExecutionFlags.UseFastExp | ExecutionFlags.Deterministic;

    private readonly ITransitionPreviewService transitionPreview;
    private readonly ISimulationPreviewSource previewSource;
    private readonly IProjectModelHasher modelHasher;
    private readonly IUiDispatcher dispatcher;
    private readonly Action<SimulationId>? onCommitted;
    private ProjectModel project;
    private Simulation? loadedSimulation;
    private SimulationKind kind;
    private bool isNew;
    private bool loading;
    private bool disposed;

    private string name = string.Empty;
    private string temperatureText = string.Empty;
    private string targetMcspText = string.Empty;
    private string writeOutCountText = string.Empty;
    private string timeLimitSecondsText = string.Empty;
    private string minSuccessRateText = string.Empty;
    private string jobCountText = string.Empty;
    private string rngSeed = string.Empty;
    private string instruction = string.Empty;
    private ExecutionFlags flags;

    private string preRunMcspText = string.Empty;
    private bool useFixedNormalization;
    private string normalizationEnergyText = string.Empty;
    private string maxAttemptFrequencyText = string.Empty;
    private string electricFieldModulusText = string.Empty;
    private string directionAText = string.Empty;
    private string directionBText = string.Empty;
    private string directionCText = string.Empty;
    private string selectedDirectionPreset = "Custom";

    private string breakToleranceText = string.Empty;
    private string breakSampleLengthText = string.Empty;
    private string breakSampleIntervalText = string.Empty;
    private string resultSampleText = string.Empty;

    private string dependencyChangedMessage = string.Empty;
    private string transitionSearchText = string.Empty;

    /// <summary>
    /// Initializes a new uncommitted simulation form.
    /// </summary>
    public SimulationDetailViewModel(
        SimulationKind kind,
        string name,
        ProjectModel project,
        ITransitionPreviewService transitionPreview,
        ISimulationPreviewSource previewSource,
        IProjectModelHasher modelHasher,
        IUiDispatcher dispatcher,
        Action<SimulationId>? onCommitted = null)
        : this(
            CreateDraft(kind, name),
            isNew: true,
            project,
            transitionPreview,
            previewSource,
            modelHasher,
            dispatcher,
            onCommitted)
    {
    }

    /// <summary>
    /// Initializes a persisted simulation detail.
    /// </summary>
    public SimulationDetailViewModel(
        Simulation simulation,
        ProjectModel project,
        ITransitionPreviewService transitionPreview,
        ISimulationPreviewSource previewSource,
        IProjectModelHasher modelHasher,
        IUiDispatcher dispatcher,
        Action<SimulationId>? onCommitted = null)
        : this(
            simulation,
            isNew: false,
            project,
            transitionPreview,
            previewSource,
            modelHasher,
            dispatcher,
            onCommitted)
    {
    }

    private SimulationDetailViewModel(
        Simulation simulation,
        bool isNew,
        ProjectModel project,
        ITransitionPreviewService transitionPreview,
        ISimulationPreviewSource previewSource,
        IProjectModelHasher modelHasher,
        IUiDispatcher dispatcher,
        Action<SimulationId>? onCommitted)
        : base(simulation.Id.Value)
    {
        this.project = project ?? throw new ArgumentNullException(nameof(project));
        this.transitionPreview = transitionPreview ?? throw new ArgumentNullException(nameof(transitionPreview));
        this.previewSource = previewSource ?? throw new ArgumentNullException(nameof(previewSource));
        this.modelHasher = modelHasher ?? throw new ArgumentNullException(nameof(modelHasher));
        this.dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        this.onCommitted = onCommitted;
        this.isNew = isNew;
        this.kind = simulation.Kind;
        TransitionOptions = new ObservableCollection<SimulationTransitionOptionViewModel>();
        VisibleTransitions = new ObservableCollection<SimulationTransitionOptionViewModel>();
        InvalidTransitionReferences = new ObservableCollection<SimulationTransitionInvalidRowViewModel>();
        DirectionPresets = ["Custom", "[100]", "[010]", "[001]", "[110]", "[111]"];
        SelectAllTransitionsCommand = new RelayCommand(SelectAllTransitions, () => CanEditForm);
        SelectNoneTransitionsCommand = new RelayCommand(SelectNoneTransitions, () => CanEditForm);
        RemoveDuplicatesCommand = new RelayCommand(RemoveDuplicateTransitions, () => CanEditForm && HasDuplicateReferences);
        ClearInvalidFlagsCommand = new RelayCommand(ClearInvalidFlags, () => CanEditForm && HasInvalidFlags);
        RestoreDefaultsCommand = new RelayCommand(RestoreDefaults, () => CanEditForm);
        InitializeTransitionCommands();
        CreateJobTemplateCommand = new AsyncRelayCommand(CreateJobTemplateAsync, () => CanCreateJobTemplate);
        Preview = new SimulationPreviewViewModel(
            simulation.Id,
            project,
            previewSource,
            modelHasher,
            dispatcher,
            isPersisted: !isNew,
            CurrentCommittedSimulation,
            CreateJobTemplateAsync);
        LoadFrom(simulation, isNew);
    }

    /// <summary>Gets the available matching-kind transitions.</summary>
    public ObservableCollection<SimulationTransitionOptionViewModel> TransitionOptions { get; }

    /// <summary>Gets the visible transitions after the conditional search filter.</summary>
    public ObservableCollection<SimulationTransitionOptionViewModel> VisibleTransitions { get; }

    /// <summary>Gets the loaded invalid transition references.</summary>
    public ObservableCollection<SimulationTransitionInvalidRowViewModel> InvalidTransitionReferences { get; }

    /// <summary>Gets the direction preset labels.</summary>
    public IReadOnlyList<string> DirectionPresets { get; }

    /// <summary>Gets the preview view model.</summary>
    public SimulationPreviewViewModel Preview { get; }

    /// <summary>Gets the ordered direction options for the preset picker.</summary>
    public IReadOnlyList<string> KindOptions { get; } = ["KMC", "MMC"];

    /// <summary>Gets the kind label text.</summary>
    public string KindText => kind == SimulationKind.Kmc ? "KMC" : "MMC";

    /// <summary>Gets or sets the selected kind option label.</summary>
    public string SelectedKindOption
    {
        get => KindText;
        set
        {
            var next = string.Equals(value, "MMC", StringComparison.OrdinalIgnoreCase)
                ? SimulationKind.Mmc
                : SimulationKind.Kmc;
            if (isNew && next != kind)
            {
                Kind = next;
                OnPropertyChanged();
            }
        }
    }

    /// <summary>Gets or sets the simulation kind; only the uncommitted new form can change it.</summary>
    public SimulationKind Kind
    {
        get => kind;
        set
        {
            if (!isNew || !SetProperty(ref kind, value))
            {
                return;
            }

            stagedTransitions.Clear();
            ApplyKindDefaults();
            OnPropertyChanged(nameof(KindText));
            OnPropertyChanged(nameof(SelectedKindOption));
            OnPropertyChanged(nameof(IsKmc));
            OnPropertyChanged(nameof(IsMmc));
            RefreshTransitions();
            Recompute();
        }
    }

    /// <summary>Gets a value indicating whether this is the KMC section.</summary>
    public bool IsKmc => kind == SimulationKind.Kmc;

    /// <summary>Gets a value indicating whether this is the MMC section.</summary>
    public bool IsMmc => kind == SimulationKind.Mmc;

    /// <summary>Gets the MMC equilibrium-detection explanation.</summary>
    public string MmcEquilibriumExplanation { get; } =
        "Equilibrium detection compares the absolute sum of accepted ΔE values in a sample window of "
        + "breakSampleLengthMcsp × mobileCount accepted swaps against |lattice energy| × breakTolerance; "
        + "breakSampleIntervalMcsp sets the spacing between checks. A break tolerance of 0 disables equilibrium "
        + "detection and the sample fields are ignored while disabled.";

    /// <summary>Gets a value indicating whether this is the uncommitted add form.</summary>
    public bool IsNew => isNew;

    /// <summary>Gets a value indicating whether this is a persisted simulation.</summary>
    public bool IsExisting => !isNew;

    /// <inheritdoc />
    public override bool IsNewDetail => IsNew;

    /// <summary>Gets a value indicating whether the form can edit.</summary>
    public bool CanEditForm => Coordinator?.CanEdit == true && !IsRemoved;

    /// <summary>Gets or sets the simulation name.</summary>
    public string Name { get => name; set => SetField(ref name, value, nameof(Name)); }

    /// <summary>Gets or sets the temperature expression text.</summary>
    public string TemperatureText { get => temperatureText; set => SetField(ref temperatureText, value, nameof(TemperatureText)); }

    /// <summary>Gets or sets the target MCSP expression text.</summary>
    public string TargetMcspText { get => targetMcspText; set => SetField(ref targetMcspText, value, nameof(TargetMcspText)); }

    /// <summary>Gets or sets the write-out count expression text.</summary>
    public string WriteOutCountText { get => writeOutCountText; set => SetField(ref writeOutCountText, value, nameof(WriteOutCountText)); }

    /// <summary>Gets or sets the time-limit expression text.</summary>
    public string TimeLimitSecondsText { get => timeLimitSecondsText; set => SetField(ref timeLimitSecondsText, value, nameof(TimeLimitSecondsText)); }

    /// <summary>Gets or sets the minimum-success-rate expression text.</summary>
    public string MinSuccessRateText { get => minSuccessRateText; set => SetField(ref minSuccessRateText, value, nameof(MinSuccessRateText)); }

    /// <summary>Gets or sets the job-count expression text.</summary>
    public string JobCountText { get => jobCountText; set => SetField(ref jobCountText, value, nameof(JobCountText)); }

    /// <summary>Gets or sets the RNG seed text.</summary>
    public string RngSeed { get => rngSeed; set => SetField(ref rngSeed, value, nameof(RngSeed)); }

    /// <summary>Gets or sets the instruction text.</summary>
    public string Instruction { get => instruction; set => SetField(ref instruction, value, nameof(Instruction)); }

    /// <summary>Gets or sets a value indicating whether noSaving is selected.</summary>
    public bool FlagNoSaving
    {
        get => (flags & ExecutionFlags.NoSaving) != 0;
        set => SetFlag(ExecutionFlags.NoSaving, value, nameof(FlagNoSaving));
    }

    /// <summary>Gets or sets a value indicating whether noJumpLogging is selected.</summary>
    public bool FlagNoJumpLogging
    {
        get => (flags & ExecutionFlags.NoJumpLogging) != 0;
        set => SetFlag(ExecutionFlags.NoJumpLogging, value, nameof(FlagNoJumpLogging));
    }

    /// <summary>Gets or sets a value indicating whether useFastExp is selected.</summary>
    public bool FlagUseFastExp
    {
        get => (flags & ExecutionFlags.UseFastExp) != 0;
        set => SetFlag(ExecutionFlags.UseFastExp, value, nameof(FlagUseFastExp));
    }

    /// <summary>Gets or sets a value indicating whether deterministic is selected.</summary>
    public bool FlagDeterministic
    {
        get => (flags & ExecutionFlags.Deterministic) != 0;
        set => SetFlag(ExecutionFlags.Deterministic, value, nameof(FlagDeterministic));
    }

    /// <summary>Gets or sets the pre-run MCSP expression text.</summary>
    public string PreRunMcspText { get => preRunMcspText; set => SetField(ref preRunMcspText, value, nameof(PreRunMcspText)); }

    /// <summary>Gets or sets a value indicating whether normalization uses a fixed value.</summary>
    public bool UseFixedNormalization
    {
        get => useFixedNormalization;
        set
        {
            if (!SetProperty(ref useFixedNormalization, value) || loading)
            {
                return;
            }

            if (!value && !string.IsNullOrEmpty(normalizationEnergyText))
            {
                normalizationEnergyText = string.Empty;
                OnPropertyChanged(nameof(NormalizationEnergyText));
            }

            HasUncommittedChanges = true;
            OnPropertyChanged(nameof(IsNormalizationFieldEnabled));
            Recompute();
        }
    }

    /// <summary>Gets a value indicating whether the fixed normalization field is enabled.</summary>
    public bool IsNormalizationFieldEnabled => CanEditForm && UseFixedNormalization;

    /// <summary>Gets or sets the normalization-energy expression text.</summary>
    public string NormalizationEnergyText { get => normalizationEnergyText; set => SetField(ref normalizationEnergyText, value, nameof(NormalizationEnergyText)); }

    /// <summary>Gets or sets the maximum-attempt-frequency expression text.</summary>
    public string MaxAttemptFrequencyText { get => maxAttemptFrequencyText; set => SetField(ref maxAttemptFrequencyText, value, nameof(MaxAttemptFrequencyText)); }

    /// <summary>Gets or sets the electric-field modulus expression text.</summary>
    public string ElectricFieldModulusText { get => electricFieldModulusText; set => SetField(ref electricFieldModulusText, value, nameof(ElectricFieldModulusText)); }

    /// <summary>Gets or sets the fractional direction A expression.</summary>
    public string DirectionAText { get => directionAText; set => SetDirectionField(ref directionAText, value, nameof(DirectionAText)); }

    /// <summary>Gets or sets the fractional direction B expression.</summary>
    public string DirectionBText { get => directionBText; set => SetDirectionField(ref directionBText, value, nameof(DirectionBText)); }

    /// <summary>Gets or sets the fractional direction C expression.</summary>
    public string DirectionCText { get => directionCText; set => SetDirectionField(ref directionCText, value, nameof(DirectionCText)); }

    /// <summary>Gets or sets the selected crystal-direction preset label.</summary>
    public string SelectedDirectionPreset
    {
        get => selectedDirectionPreset;
        set
        {
            var next = string.IsNullOrWhiteSpace(value) ? "Custom" : value;
            if (!SetProperty(ref selectedDirectionPreset, next) || loading || next == "Custom")
            {
                return;
            }

            if (PresetVector(next) is { } vector)
            {
                loading = true;
                try
                {
                    DirectionAText = FormatDouble(vector.A);
                    DirectionBText = FormatDouble(vector.B);
                    DirectionCText = FormatDouble(vector.C);
                }
                finally
                {
                    loading = false;
                }

                HasUncommittedChanges = true;
                Recompute();
            }
        }
    }

    /// <summary>Gets or sets the break-tolerance expression text.</summary>
    public string BreakToleranceText { get => breakToleranceText; set => SetField(ref breakToleranceText, value, nameof(BreakToleranceText)); }

    /// <summary>Gets or sets the break-sample-length expression text.</summary>
    public string BreakSampleLengthText { get => breakSampleLengthText; set => SetField(ref breakSampleLengthText, value, nameof(BreakSampleLengthText)); }

    /// <summary>Gets or sets the break-sample-interval expression text.</summary>
    public string BreakSampleIntervalText { get => breakSampleIntervalText; set => SetField(ref breakSampleIntervalText, value, nameof(BreakSampleIntervalText)); }

    /// <summary>Gets or sets the result-sample expression text.</summary>
    public string ResultSampleText { get => resultSampleText; set => SetField(ref resultSampleText, value, nameof(ResultSampleText)); }

    /// <summary>Gets or sets the conditional transition search text.</summary>
    public string TransitionSearchText
    {
        get => transitionSearchText;
        set
        {
            if (SetProperty(ref transitionSearchText, value ?? string.Empty))
            {
                RefreshVisibleTransitions();
            }
        }
    }

    /// <summary>Gets the dependency-changed banner text, or an empty string.</summary>
    public string DependencyChangedMessage
    {
        get => dependencyChangedMessage;
        private set
        {
            if (SetProperty(ref dependencyChangedMessage, value))
            {
                OnPropertyChanged(nameof(HasDependencyChangedMessage));
            }
        }
    }

    /// <summary>Gets a value indicating whether the dependency-changed banner is visible.</summary>
    public bool HasDependencyChangedMessage => !string.IsNullOrWhiteSpace(DependencyChangedMessage);

    /// <summary>Gets the command that selects all visible transitions.</summary>
    public IRelayCommand SelectAllTransitionsCommand { get; }

    /// <summary>Gets the command that deselects all visible transitions.</summary>
    public IRelayCommand SelectNoneTransitionsCommand { get; }

    /// <summary>Gets the command that removes later duplicate references.</summary>
    public IRelayCommand RemoveDuplicatesCommand { get; }

    /// <summary>Gets the command that clears loaded non-authored execution flags.</summary>
    public IRelayCommand ClearInvalidFlagsCommand { get; }

    /// <summary>Gets the command that stages the documented defaults.</summary>
    public IRelayCommand RestoreDefaultsCommand { get; }

    /// <summary>Gets the async command that creates a minimal job template from this simulation.</summary>
    public IAsyncRelayCommand CreateJobTemplateCommand { get; }

    /// <summary>Gets a value indicating whether the create-template shortcut is enabled.</summary>
    public bool CanCreateJobTemplate => Preview.CanCreateTemplate;

    /// <inheritdoc />
    public override bool CanApply => base.CanApply && CanEditForm && IsFormValid && !HasDependencyBlockingError;

    /// <inheritdoc />
    public override bool CanRevert => base.CanRevert && CanEditForm;

    /// <summary>Gets the ordered transitions assigned to the simulation.</summary>
    public IReadOnlyList<TransitionRef> StagedTransitions => stagedTransitions;

    /// <summary>
    /// Shows the cross-editor dependency banner.
    /// </summary>
    public void ShowDependencyChanged()
    {
        DependencyChangedMessage =
            "A transition, site, or particle definition used by this simulation changed. Review the assignment and "
            + "compile the preview again.";
    }

    /// <summary>
    /// Clears the dependency banner.
    /// </summary>
    public void ClearDependencyChanged() => DependencyChangedMessage = string.Empty;

    /// <summary>
    /// Refreshes the transition-section validation notes from the shared validation state.
    /// </summary>
    /// <param name="diagnostics">The current validation diagnostics.</param>
    public void RefreshValidationNotes(ImmutableArray<Diagnostic> diagnostics)
    {
        var simulationId = ObjectId;
        sim003Message = diagnostics
            .Where(diagnostic => diagnostic.Code == "SIM003"
                && diagnostic.Path is { } path
                && path.Domain == ModelEditorDomains.Simulation
                && path.ObjectId == simulationId)
            .Select(diagnostic => $"{diagnostic.Code}: {diagnostic.Message}")
            .FirstOrDefault() ?? string.Empty;
        sim038Message = diagnostics
            .Where(diagnostic => diagnostic.Code == "SIM038"
                && diagnostic.Path is { } path
                && path.Domain == ModelEditorDomains.Simulation
                && path.ObjectId == simulationId)
            .Select(diagnostic => $"{diagnostic.Code}: {diagnostic.Message}")
            .FirstOrDefault() ?? string.Empty;
        sim039Message = diagnostics
            .Where(diagnostic => diagnostic.Code == "SIM039"
                && diagnostic.Path is { } path
                && path.Domain == ModelEditorDomains.Model
                && path.Property == "simulations")
            .Select(diagnostic => $"{diagnostic.Code}: {diagnostic.Message}")
            .FirstOrDefault() ?? string.Empty;
        OnPropertyChanged(nameof(Sim003Message));
        OnPropertyChanged(nameof(Sim038Message));
        OnPropertyChanged(nameof(Sim039Message));
        OnPropertyChanged(nameof(HasSim003Message));
        OnPropertyChanged(nameof(HasSim038Message));
        OnPropertyChanged(nameof(HasSim039Message));
    }

    /// <summary>
    /// Refreshes the detail from a project snapshot.
    /// </summary>
    public void RefreshProject(ProjectModel projectSnapshot)
    {
        project = projectSnapshot;
        RefreshTransitions();
        if (!HasUncommittedChanges && !isNew)
        {
            var current = projectSnapshot.Model.Simulations.IsDefault
                ? null
                : projectSnapshot.Model.Simulations.FirstOrDefault(candidate => candidate.Id.Value == ObjectId);
            if (current is null)
            {
                MarkRemoved();
                return;
            }

            LoadFrom(current, isNewValue: false);
        }

        Preview.RefreshProject(projectSnapshot);
        RefreshPreviewCanCreate();
        OnPropertyChanged(nameof(CanCreateJobTemplate));
        CreateJobTemplateCommand.NotifyCanExecuteChanged();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        Preview.Dispose();
    }

    /// <inheritdoc />
    protected override ProjectEditResult ApplyCore(ProjectEditor editor, ProjectModel projectSnapshot)
    {
        if (!TryBuildSimulation(out var simulation))
        {
            return new ProjectEditResult(projectSnapshot, null, []);
        }

        return isNew
            ? editor.AddSimulation(projectSnapshot, simulation)
            : editor.UpdateSimulation(projectSnapshot, simulation);
    }

    /// <inheritdoc />
    protected override void OnCommitted(EditApplyResult result)
    {
        if (result.Outcome != EditApplyOutcome.Applied || !result.HasChange || Coordinator is null)
        {
            return;
        }

        project = Coordinator.Document.Project;
        var current = project.Model.Simulations.IsDefault
            ? null
            : project.Model.Simulations.FirstOrDefault(candidate => candidate.Id.Value == ObjectId);
        if (current is not null)
        {
            LoadFrom(current, isNewValue: false);
            Preview.RefreshProject(project);
        }

        ClearDependencyChanged();
        onCommitted?.Invoke(SimulationId.Create(ObjectId));
    }

    /// <inheritdoc />
    protected override void RevertCore()
    {
        if (isNew)
        {
            LoadFrom(CreateDraft(kind, NextNewName(project)), isNewValue: true);
            return;
        }

        if (Coordinator is null)
        {
            return;
        }

        var current = Coordinator.Document.Project.Model.Simulations.IsDefault
            ? null
            : Coordinator.Document.Project.Model.Simulations.FirstOrDefault(candidate => candidate.Id.Value == ObjectId);
        if (current is null)
        {
            MarkRemoved();
            return;
        }

        LoadFrom(current, isNewValue: false);
    }

    /// <inheritdoc />
    protected override void RefreshOptionsCore(ProjectModel projectSnapshot)
    {
        project = projectSnapshot;
        if (!HasUncommittedChanges && !isNew)
        {
            var current = projectSnapshot.Model.Simulations.IsDefault
                ? null
                : projectSnapshot.Model.Simulations.FirstOrDefault(candidate => candidate.Id.Value == ObjectId);
            if (current is null)
            {
                MarkRemoved();
                return;
            }

            LoadFrom(current, isNewValue: false);
            return;
        }

        RefreshTransitions();
        Preview.RefreshProject(projectSnapshot);
        RefreshPreviewCanCreate();
    }

    /// <inheritdoc />
    protected override void OnAttached()
    {
        OnPropertyChanged(nameof(CanEditForm));
        OnPropertyChanged(nameof(IsNormalizationFieldEnabled));
        OnPropertyChanged(nameof(CanApply));
        Recompute();
    }

    private static Simulation CreateDraft(SimulationKind kind, string name) =>
        kind == SimulationKind.Kmc
            ? new KineticSimulation { Id = SimulationId.New(), Name = name }
            : new MetropolisSimulation { Id = SimulationId.New(), Name = name };

    private void LoadFrom(Simulation simulation, bool isNewValue)
    {
        loading = true;
        try
        {
            isNew = isNewValue;
            loadedSimulation = isNewValue ? null : simulation;
            kind = simulation.Kind;
            name = simulation.Name;
            temperatureText = FormatDouble(simulation.TemperatureK);
            targetMcspText = simulation.TargetMcsp.ToString(CultureInfo.InvariantCulture);
            writeOutCountText = simulation.WriteOutCount.ToString(CultureInfo.InvariantCulture);
            timeLimitSecondsText = simulation.TimeLimitSeconds?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
            minSuccessRateText = simulation.MinSuccessRate is { } min ? FormatDouble(min) : string.Empty;
            jobCountText = simulation.JobCount.ToString(CultureInfo.InvariantCulture);
            rngSeed = simulation.RngSeed ?? string.Empty;
            instruction = simulation.Instruction ?? string.Empty;
            flags = simulation.Flags;
            stagedTransitions = simulation.TransitionIds.IsDefault
                ? []
                : [.. simulation.TransitionIds];
            if (simulation is KineticSimulation kinetic)
            {
                preRunMcspText = kinetic.PreRunMcsp.ToString(CultureInfo.InvariantCulture);
                useFixedNormalization = kinetic.NormalizationEnergyEv is not null;
                normalizationEnergyText = kinetic.NormalizationEnergyEv is { } norm ? FormatDouble(norm) : string.Empty;
                maxAttemptFrequencyText = kinetic.MaxAttemptFrequencyHz is { } max ? FormatDouble(max) : string.Empty;
                electricFieldModulusText = FormatDouble(kinetic.ElectricFieldModulusVm);
                directionAText = FormatDouble(kinetic.ElectricFieldDirection.A);
                directionBText = FormatDouble(kinetic.ElectricFieldDirection.B);
                directionCText = FormatDouble(kinetic.ElectricFieldDirection.C);
                selectedDirectionPreset = PresetFor(kinetic.ElectricFieldDirection);
            }
            else if (simulation is MetropolisSimulation metropolis)
            {
                breakToleranceText = FormatDouble(metropolis.BreakTolerance);
                breakSampleLengthText = metropolis.BreakSampleLengthMcsp.ToString(CultureInfo.InvariantCulture);
                breakSampleIntervalText = metropolis.BreakSampleIntervalMcsp.ToString(CultureInfo.InvariantCulture);
                resultSampleText = metropolis.ResultSampleMcsp.ToString(CultureInfo.InvariantCulture);
            }

            TransitionSearchText = string.Empty;
            OnAllFieldsChanged();
            RefreshTransitions();
            Preview.RefreshProject(project);
            HasUncommittedChanges = isNewValue;
        }
        finally
        {
            loading = false;
        }

        RefreshPreviewCanCreate();
        Recompute();
    }

    private void OnAllFieldsChanged()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Kind));
        OnPropertyChanged(nameof(KindText));
        OnPropertyChanged(nameof(IsNew));
        OnPropertyChanged(nameof(IsExisting));
        OnPropertyChanged(nameof(SelectedKindOption));
        OnPropertyChanged(nameof(IsKmc));
        OnPropertyChanged(nameof(IsMmc));
        OnPropertyChanged(nameof(TemperatureText));
        OnPropertyChanged(nameof(TargetMcspText));
        OnPropertyChanged(nameof(WriteOutCountText));
        OnPropertyChanged(nameof(TimeLimitSecondsText));
        OnPropertyChanged(nameof(MinSuccessRateText));
        OnPropertyChanged(nameof(JobCountText));
        OnPropertyChanged(nameof(RngSeed));
        OnPropertyChanged(nameof(Instruction));
        OnPropertyChanged(nameof(FlagNoSaving));
        OnPropertyChanged(nameof(FlagNoJumpLogging));
        OnPropertyChanged(nameof(FlagUseFastExp));
        OnPropertyChanged(nameof(FlagDeterministic));
        OnPropertyChanged(nameof(PreRunMcspText));
        OnPropertyChanged(nameof(UseFixedNormalization));
        OnPropertyChanged(nameof(NormalizationEnergyText));
        OnPropertyChanged(nameof(IsNormalizationFieldEnabled));
        OnPropertyChanged(nameof(MaxAttemptFrequencyText));
        OnPropertyChanged(nameof(ElectricFieldModulusText));
        OnPropertyChanged(nameof(DirectionAText));
        OnPropertyChanged(nameof(DirectionBText));
        OnPropertyChanged(nameof(DirectionCText));
        OnPropertyChanged(nameof(SelectedDirectionPreset));
        OnPropertyChanged(nameof(BreakToleranceText));
        OnPropertyChanged(nameof(BreakSampleLengthText));
        OnPropertyChanged(nameof(BreakSampleIntervalText));
        OnPropertyChanged(nameof(ResultSampleText));
        OnPropertyChanged(nameof(CanCreateJobTemplate));
    }

    private bool SetField(ref string field, string? value, string propertyName)
    {
        var next = value ?? string.Empty;
        if (!SetProperty(ref field, next, propertyName))
        {
            return false;
        }

        if (loading)
        {
            return true;
        }

        HasUncommittedChanges = true;
        if (propertyName == nameof(Name))
        {
            OnPropertyChanged(nameof(CanCreateJobTemplate));
        }

        Recompute();
        return true;
    }

    private bool SetDirectionField(ref string field, string? value, string propertyName)
    {
        var next = value ?? string.Empty;
        if (!SetProperty(ref field, next, propertyName))
        {
            return false;
        }

        if (loading)
        {
            return true;
        }

        selectedDirectionPreset = "Custom";
        OnPropertyChanged(nameof(SelectedDirectionPreset));
        HasUncommittedChanges = true;
        Recompute();
        return true;
    }

    private void SetFlag(ExecutionFlags flag, bool enabled, string propertyName)
    {
        if (loading)
        {
            flags = enabled ? flags | flag : flags & ~flag;
            OnPropertyChanged(propertyName);
            return;
        }

        var next = enabled ? flags | flag : flags & ~flag;
        if (flags == next)
        {
            return;
        }

        flags = next;
        OnPropertyChanged(propertyName);
        HasUncommittedChanges = true;
        Recompute();
    }
}
