// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Editors.Lattice.Preview;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;
using Mocassin.Core.Model.Simulations;
using Mocassin.Packages.Jobs.Preview;
using Mocassin.Packages.Projects.Validation;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Simulations;

/// <summary>
/// The simulation preview panel: shared compile/statistics, simulation-scoped job counts, the advisory runtime and
/// memory projections, staleness/cancellation, and the create-job-template shortcut command.
/// </summary>
internal sealed partial class SimulationPreviewViewModel : ObservableObject, IDisposable
{
    private readonly SimulationId simulationId;
    private readonly Func<Simulation?> simulationProvider;
    private readonly ISimulationPreviewSource source;
    private readonly IProjectModelHasher modelHasher;
    private readonly IUiDispatcher dispatcher;
    private readonly bool isPersisted;
    private readonly Func<Task> createTemplate;
    private ProjectModel project;
    private string? currentHash;
    private LatticePreviewCompilation? compiled;
    private ModelStatistics? statistics;
    private CancellationTokenSource? cts;
    private long version;
    private bool disposed;
    private bool isCompiling;
    private bool isStale;
    private string statusText;
    private string? jobCountError;
    private int? jobCountDefault;
    private int? jobCountEffective;
    private long? jobCountTotal;
    private JobTemplate? selectedTemplate;
    private bool canCreateTemplate;
    private string? shortcutMessage;
    private long? estimatedMemoryBytes;
    private long? estimatedPositions;
    private int cellCountA = 10;
    private int cellCountB = 10;
    private int cellCountC = 10;

    /// <summary>
    /// Initializes the preview panel.
    /// </summary>
    public SimulationPreviewViewModel(
        SimulationId simulationId,
        ProjectModel project,
        ISimulationPreviewSource source,
        IProjectModelHasher modelHasher,
        IUiDispatcher dispatcher,
        bool isPersisted,
        Func<Simulation?> simulationProvider,
        Func<Task> createTemplate)
    {
        this.simulationId = simulationId;
        this.project = project ?? throw new ArgumentNullException(nameof(project));
        this.source = source ?? throw new ArgumentNullException(nameof(source));
        this.modelHasher = modelHasher ?? throw new ArgumentNullException(nameof(modelHasher));
        this.dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        this.isPersisted = isPersisted;
        this.simulationProvider = simulationProvider ?? throw new ArgumentNullException(nameof(simulationProvider));
        this.createTemplate = createTemplate ?? throw new ArgumentNullException(nameof(createTemplate));
        statusText = isPersisted ? "Not compiled — compile to preview." : "Save the simulation to preview.";
        CompileCommand = new AsyncRelayCommand(CompileAsync, CanCompile);
        CancelCommand = new RelayCommand(Cancel, () => IsCompiling);
        CreateJobTemplateCommand = new AsyncRelayCommand(createTemplate, () => CanCreateTemplate && !disposed);
        RefreshProject(project);
    }

    /// <summary>Gets the explicit compile command.</summary>
    public IAsyncRelayCommand CompileCommand { get; }

    /// <summary>Gets the cancel command.</summary>
    public IRelayCommand CancelCommand { get; }

    /// <summary>Gets the create-job-template shortcut command.</summary>
    public IAsyncRelayCommand CreateJobTemplateCommand { get; }

    /// <summary>Gets the bound job templates.</summary>
    public ObservableCollection<JobTemplate> Templates { get; } = [];

    /// <summary>Gets the compile/statistics diagnostics.</summary>
    public ObservableCollection<DiagnosticRowViewModel> Diagnostics { get; } = [];

    /// <summary>Gets the job-count diagnostics.</summary>
    public ObservableCollection<DiagnosticRowViewModel> JobCountDiagnostics { get; } = [];

    /// <summary>Gets or sets the selected bound job template.</summary>
    public JobTemplate? SelectedTemplate
    {
        get => selectedTemplate;
        set
        {
            if (ReferenceEquals(selectedTemplate, value))
            {
                return;
            }

            selectedTemplate = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSelectedTemplate));
            OnPropertyChanged(nameof(TemplateMessage));
            RefreshJobCountPreview();
            if (compiled is { IsSuccess: true } && !IsStale)
            {
                RefreshStatistics(compiled);
            }
        }
    }

    /// <summary>Gets a value indicating whether a bound template is selected.</summary>
    public bool HasSelectedTemplate => SelectedTemplate is not null;

    /// <summary>Gets a value indicating whether any bound template exists.</summary>
    public bool HasBoundTemplates => Templates.Count > 0;

    /// <summary>Gets the no-bound-template message.</summary>
    public string TemplateMessage => Templates.Count == 0
        ? "No job template references this simulation."
        : string.Empty;

    /// <summary>Gets the panel status text.</summary>
    public string StatusText
    {
        get => statusText;
        private set => SetProperty(ref statusText, value);
    }

    /// <summary>Gets a value indicating whether a compile is running.</summary>
    public bool IsCompiling
    {
        get => isCompiling;
        private set
        {
            if (SetProperty(ref isCompiling, value))
            {
                CompileCommand.NotifyCanExecuteChanged();
                CancelCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>Gets a value indicating whether the displayed compiled result is stale.</summary>
    public bool IsStale
    {
        get => isStale;
        private set
        {
            if (SetProperty(ref isStale, value))
            {
                OnPropertyChanged(nameof(HasCompiled));
                OnPropertyChanged(nameof(CompileLabel));
            }
        }
    }

    /// <summary>Gets a value indicating whether a current compiled handle exists.</summary>
    public bool HasCompiled => compiled is { IsSuccess: true } && !IsStale;

    /// <summary>Gets the compile button label.</summary>
    public string CompileLabel => HasCompiled ? "Recompile" : "Compile to preview";

    /// <summary>Gets the current job-count default count.</summary>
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

    /// <summary>Gets the current job-count effective count.</summary>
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

    /// <summary>Gets the current whole-template job total.</summary>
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
    public bool HasJobCountPreview => JobCountDefault is not null;

    /// <summary>Gets the formatted default job count.</summary>
    public string JobCountDefaultText => JobCountDefault?.ToString(CultureInfo.InvariantCulture) ?? "—";

    /// <summary>Gets the formatted effective job count.</summary>
    public string JobCountEffectiveText => JobCountEffective?.ToString(CultureInfo.InvariantCulture) ?? "—";

    /// <summary>Gets the formatted total job count.</summary>
    public string JobCountTotalText => JobCountTotal?.ToString(CultureInfo.InvariantCulture) ?? "—";

    /// <summary>Gets the job-count error text.</summary>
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

    /// <summary>Gets a value indicating whether a job-count error is present.</summary>
    public bool HasJobCountError => !string.IsNullOrWhiteSpace(JobCountError);

    /// <summary>Gets the advisory runtime hint.</summary>
    public string RuntimeHintText { get; private set; } = "—";

    /// <summary>Gets the advisory runtime hint label.</summary>
    public string RuntimeHintLabel { get; } = "Advisory load hint; no wall-clock estimate.";

    /// <summary>Gets the formatted memory estimate.</summary>
    public string MemoryEstimateText { get; private set; } = "—";

    /// <summary>Gets the formatted estimated position count.</summary>
    public string PositionsEstimateText { get; private set; } = "—";

    /// <summary>Gets the cell counts used for the memory estimate.</summary>
    public string CellCountsText => string.Create(
        CultureInfo.InvariantCulture,
        $"{cellCountA} × {cellCountB} × {cellCountC}");

    /// <summary>Gets a value indicating whether memory statistics are available.</summary>
    public bool HasStatistics => estimatedMemoryBytes is not null;

    /// <summary>Gets a value indicating whether diagnostics are present.</summary>
    public bool HasDiagnostics => Diagnostics.Count > 0;

    /// <summary>Gets a value indicating whether job-count diagnostics are present.</summary>
    public bool HasJobCountDiagnostics => JobCountDiagnostics.Count > 0;

    /// <summary>Gets the last shortcut message, or null.</summary>
    public string? ShortcutMessage
    {
        get => shortcutMessage;
        private set
        {
            if (SetProperty(ref shortcutMessage, value))
            {
                OnPropertyChanged(nameof(HasShortcutMessage));
            }
        }
    }

    /// <summary>Gets a value indicating whether a shortcut message is present.</summary>
    public bool HasShortcutMessage => !string.IsNullOrWhiteSpace(ShortcutMessage);

    /// <summary>Gets a value indicating whether the shortcut command is enabled.</summary>
    public bool CanCreateTemplate => canCreateTemplate && isPersisted && !disposed;

    /// <summary>Updates the template-creation enablement.</summary>
    public void SetCanCreateTemplate(bool value)
    {
        if (canCreateTemplate == value)
        {
            return;
        }

        canCreateTemplate = value;
        OnPropertyChanged(nameof(CanCreateTemplate));
        CreateJobTemplateCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Gets the latest compiled handle, or null.</summary>
    public LatticePreviewCompilation? Compiled => compiled;

    /// <summary>Gets the latest statistics estimate, or null.</summary>
    public ModelStatistics? Statistics => statistics;

    /// <summary>
    /// Refreshes the panel from a project snapshot.
    /// </summary>
    public void RefreshProject(ProjectModel value)
    {
        ArgumentNullException.ThrowIfNull(value);
        project = value;
        var nextHash = modelHasher.ComputeModel(value);
        var hashChanged = currentHash is not null
            && !string.Equals(currentHash, nextHash, StringComparison.Ordinal);
        currentHash = nextHash;
        if (isPersisted && (hashChanged || (compiled is not null && compiled.ProjectModelHash != currentHash)))
        {
            var hadCompiledOrCompiling = compiled is not null || IsCompiling;
            cts?.Cancel();
            Interlocked.Increment(ref version);
            IsCompiling = false;
            if (hadCompiledOrCompiling)
            {
                compiled = null;
                ClearStatistics();
                ClearDiagnostics();
                IsStale = true;
                StatusText = "Model changed — compile to preview again.";
            }
        }

        RebuildTemplates();
        RefreshJobCountPreview();
        ComputeRuntimeHint();
        OnPropertyChanged(nameof(HasBoundTemplates));
        OnPropertyChanged(nameof(TemplateMessage));
        OnPropertyChanged(nameof(CanCreateTemplate));
        CreateJobTemplateCommand.NotifyCanExecuteChanged();
        NotifyCommands();
    }

    /// <summary>
    /// Selects a template by id after creation.
    /// </summary>
    public void SelectTemplateById(JobTemplateId id)
    {
        var found = Templates.FirstOrDefault(template => template.Id == id);
        if (found is not null)
        {
            SelectedTemplate = found;
        }
    }

    /// <summary>
    /// Shows a shortcut refusal or refusal diagnostics.
    /// </summary>
    public void ShowShortcutFailure(ImmutableArray<Diagnostic> diagnostics, string? message)
    {
        Diagnostics.Clear();
        foreach (var diagnostic in diagnostics.IsDefault ? ImmutableArray<Diagnostic>.Empty : diagnostics)
        {
            Diagnostics.Add(DiagnosticRowViewModel.From(diagnostic));
        }

        ShortcutMessage = message;
        OnPropertyChanged(nameof(HasDiagnostics));
    }

    /// <summary>
    /// Clears the shortcut message.
    /// </summary>
    public void ClearShortcutMessage() => ShortcutMessage = null;

    /// <inheritdoc />
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        cts?.Cancel();
        cts?.Dispose();
        cts = null;
    }

    private bool CanCompile() => !disposed && isPersisted && !IsCompiling;

    private void Cancel()
    {
        if (IsCompiling)
        {
            cts?.Cancel();
        }
    }

    private void NotifyCommands()
    {
        CompileCommand.NotifyCanExecuteChanged();
        CancelCommand.NotifyCanExecuteChanged();
        CreateJobTemplateCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(HasCompiled));
        OnPropertyChanged(nameof(CompileLabel));
    }

    private void RebuildTemplates()
    {
        var previousId = selectedTemplate?.Id;
        var bound = new List<JobTemplate>();
        if (!project.JobTemplates.IsDefault)
        {
            foreach (var template in project.JobTemplates)
            {
                if (template?.Collections is not { IsDefaultOrEmpty: false } collections)
                {
                    continue;
                }

                if (collections.Any(collection =>
                        collection is not null && collection.SimulationId == simulationId))
                {
                    bound.Add(template);
                }
            }
        }

        Templates.Clear();
        foreach (var template in bound)
        {
            Templates.Add(template);
        }

        var next = previousId is { } id
            ? Templates.FirstOrDefault(template => template.Id == id)
            : null;
        next ??= Templates.FirstOrDefault();
        selectedTemplate = next;
        OnPropertyChanged(nameof(SelectedTemplate));
        OnPropertyChanged(nameof(HasSelectedTemplate));
    }

    private void RefreshJobCountPreview()
    {
        JobCountDiagnostics.Clear();
        JobCountError = null;
        if (!isPersisted)
        {
            JobCountDefault = null;
            JobCountEffective = null;
            JobCountTotal = null;
            OnPropertyChanged(nameof(JobCountDiagnostics));
            OnPropertyChanged(nameof(HasJobCountDiagnostics));
            return;
        }

        var simulation = simulationProvider();
        if (selectedTemplate is null)
        {
            JobCountDefault = simulation?.JobCount;
            JobCountEffective = null;
            JobCountTotal = null;
            OnPropertyChanged(nameof(JobCountDiagnostics));
            OnPropertyChanged(nameof(HasJobCountDiagnostics));
            ComputeRuntimeHint();
            return;
        }

        var preview = source.TryCreateJobCountPreview(
            project,
            selectedTemplate,
            simulationId,
            out var diagnostics);
        if (diagnostics.IsDefaultOrEmpty == false)
        {
            foreach (var diagnostic in diagnostics)
            {
                JobCountDiagnostics.Add(DiagnosticRowViewModel.From(diagnostic));
            }
        }

        if (preview is null)
        {
            JobCountDefault = null;
            JobCountEffective = null;
            JobCountTotal = null;
            JobCountError = diagnostics.IsDefaultOrEmpty
                ? "The job-count preview failed."
                : string.Join(
                    " ",
                    diagnostics.Select(static diagnostic => $"{diagnostic.Code}: {diagnostic.Message}"));
            OnPropertyChanged(nameof(JobCountDiagnostics));
            OnPropertyChanged(nameof(HasJobCountDiagnostics));
            ComputeRuntimeHint();
            return;
        }

        JobCountDefault = preview.DefaultJobCount;
        JobCountEffective = preview.EffectiveJobCount;
        JobCountTotal = preview.TotalJobs;
        OnPropertyChanged(nameof(JobCountDiagnostics));
        OnPropertyChanged(nameof(HasJobCountDiagnostics));
        ComputeRuntimeHint();
    }

    private void ComputeRuntimeHint()
    {
        var simulation = simulationProvider();
        if (simulation is null)
        {
            RuntimeHintText = "—";
            OnPropertyChanged(nameof(RuntimeHintText));
            return;
        }

        var effective = JobCountEffective ?? simulation.JobCount;
        var total = SaturatingMultiply(simulation.TargetMcsp, effective);
        var text = string.Create(
            CultureInfo.InvariantCulture,
            $"Target {simulation.TargetMcsp} MCSP per mobile particle × {effective} job(s) = {total} MCSP total");
        if (simulation is KineticSimulation kinetic)
        {
            text += string.Create(
                CultureInfo.InvariantCulture,
                $" with {kinetic.PreRunMcsp} MCSP pre-run");
        }

        text += simulation.TimeLimitSeconds is { } limit
            ? string.Create(CultureInfo.InvariantCulture, $"; time limit {limit} s")
            : "; no limit";
        RuntimeHintText = text;
        OnPropertyChanged(nameof(RuntimeHintText));
    }

    private void ClearDiagnostics()
    {
        Diagnostics.Clear();
        OnPropertyChanged(nameof(HasDiagnostics));
    }

    private void ClearStatistics()
    {
        statistics = null;
        estimatedMemoryBytes = null;
        estimatedPositions = null;
        MemoryEstimateText = "—";
        PositionsEstimateText = "—";
        OnPropertyChanged(nameof(MemoryEstimateText));
        OnPropertyChanged(nameof(PositionsEstimateText));
        OnPropertyChanged(nameof(HasStatistics));
        OnPropertyChanged(nameof(CellCountsText));
    }

    private void RefreshStatistics(LatticePreviewCompilation compilation)
    {
        if (!isPersisted || simulationProvider() is null)
        {
            ClearStatistics();
            return;
        }

        var (a, b, c) = ResolveCellCounts();
        cellCountA = a;
        cellCountB = b;
        cellCountC = c;
        var options = new ValidationOptions
        {
            IncludeStatistics = true,
            CellCountA = a,
            CellCountB = b,
            CellCountC = c,
        };
        var modelStatistics = source.TryCreateStatistics(project, options, out var diagnostics);
        foreach (var diagnostic in diagnostics.IsDefault ? ImmutableArray<Diagnostic>.Empty : diagnostics)
        {
            Diagnostics.Add(DiagnosticRowViewModel.From(diagnostic));
        }

        OnPropertyChanged(nameof(HasDiagnostics));
        if (modelStatistics is null)
        {
            ClearStatistics();
            StatusText = "Compile failed.";
            compiled = null;
            OnPropertyChanged(nameof(HasCompiled));
            OnPropertyChanged(nameof(CompileLabel));
            return;
        }

        statistics = modelStatistics;
        estimatedMemoryBytes = modelStatistics.EstimatedMemoryBytes;
        estimatedPositions = modelStatistics.EstimatedPositions;
        MemoryEstimateText = string.Create(
            CultureInfo.InvariantCulture,
            $"{modelStatistics.EstimatedMemoryBytes:N0} B — Estimated energy-table memory (advisory)");
        PositionsEstimateText = string.Create(
            CultureInfo.InvariantCulture,
            $"{modelStatistics.EstimatedPositions:N0} P (P1 × A×B×C)");
        OnPropertyChanged(nameof(MemoryEstimateText));
        OnPropertyChanged(nameof(PositionsEstimateText));
        OnPropertyChanged(nameof(HasStatistics));
        OnPropertyChanged(nameof(CellCountsText));
    }

    private (int A, int B, int C) ResolveCellCounts()
    {
        if (selectedTemplate?.Collections is { IsDefaultOrEmpty: false } collections)
        {
            var collection = collections.FirstOrDefault(candidate =>
                candidate is not null && candidate.SimulationId == simulationId);
            var config = collection?.Configs is { IsDefaultOrEmpty: false } configs
                ? configs.FirstOrDefault(static candidate => candidate is not null)
                : null;
            if (config?.Lattice is { } lattice
                && lattice.A > 0
                && lattice.B > 0
                && lattice.C > 0)
            {
                return (lattice.A, lattice.B, lattice.C);
            }
        }

        return (10, 10, 10);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "A preview compile/statistics failure is reported in the panel without changing the project.")]
    private async Task CompileAsync()
    {
        if (!isPersisted || disposed || IsCompiling)
        {
            return;
        }

        var snapshot = project;
        var tokenSource = new CancellationTokenSource();
        cts?.Dispose();
        cts = tokenSource;
        var token = tokenSource.Token;
        var request = Interlocked.Increment(ref version);
        IsCompiling = true;
        IsStale = false;
        StatusText = "Compiling…";
        ClearShortcutMessage();
        try
        {
            var result = await Task.Run(
                () =>
                {
                    var compilation = source.Compile(snapshot, token);
                    token.ThrowIfCancellationRequested();
                    if (!compilation.IsSuccess)
                    {
                        return (Compilation: compilation, Statistics: (ModelStatistics?)null,
                            Diagnostics: ImmutableArray<Diagnostic>.Empty);
                    }

                    var (a, b, c) = ResolveCellCounts();
                    var options = new ValidationOptions
                    {
                        IncludeStatistics = true,
                        CellCountA = a,
                        CellCountB = b,
                        CellCountC = c,
                    };
                    var stats = source.TryCreateStatistics(snapshot, options, out var statsDiagnostics, token);
                    return (Compilation: compilation, Statistics: stats, Diagnostics: statsDiagnostics);
                },
                token);
            if (request != Interlocked.Read(ref version) || disposed)
            {
                return;
            }

            await dispatcher.InvokeAsync(() =>
            {
                if (request != Interlocked.Read(ref version) || disposed)
                {
                    return;
                }

                ClearDiagnostics();
                foreach (var diagnostic in result.Compilation.Diagnostics.IsDefault
                             ? ImmutableArray<Diagnostic>.Empty
                             : result.Compilation.Diagnostics)
                {
                    Diagnostics.Add(DiagnosticRowViewModel.From(diagnostic));
                }

                if (result.Compilation.IsSuccess && result.Statistics is not null)
                {
                    compiled = result.Compilation;
                    statistics = result.Statistics;
                    (cellCountA, cellCountB, cellCountC) = ResolveCellCounts();
                    OnPropertyChanged(nameof(CellCountsText));
                    estimatedMemoryBytes = result.Statistics.EstimatedMemoryBytes;
                    estimatedPositions = result.Statistics.EstimatedPositions;
                    MemoryEstimateText = string.Create(
                        CultureInfo.InvariantCulture,
                        $"{result.Statistics.EstimatedMemoryBytes:N0} B — Estimated energy-table memory (advisory)");
                    PositionsEstimateText = string.Create(
                        CultureInfo.InvariantCulture,
                        $"{result.Statistics.EstimatedPositions:N0} P (P1 × A×B×C)");
                    foreach (var diagnostic in result.Diagnostics.IsDefault
                                 ? ImmutableArray<Diagnostic>.Empty
                                 : result.Diagnostics)
                    {
                        Diagnostics.Add(DiagnosticRowViewModel.From(diagnostic));
                    }

                    IsStale = false;
                    StatusText = "Compiled.";
                    OnPropertyChanged(nameof(MemoryEstimateText));
                    OnPropertyChanged(nameof(PositionsEstimateText));
                    OnPropertyChanged(nameof(HasStatistics));
                    OnPropertyChanged(nameof(HasCompiled));
                    OnPropertyChanged(nameof(CompileLabel));
                }
                else
                {
                    compiled = null;
                    ClearStatistics();
                    Diagnostics.Clear();
                    foreach (var diagnostic in result.Compilation.Diagnostics.IsDefault
                                 ? ImmutableArray<Diagnostic>.Empty
                                 : result.Compilation.Diagnostics)
                    {
                        Diagnostics.Add(DiagnosticRowViewModel.From(diagnostic));
                    }

                    if (result.Compilation.IsSuccess)
                    {
                        foreach (var diagnostic in result.Diagnostics.IsDefault
                                     ? ImmutableArray<Diagnostic>.Empty
                                     : result.Diagnostics)
                        {
                            Diagnostics.Add(DiagnosticRowViewModel.From(diagnostic));
                        }
                    }

                    StatusText = "Compile failed.";
                    OnPropertyChanged(nameof(HasCompiled));
                    OnPropertyChanged(nameof(CompileLabel));
                }

                OnPropertyChanged(nameof(HasDiagnostics));
            });
        }
        catch (OperationCanceledException)
        {
            if (request == Interlocked.Read(ref version) && !disposed)
            {
                StatusText = "Cancelled.";
            }
        }
        catch (Exception exception)
        {
            if (request == Interlocked.Read(ref version) && !disposed)
            {
                await dispatcher.InvokeAsync(() =>
                {
                    compiled = null;
                    ClearStatistics();
                    Diagnostics.Clear();
                    Diagnostics.Add(DiagnosticRowViewModel.From(
                        new Diagnostic("PREVIEW", DiagnosticSeverity.Error, exception.Message)));
                    StatusText = "Compile failed.";
                    OnPropertyChanged(nameof(HasDiagnostics));
                    OnPropertyChanged(nameof(HasCompiled));
                    OnPropertyChanged(nameof(CompileLabel));
                });
            }
        }
        finally
        {
            if (request == Interlocked.Read(ref version))
            {
                IsCompiling = false;
            }
        }
    }

    private static long SaturatingMultiply(long left, long right)
    {
        if (left <= 0 || right <= 0)
        {
            return 0;
        }

        return left > long.MaxValue / right ? long.MaxValue : left * right;
    }
}
