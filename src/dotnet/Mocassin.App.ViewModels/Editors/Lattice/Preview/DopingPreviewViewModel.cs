// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Model.Jobs;
using Mocassin.Packages.Jobs;
using Mocassin.Packages.Jobs.Preview;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Lattice.Preview;

/// <summary>
/// The doping preview panel: inputs, explicit compile-to-preview, debounced previews, projections of the shared
/// <see cref="LatticePreview"/>/<see cref="DopingReport"/>/<see cref="JobCountPreview"/>, and the compiled-model
/// staleness state. It never compiles in a preview call and never recomputes a count or a charge.
/// </summary>
internal sealed partial class DopingPreviewViewModel : ObservableObject, IDisposable
{
    private static readonly ImmutableArray<Diagnostic> noDiagnostics = [];

    private readonly ILatticePreviewSource source;
    private readonly IProjectModelHasher modelHasher;
    private readonly IUiDispatcher dispatcher;
    private readonly PreviewScheduler scheduler;
    private ProjectModel project;
    private string? currentHash;
    private LatticePreviewCompilation? compiled;
    private LatticePreview? preview;
    private DopingReport? report;
    private CancellationTokenSource? compileCts;
    private long compileVersion;
    private long previewVersion;
    private bool disposed;
    private int loadingDepth;
    private bool isCompiling;
    private bool isPreviewing;
    private bool isStale;
    private string statusText = "Not compiled — compile to preview.";
    private string? inputError;
    private string supercellA = "10";
    private string supercellB = "10";
    private string supercellC = "10";
    private JobTemplate? selectedTemplate;
    private SimulationChoiceViewModel? selectedSimulation;
    private string? jobCountError;
    private int? jobCountDefault;
    private int? jobCountEffective;
    private long? jobCountTotal;
    private int totalPositions;
    private double totalChargeBefore;
    private double totalChargeAfter;
    private bool isChargeNeutral;

    /// <summary>
    /// Initializes the preview panel for one project snapshot.
    /// </summary>
    /// <param name="project">The current project.</param>
    /// <param name="source">The app-local preview source.</param>
    /// <param name="modelHasher">The app-local model-hash seam.</param>
    /// <param name="timeProvider">The clock that drives the debounce.</param>
    /// <param name="dispatcher">The UI dispatcher.</param>
    public DopingPreviewViewModel(
        ProjectModel project,
        ILatticePreviewSource source,
        IProjectModelHasher modelHasher,
        TimeProvider timeProvider,
        IUiDispatcher dispatcher)
    {
        this.project = project ?? throw new ArgumentNullException(nameof(project));
        this.source = source ?? throw new ArgumentNullException(nameof(source));
        this.modelHasher = modelHasher ?? throw new ArgumentNullException(nameof(modelHasher));
        this.dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        scheduler = new PreviewScheduler(
            timeProvider ?? throw new ArgumentNullException(nameof(timeProvider)),
            dispatcher);
        CompileCommand = new AsyncRelayCommand(CompileAsync, CanCompile);
        PreviewCommand = new AsyncRelayCommand(PreviewNowAsync, CanPreview);
        CancelCommand = new RelayCommand(Cancel, () => IsCompiling || IsPreviewing);
        RefreshProject(project);
    }

    /// <summary>Gets the explicit compile command.</summary>
    public IAsyncRelayCommand CompileCommand { get; }

    /// <summary>Gets the explicit preview command.</summary>
    public IAsyncRelayCommand PreviewCommand { get; }

    /// <summary>Gets the cancel command.</summary>
    public IRelayCommand CancelCommand { get; }

    /// <summary>Raised after a preview success or failure changes the projected report.</summary>
    public event EventHandler? PreviewChanged;

    /// <summary>Gets the editable doping fraction rows in priority order.</summary>
    public ObservableCollection<DopingFractionRowViewModel> Fractions { get; } = [];

    /// <summary>Gets the requested/applied application rows.</summary>
    public ObservableCollection<DopingApplicationRowViewModel> Applications { get; } = [];

    /// <summary>Gets the remaining-population rows.</summary>
    public ObservableCollection<RemainingPopulationRowViewModel> RemainingPopulations { get; } = [];

    /// <summary>Gets the service diagnostics for the current preview attempt.</summary>
    public ObservableCollection<DiagnosticRowViewModel> Diagnostics { get; } = [];

    /// <summary>Gets the available job templates.</summary>
    public ObservableCollection<JobTemplate> Templates { get; } = [];

    /// <summary>Gets a value indicating whether the project has any job template.</summary>
    public bool HasTemplates => Templates.Count > 0;

    /// <summary>Gets the simulations referenced by the selected template's collections.</summary>
    public ObservableCollection<SimulationChoiceViewModel> Simulations { get; } = [];

    /// <summary>Gets the job-count diagnostics.</summary>
    public ObservableCollection<DiagnosticRowViewModel> JobCountDiagnostics { get; } = [];

    /// <summary>Gets or sets the source template; selecting one prefills the first config and the job count.</summary>
    public JobTemplate? SelectedTemplate
    {
        get => selectedTemplate;
        set
        {
            if (IsLoading || ReferenceEquals(selectedTemplate, value))
            {
                return;
            }

            selectedTemplate = value;
            OnPropertyChanged();
            RebuildSimulations(null);
            ApplyTemplateDefaults(value);
        }
    }

    /// <summary>Gets or sets the simulation that scopes the job-count preview.</summary>
    public SimulationChoiceViewModel? SelectedSimulation
    {
        get => selectedSimulation;
        set
        {
            if (IsLoading || ReferenceEquals(selectedSimulation, value))
            {
                return;
            }

            selectedSimulation = value;
            OnPropertyChanged();
            RefreshJobCountPreview();
        }
    }

    /// <summary>Gets or sets supercell A text.</summary>
    public string SupercellA
    {
        get => supercellA;
        set => SetDimension(ref supercellA, value, nameof(SupercellA));
    }

    /// <summary>Gets or sets supercell B text.</summary>
    public string SupercellB
    {
        get => supercellB;
        set => SetDimension(ref supercellB, value, nameof(SupercellB));
    }

    /// <summary>Gets or sets supercell C text.</summary>
    public string SupercellC
    {
        get => supercellC;
        set => SetDimension(ref supercellC, value, nameof(SupercellC));
    }

    /// <summary>Gets the inline input error, or <see langword="null"/>.</summary>
    public string? InputError
    {
        get => inputError;
        private set
        {
            if (SetProperty(ref inputError, value))
            {
                OnPropertyChanged(nameof(HasInputError));
                OnPropertyChanged(nameof(InputsValid));
            }
        }
    }

    /// <summary>Gets a value indicating whether an input error is present.</summary>
    public bool HasInputError => !string.IsNullOrWhiteSpace(InputError);

    /// <summary>Gets a value indicating whether the current inputs can produce a preview.</summary>
    public bool InputsValid => !HasInputError;

    /// <summary>Gets the panel status text.</summary>
    public string StatusText
    {
        get => statusText;
        private set => SetProperty(ref statusText, value);
    }

    /// <summary>Gets a value indicating whether the panel is compiling.</summary>
    public bool IsCompiling
    {
        get => isCompiling;
        private set
        {
            if (SetProperty(ref isCompiling, value))
            {
                NotifyCommands();
            }
        }
    }

    /// <summary>Gets a value indicating whether the panel is previewing.</summary>
    public bool IsPreviewing
    {
        get => isPreviewing;
        private set
        {
            if (SetProperty(ref isPreviewing, value))
            {
                NotifyCommands();
            }
        }
    }

    /// <summary>Gets a value indicating whether the displayed compiled result is stale.</summary>
    public bool IsStale
    {
        get => isStale;
        private set => SetProperty(ref isStale, value);
    }

    /// <summary>Gets a value indicating whether a current compiled handle exists.</summary>
    public bool HasCompiled => compiled is { IsSuccess: true } && !IsStale;

    /// <summary>Gets the compile button label for the current state.</summary>
    public string CompileLabel => HasCompiled ? "Recompile" : "Compile to preview";

    /// <summary>Gets a value indicating whether a report is displayed.</summary>
    public bool HasPreview => preview is not null;

    /// <summary>Gets the last successful preview, or <see langword="null"/>.</summary>
    public LatticePreview? Preview => preview;

    /// <summary>Gets the last successful doping report, or <see langword="null"/>.</summary>
    public DopingReport? Report => report;

    /// <summary>Gets the echoed supercell of the displayed report, or an em dash.</summary>
    public string RequestEchoText => preview is null
        ? "—"
        : string.Create(
            CultureInfo.InvariantCulture,
            $"{preview.Request.A} × {preview.Request.B} × {preview.Request.C}");

    /// <summary>Gets the last successful total position count, or zero.</summary>
    public int TotalPositions
    {
        get => totalPositions;
        private set
        {
            if (SetProperty(ref totalPositions, value))
            {
                OnPropertyChanged(nameof(TotalPositionsText));
            }
        }
    }

    /// <summary>Gets the last successful pre-doping charge, or zero.</summary>
    public double TotalChargeBefore
    {
        get => totalChargeBefore;
        private set
        {
            if (SetProperty(ref totalChargeBefore, value))
            {
                OnPropertyChanged(nameof(TotalChargeBeforeText));
            }
        }
    }

    /// <summary>Gets the last successful post-doping charge, or zero.</summary>
    public double TotalChargeAfter
    {
        get => totalChargeAfter;
        private set
        {
            if (SetProperty(ref totalChargeAfter, value))
            {
                OnPropertyChanged(nameof(TotalChargeAfterText));
            }
        }
    }

    /// <summary>Gets a value indicating whether the last successful lattice is neutral.</summary>
    public bool IsChargeNeutral
    {
        get => isChargeNeutral;
        private set
        {
            if (SetProperty(ref isChargeNeutral, value))
            {
                OnPropertyChanged(nameof(NeutralityText));
            }
        }
    }

    /// <summary>Gets the formatted total position count.</summary>
    public string TotalPositionsText => TotalPositions.ToString(CultureInfo.InvariantCulture);

    /// <summary>Gets the formatted pre-doping charge.</summary>
    public string TotalChargeBeforeText => LatticeText.FormatCharge(TotalChargeBefore) + " e";

    /// <summary>Gets the formatted post-doping charge.</summary>
    public string TotalChargeAfterText => LatticeText.FormatCharge(TotalChargeAfter) + " e";

    /// <summary>Gets the formatted neutrality text.</summary>
    public string NeutralityText => IsChargeNeutral ? "neutral: yes" : "neutral: no";

    /// <summary>Gets a value indicating whether service diagnostics are present.</summary>
    public bool HasDiagnostics => Diagnostics.Count > 0;

    /// <summary>Gets the job-count default count, or <see langword="null"/>.</summary>
    public int? JobCountDefault
    {
        get => jobCountDefault;
        private set
        {
            if (SetProperty(ref jobCountDefault, value))
            {
                OnPropertyChanged(nameof(JobCountDefaultText));
                OnPropertyChanged(nameof(HasJobCountPreview));
            }
        }
    }

    /// <summary>Gets the job-count effective count, or <see langword="null"/>.</summary>
    public int? JobCountEffective
    {
        get => jobCountEffective;
        private set
        {
            if (SetProperty(ref jobCountEffective, value))
            {
                OnPropertyChanged(nameof(JobCountEffectiveText));
                OnPropertyChanged(nameof(HasJobCountPreview));
            }
        }
    }

    /// <summary>Gets the whole-template job total, or <see langword="null"/>.</summary>
    public long? JobCountTotal
    {
        get => jobCountTotal;
        private set
        {
            if (SetProperty(ref jobCountTotal, value))
            {
                OnPropertyChanged(nameof(JobCountTotalText));
                OnPropertyChanged(nameof(HasJobCountPreview));
            }
        }
    }

    /// <summary>Gets a value indicating whether a job-count result is displayed.</summary>
    public bool HasJobCountPreview =>
        JobCountDefault is not null && JobCountEffective is not null && JobCountTotal is not null;

    /// <summary>Gets the formatted default job count.</summary>
    public string JobCountDefaultText => JobCountDefault?.ToString(CultureInfo.InvariantCulture) ?? "—";

    /// <summary>Gets the formatted effective job count.</summary>
    public string JobCountEffectiveText => JobCountEffective?.ToString(CultureInfo.InvariantCulture) ?? "—";

    /// <summary>Gets the formatted total job count.</summary>
    public string JobCountTotalText => JobCountTotal?.ToString(CultureInfo.InvariantCulture) ?? "—";

    /// <summary>Gets the job-count error, or <see langword="null"/>.</summary>
    public string? JobCountError
    {
        get => jobCountError;
        private set
        {
            if (SetProperty(ref jobCountError, value))
            {
                OnPropertyChanged(nameof(HasJobCountError));
            }
        }
    }

    /// <summary>Gets a value indicating whether the job-count section has an error.</summary>
    public bool HasJobCountError => !string.IsNullOrWhiteSpace(JobCountError);

    /// <summary>
    /// Refreshes the panel from a project snapshot. A model-hash change clears a compiled preview and marks it
    /// stale; a metadata-only edit or save leaves it untouched.
    /// </summary>
    /// <param name="value">The current project.</param>
    public void RefreshProject(ProjectModel value)
    {
        ArgumentNullException.ThrowIfNull(value);
        project = value;
        var nextHash = modelHasher.ComputeModel(value);
        var hashChanged = currentHash is not null
            && !string.Equals(currentHash, nextHash, StringComparison.Ordinal);
        currentHash = nextHash;

        if (hashChanged || (compiled is not null && compiled.ProjectModelHash != currentHash))
        {
            CancelInternal();
            var hadCompiledOrCompiling = compiled is not null || IsCompiling;
            if (hadCompiledOrCompiling)
            {
                compiled = null;
                ClearPreview();
                IsStale = true;
                StatusText = "Model changed — compile to preview again.";
            }
        }

        BeginLoading();
        try
        {
            ReconcileFractions();
            RebuildTemplates();
        }
        finally
        {
            EndLoading();
        }

        ValidateInputs();
        NotifyCommands();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        CancelInternal();
        compileCts?.Dispose();
        compileCts = null;
        scheduler.Dispose();
        PreviewChanged = null;
    }

    private bool CanCompile() => !disposed && !IsCompiling && !IsPreviewing;

    private bool CanPreview() =>
        !disposed
        && !IsCompiling
        && !IsPreviewing
        && compiled is { IsSuccess: true }
        && TryBuildInputs(out _, out _, out _);
    private void Cancel()
    {
        CancelInternal();
        if (IsCompiling || IsPreviewing)
        {
            StatusText = "Cancelled.";
        }

        IsCompiling = false;
        IsPreviewing = false;
        NotifyCommands();
    }

    private void CancelInternal()
    {
        compileCts?.Cancel();
        Interlocked.Increment(ref previewVersion);
        scheduler.CancelPending();
    }

    private void NotifyCommands()
    {
        CompileCommand.NotifyCanExecuteChanged();
        PreviewCommand.NotifyCanExecuteChanged();
        CancelCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(HasCompiled));
        OnPropertyChanged(nameof(CompileLabel));
    }
}
