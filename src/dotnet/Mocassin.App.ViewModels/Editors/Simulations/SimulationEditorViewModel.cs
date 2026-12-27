// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.Lattice.Preview;
using Mocassin.App.ViewModels.Editors.ModelTable;
using Mocassin.App.ViewModels.Editors.Usage;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Simulations;
using Mocassin.Symmetry.Transitions;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Simulations;

/// <summary>
/// The simulation editor master-detail view model: rows, add/duplicate/delete, dependency invalidation, focus
/// mapping, and the validation hook.
/// </summary>
internal sealed class SimulationEditorViewModel : ModelEditorViewModel<Simulation>
{
    /// <summary>
    /// The simulation table's column policy.
    /// </summary>
    public static readonly IReadOnlyList<ModelColumn> Columns =
    [
        new("Name", ModelColumnWidth.Star(1.6d)),
        new("Kind", ModelColumnWidth.Fixed(56d)),
        new(
            "T (K)",
            ModelColumnWidth.Fixed(78d),
            SortKind: ModelSortKind.Number,
            AccessibleHeader: "Temperature (K)"),
        new("MCSP", ModelColumnWidth.Fixed(78d), SortKind: ModelSortKind.Number, AccessibleHeader: "Target MCSP"),
        new("Transitions", ModelColumnWidth.Fixed(84d), SortKind: ModelSortKind.Number),
        new("Jobs", ModelColumnWidth.Fixed(66d), SortKind: ModelSortKind.Number, AccessibleHeader: "Job count"),
        new("Usage", ModelColumnWidth.Fixed(66d), SortKind: ModelSortKind.Number),
        new("Status", ModelColumnWidth.Fixed(86d), IsSortable: false),
    ];

    private static readonly HashSet<string> fieldProperties = new(StringComparer.Ordinal)
    {
        "name",
        "kind",
        "temperatureK",
        "targetMcsp",
        "writeOutCount",
        "timeLimitSeconds",
        "minSuccessRate",
        "jobCount",
        "rngSeed",
        "executionFlags",
        "instruction",
        "preRunMcsp",
        "electricFieldModulusVm",
        "electricFieldDirection",
        "normalizationEnergyEv",
        "maxAttemptFrequencyHz",
        "breakTolerance",
        "breakSampleLengthMcsp",
        "breakSampleIntervalMcsp",
        "resultSampleMcsp",
    };

    private readonly ITransitionPreviewService transitionPreview;
    private readonly ISimulationPreviewSource previewSource;
    private readonly IProjectModelHasher modelHasher;
    private readonly ISimulationDependencyHasher dependencyHasher;
    private readonly IUiDispatcher dispatcher;
    private ProjectModel selectedSnapshot;
    private Guid? selectedSimulationId;
    private string? selectedSignature;
    private string? lastEditError;

    /// <summary>
    /// Initializes the simulation editor.
    /// </summary>
    public SimulationEditorViewModel(
        ProjectSession session,
        IEditorPaneLayout layout,
        ITransitionPreviewService transitionPreview,
        ISimulationPreviewSource previewSource,
        IProjectModelHasher modelHasher,
        ISimulationDependencyHasher dependencyHasher,
        IUiDispatcher dispatcher,
        Action? openProblems = null)
        : base(session, ModelEditorDomains.SimulationsEditor, layout, openProblems)
    {
        this.transitionPreview = transitionPreview ?? throw new ArgumentNullException(nameof(transitionPreview));
        this.previewSource = previewSource ?? throw new ArgumentNullException(nameof(previewSource));
        this.modelHasher = modelHasher ?? throw new ArgumentNullException(nameof(modelHasher));
        this.dependencyHasher = dependencyHasher ?? throw new ArgumentNullException(nameof(dependencyHasher));
        this.dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        selectedSnapshot = Session.Project;
        Table.SetColumns(Columns);
        RebuildRows();
    }

    /// <summary>Gets the most recent Add/Duplicate/Remove refusal message.</summary>
    public string? LastEditError
    {
        get => lastEditError;
        private set
        {
            if (SetProperty(ref lastEditError, value))
            {
                OnPropertyChanged(nameof(HasLastEditError));
                AuxiliaryPanel = HasLastEditError ? LastEditError : null;
            }
        }
    }

    /// <summary>Gets a value indicating whether the last edit attempt was refused.</summary>
    public bool HasLastEditError => !string.IsNullOrWhiteSpace(LastEditError);

    /// <inheritdoc />
    protected override ImmutableArray<Simulation> GetModels(ProjectModel project) =>
        project.Model.Simulations.IsDefault ? ImmutableArray<Simulation>.Empty : project.Model.Simulations;

    /// <inheritdoc />
    protected override Guid GetId(Simulation model) => model.Id.Value;

    /// <inheritdoc />
    protected override ModelTableRow ToRow(Simulation model)
    {
        var diagnostics = DiagnosticsFor(model.Id.Value);
        var severity = diagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            ? ModelRowSeverity.Error
            : diagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Warning)
                ? ModelRowSeverity.Warning
                : ModelRowSeverity.None;
        var usage = Usages.GetDependents(ModelObjectRef.Simulation(model.Id))
            .Where(static entry => entry.Kind == ModelUsageKind.JobTemplate).Select(static entry => entry.Reference.ObjectId).Distinct().Count();
        return new ModelTableRow(
            model.Id.Value,
            [
                ModelTableCell.OfText(model.Name),
                ModelTableCell.OfText(model.Kind == SimulationKind.Kmc ? "KMC" : "MMC"),
                ModelTableCell.OfNumber(model.TemperatureK),
                ModelTableCell.OfNumber(model.TargetMcsp),
                ModelTableCell.OfNumber(model.TransitionIds.IsDefault ? 0 : model.TransitionIds.Length),
                ModelTableCell.OfNumber(model.JobCount),
                ModelTableCell.OfNumber(usage),
                ModelTableCell.OfText(severity == ModelRowSeverity.None ? string.Empty : severity.ToString()),
            ],
            severity,
            severity == ModelRowSeverity.None ? string.Empty : severity.ToString());
    }

    /// <inheritdoc />
    protected override ModelDetailViewModel? CreateDetailFor(Simulation model)
    {
        var detail = new SimulationDetailViewModel(
            model,
            Project,
            transitionPreview,
            previewSource,
            modelHasher,
            dispatcher,
            id => RequestSelection(id.Value),
            DiagnosticSummary.OpenProblemsCommand);
        detail.RefreshValidationNotes(Session.ValidationCoordinator.Diagnostics);
        selectedSimulationId = model.Id.Value;
        selectedSnapshot = Project;
        selectedSignature = dependencyHasher.ComputeDependencySignature(Project, model);
        return detail;
    }

    /// <inheritdoc />
    protected override void AddCore()
    {
        LastEditError = null;
        var name = NextName();
        var detail = new SimulationDetailViewModel(
            SimulationKind.Kmc,
            name,
            Project,
            transitionPreview,
            previewSource,
            modelHasher,
            dispatcher,
            id => RequestSelection(id.Value),
            DiagnosticSummary.OpenProblemsCommand);
        detail.RefreshValidationNotes(Session.ValidationCoordinator.Diagnostics);
        ShowDetail(detail);
        selectedSimulationId = null;
        selectedSignature = null;
    }

    /// <inheritdoc />
    protected override void DuplicateCore(Guid objectId)
    {
        LastEditError = null;
        var before = Session.Project.Model.Simulations.IsDefault
            ? new HashSet<Guid>()
            : Session.Project.Model.Simulations.Select(static simulation => simulation.Id.Value).ToHashSet();
        var result = Coordinator.Apply(
            "Duplicate simulation",
            (editor, project) => editor.DuplicateSimulation(project, SimulationId.Create(objectId)));
        if (result.Outcome != EditApplyOutcome.Applied || !result.HasChange)
        {
            LastEditError = result.Message ?? "The simulation was not duplicated.";
            return;
        }

        var added = Session.Project.Model.Simulations
            .FirstOrDefault(simulation => !before.Contains(simulation.Id.Value));
        if (added is not null)
        {
            RequestSelection(added.Id.Value);
        }
    }

    /// <inheritdoc />
    protected override bool RemoveCore(Guid objectId)
    {
        LastEditError = null;
        var result = Coordinator.Apply(
            "Remove simulation",
            (editor, project) => editor.RemoveSimulation(project, SimulationId.Create(objectId)));
        if (result.Outcome != EditApplyOutcome.Applied || !result.HasChange)
        {
            LastEditError = result.Message;
            return false;
        }

        return true;
    }

    /// <inheritdoc />
    protected override IReadOnlyList<string> GetInspectorDetails(ModelTableRow row)
    {
        var simulation = Project.Model.Simulations.IsDefault
            ? null
            : Project.Model.Simulations.FirstOrDefault(candidate => candidate.Id.Value == row.ObjectId);
        if (simulation is null)
        {
            return [];
        }

        var templateCount = Usages.GetDependents(ModelObjectRef.Simulation(simulation.Id))
            .Where(static entry => entry.Kind == ModelUsageKind.JobTemplate).Select(static entry => entry.Reference.ObjectId).Distinct().Count();
        return
        [
            $"Kind: {(simulation.Kind == SimulationKind.Kmc ? "KMC" : "MMC")}",
            $"Temperature: {simulation.TemperatureK.ToString("R", CultureInfo.InvariantCulture)} K",
            $"Target MCSP: {simulation.TargetMcsp.ToString(CultureInfo.InvariantCulture)}",
            $"Job count: {simulation.JobCount.ToString(CultureInfo.InvariantCulture)}",
            $"Assigned transitions: {(simulation.TransitionIds.IsDefault ? 0 : simulation.TransitionIds.Length)
                .ToString(CultureInfo.InvariantCulture)}",
            $"Job templates: {templateCount.ToString(CultureInfo.InvariantCulture)}",
            $"Validation: {DiagnosticSummary.SummaryText}",
        ];
    }

    /// <inheritdoc />
    protected override void RefreshOptions(ProjectModel project)
    {
        var detail = Detail as SimulationDetailViewModel;
        if (detail is not null && !detail.IsNewDetail && selectedSimulationId is { } selectedId)
        {
            var current = project.Model.Simulations.IsDefault
                ? null
                : project.Model.Simulations.FirstOrDefault(candidate => candidate.Id.Value == selectedId);
            if (current is null)
            {
                selectedSignature = null;
                selectedSnapshot = project;
            }
            else
            {
                var signature = dependencyHasher.ComputeDependencySignature(project, current);
                if (selectedSignature is not null
                    && !string.Equals(selectedSignature, signature, StringComparison.Ordinal)
                    && !IsValueChanged(selectedSnapshot, project, selectedId))
                {
                    detail.ShowDependencyChanged();
                }

                selectedSignature = signature;
                selectedSnapshot = project;
            }
        }
        else
        {
            selectedSnapshot = project;
        }

        if (detail is not null)
        {
            detail.RefreshValidationNotes(Session.ValidationCoordinator.Diagnostics);
        }
    }

    /// <inheritdoc />
    protected override void OnValidationStateChanged()
    {
        if (Detail is SimulationDetailViewModel detail)
        {
            detail.RefreshValidationNotes(Session.ValidationCoordinator.Diagnostics);
        }
    }

    /// <inheritdoc />
    public override bool TryNavigate(ModelPath path, NavigationIntent intent)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!string.Equals(path.Domain, ModelEditorDomains.Simulation, StringComparison.Ordinal))
        {
            return base.TryNavigate(path, intent);
        }

        switch (intent)
        {
            case NavigationIntent.Activate:
                return true;
            case NavigationIntent.SelectObject:
                return path.ObjectId == Guid.Empty || RequestSelection(path.ObjectId);
            case NavigationIntent.FocusProperty:
                if (path.ObjectId != Guid.Empty && !RequestSelection(path.ObjectId))
                {
                    return false;
                }

                RequestFocus(ResolveFocusTarget(path.Property));
                return true;
            default:
                return true;
        }
    }

    /// <summary>
    /// Handles the project-level <c>SIM039</c> target: selects the first KMC simulation with transitions and
    /// focuses the transition section note.
    /// </summary>
    public bool NavigateToProjectSimulationsNote()
    {
        var target = Project.Model.Simulations.IsDefault
            ? null
            : Project.Model.Simulations.FirstOrDefault(simulation =>
                simulation.Kind == SimulationKind.Kmc
                && !simulation.TransitionIds.IsDefault
                && simulation.TransitionIds.Length > 0);
        if (target is null)
        {
            return true;
        }

        RequestSelection(target.Id.Value);
        RequestFocus("transitionSection");
        return true;
    }

    private static string ResolveFocusTarget(string? property)
    {
        if (string.IsNullOrWhiteSpace(property))
        {
            return "generalSection";
        }

        if (string.Equals(property, "transitionIds", StringComparison.Ordinal))
        {
            return "transitionSection";
        }

        return fieldProperties.Contains(property) ? property : "generalSection";
    }

    /// <inheritdoc />
    protected override bool RetainRemovedDetail => false;

    /// <inheritdoc />
    protected override void OnDetailReleased(ModelDetailViewModel? detail)
    {
        if (detail is SimulationDetailViewModel simulation)
        {
            simulation.Dispose();
        }

        base.OnDetailReleased(detail);
    }

    /// <inheritdoc />
    protected override void OnDisposed()
    {
        if (Detail is SimulationDetailViewModel simulation)
        {
            simulation.Dispose();
        }

        base.OnDisposed();
    }

    private ImmutableArray<Diagnostic> DiagnosticsFor(Guid objectId) =>
        [
            .. Session.ValidationCoordinator.Diagnostics
                .Concat(DiagnosticSummary.Diagnostics)
                .Where(diagnostic => diagnostic.Path is { } path
                    && path.ObjectId == objectId
                    && string.Equals(path.Domain, ModelEditorDomains.Simulation, StringComparison.Ordinal)),
        ];

    private string NextName()
    {
        var names = Project.Model.Simulations.IsDefault
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : Project.Model.Simulations.Select(static simulation => simulation.Name)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var index = 1; ; index++)
        {
            var candidate = string.Create(CultureInfo.InvariantCulture, $"Simulation {index}");
            if (!names.Contains(candidate))
            {
                return candidate;
            }
        }
    }
}
