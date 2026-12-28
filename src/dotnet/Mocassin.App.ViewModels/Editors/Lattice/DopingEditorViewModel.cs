// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.ModelTable;
using Mocassin.App.ViewModels.Editors.Usage;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.ViewModels.Viewer.Scene;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Lattice;
using ProjectModel = Mocassin.Core.Project.Project;

using Mocassin.App.ViewModels.Editors.Lattice.Preview;

namespace Mocassin.App.ViewModels.Editors.Lattice;

/// <summary>
/// The doping master-detail editor: an unsortable priority-ordered list, an explicit up/down reorder, and the detail
/// form. The auxiliary region below the master-detail surface hosts the read-only sequence and the preview panel.
/// </summary>
internal sealed partial class DopingEditorViewModel : ModelEditorViewModel<Doping>
{
    /// <summary>
    /// The doping table's column policy. All columns are unsortable because the list order is priority order.
    /// </summary>
    public static readonly IReadOnlyList<ModelColumn> Columns =
    [
        new("Priority", ModelColumnWidth.Fixed(70d), SortKind: ModelSortKind.Number, IsSortable: false),
        new("Name", ModelColumnWidth.Star(1.8d), IsSortable: false),
        new("Primary", ModelColumnWidth.Star(1.5d), IsSortable: false, AccessibleHeader: "Primary exchange"),
        new("Dependent", ModelColumnWidth.Star(1.5d), IsSortable: false, AccessibleHeader: "Dependent exchange"),
        new("Compensation", ModelColumnWidth.Fixed(100d), IsSortable: false),
        new("Usage", ModelColumnWidth.Fixed(70d), SortKind: ModelSortKind.Number, IsSortable: false),
        new("Status", ModelColumnWidth.Fixed(85d), IsSortable: false),
    ];

    private readonly ILatticePreviewSource previewSource;
    private readonly IProjectModelHasher modelHasher;
    private readonly TimeProvider timeProvider;
    private readonly IUiDispatcher dispatcher;
    private readonly ViewerSceneService? viewerSceneService;
    private DopingEditorAuxiliaryViewModel? auxiliary;
    private string? lastEditError;

    /// <summary>
    /// Initializes the doping editor.
    /// </summary>
    /// <param name="session">The project session.</param>
    /// <param name="layout">The shell-owned editor pane layout.</param>
    /// <param name="previewSource">The app-local preview source.</param>
    /// <param name="modelHasher">The app-local model-hash seam.</param>
    /// <param name="timeProvider">The debounce clock.</param>
    /// <param name="dispatcher">The UI dispatcher.</param>
    /// <param name="viewerSceneService">The optional shared viewer scene service.</param>
    public DopingEditorViewModel(
        ProjectSession session,
        IEditorPaneLayout layout,
        ILatticePreviewSource previewSource,
        IProjectModelHasher modelHasher,
        TimeProvider timeProvider,
        IUiDispatcher dispatcher,
        ViewerSceneService? viewerSceneService = null)
        : base(session, ModelEditorDomains.DopingsEditor, layout)
    {
        this.previewSource = previewSource ?? throw new ArgumentNullException(nameof(previewSource));
        this.modelHasher = modelHasher ?? throw new ArgumentNullException(nameof(modelHasher));
        this.timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        this.dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        this.viewerSceneService = viewerSceneService;
        MoveUpCommand = new RelayCommand(() => Move(-1), () => CanMove(-1));
        MoveDownCommand = new RelayCommand(() => Move(1), () => CanMove(1));
        Table.SetColumns(Columns);
        RebuildRows();
        UpdateAuxiliaryPanel();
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
                UpdateAuxiliaryPanel();
            }
        }
    }

    /// <summary>Gets a value indicating whether the last Add/Duplicate/Remove attempt was refused.</summary>
    public bool HasLastEditError => !string.IsNullOrWhiteSpace(LastEditError);

    /// <summary>Gets the auxiliary card view model, or <see langword="null"/> when hidden.</summary>
    public DopingEditorAuxiliaryViewModel? Auxiliary => auxiliary;

    /// <inheritdoc />
    public override ModelEditorAuxiliaryPlacement AuxiliaryPlacement => ModelEditorAuxiliaryPlacement.Bottom;

    /// <summary>Gets the command that moves the selected doping up one priority.</summary>
    public IRelayCommand MoveUpCommand { get; }

    /// <summary>Gets the command that moves the selected doping down one priority.</summary>
    public IRelayCommand MoveDownCommand { get; }

    /// <inheritdoc />
    public override IReadOnlyList<EditableListAction> ListActions =>
    [
        .. base.ListActions,
        new("moveUp", "Move up", MoveUpCommand, true, "Move the selected doping up one priority."),
        new("moveDown", "Move down", MoveDownCommand, true, "Move the selected doping down one priority."),
    ];

    /// <inheritdoc />
    protected override ImmutableArray<Doping> GetModels(ProjectModel project) =>
        project.Dopings.IsDefault
            ? ImmutableArray<Doping>.Empty
            : [.. project.Dopings.OrderBy(static doping => doping.Priority).ThenBy(static doping => doping.Id.Value)];

    /// <inheritdoc />
    protected override Guid GetId(Doping model) => model.Id.Value;

    /// <inheritdoc />
    protected override ModelTableRow ToRow(Doping model)
    {
        var diagnostics = DiagnosticsFor(model.Id.Value);
        var severity = diagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            ? ModelRowSeverity.Error
            : diagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Warning)
                ? ModelRowSeverity.Warning
                : ModelRowSeverity.None;
        var usage = Usages.GetDependents(ModelObjectRef.Doping(model.Id))
            .Count(static entry => entry.Kind == ModelUsageKind.JobTemplate);
        return new ModelTableRow(
            model.Id.Value,
            [
                ModelTableCell.OfNumber(model.Priority),
                ModelTableCell.OfText(model.Name),
                ModelTableCell.OfText(DopingText.ExchangeName(Project, model.PrimaryExchangeId)),
                ModelTableCell.OfText(DopingText.ExchangeName(Project, model.DependentExchangeId)),
                ModelTableCell.OfText(model.ChargeCompensation ? "On" : "Off"),
                ModelTableCell.OfNumber(usage),
                ModelTableCell.OfText(severity == ModelRowSeverity.None ? string.Empty : severity.ToString()),
            ],
            severity,
            severity == ModelRowSeverity.None ? string.Empty : severity.ToString());
    }

    /// <inheritdoc />
    protected override ModelDetailViewModel? CreateDetailFor(Doping model) =>
        new DopingDetailViewModel(model, Project);

    /// <inheritdoc />
    protected override void AddCore()
    {
        LastEditError = null;
        var exchange = Project.OccupationExchanges.IsDefault
            ? null
            : Project.OccupationExchanges.FirstOrDefault();
        if (exchange is null)
        {
            LastEditError = "Add an occupation exchange first.";
            return;
        }

        var priority = NextPriority();
        if (priority is null)
        {
            LastEditError = "All 10,000 doping priorities are used; remove a doping or edit a priority first.";
            return;
        }

        var primaryDelta = DopingText.Delta(Project, exchange.Id);
        var dependent = primaryDelta is { } primary && primary != 0d
            ? Project.OccupationExchanges
                .Where(candidate => candidate.Id != exchange.Id)
                .FirstOrDefault(candidate =>
                    DopingText.Delta(Project, candidate.Id) is { } delta
                    && delta != 0d
                    && Math.Sign(delta) != Math.Sign(primary))
            : null;
        AddDoping(new Doping(
            DopingId.New(),
            NextName(),
            priority.Value,
            exchange.Id,
            DependentExchangeId: dependent?.Id,
            ChargeCompensation: dependent is not null));
    }

    /// <inheritdoc />
    protected override void DuplicateCore(Guid objectId)
    {
        LastEditError = null;
        var source = Project.Find(DopingId.Create(objectId));
        if (source is null)
        {
            return;
        }

        var priority = NextPriority();
        if (priority is null)
        {
            LastEditError = "All 10,000 doping priorities are used; remove a doping or edit a priority first.";
            return;
        }

        AddDoping(source with
        {
            Id = DopingId.New(),
            Name = UniqueName(source.Name + " copy"),
            Priority = priority.Value,
        });
    }

    /// <inheritdoc />
    protected override bool RemoveCore(Guid objectId)
    {
        LastEditError = null;
        var result = Coordinator.Apply(
            "Remove doping",
            (editor, project) => editor.RemoveDoping(project, DopingId.Create(objectId)));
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
        var doping = Project.Find(DopingId.Create(row.ObjectId));
        if (doping is null)
        {
            return [];
        }

        var primaryDelta = DopingText.Delta(Project, doping.PrimaryExchangeId);
        var dependentDelta = DopingText.Delta(Project, doping.DependentExchangeId);
        var usage = Usages.GetDependents(ModelObjectRef.Doping(doping.Id))
            .Where(static entry => entry.Kind == ModelUsageKind.JobTemplate)
            .Select(static entry => entry.Reference.ObjectId)
            .Distinct()
            .Count();
        return
        [
            $"Priority: {doping.Priority}",
            $"Primary: {DopingText.ExchangeName(Project, doping.PrimaryExchangeId)} " +
            $"({DopingText.DeltaText(primaryDelta)})",
            $"Dependent: {DopingText.ExchangeName(Project, doping.DependentExchangeId)} " +
            $"({DopingText.DeltaText(dependentDelta)})",
            $"Compensation: {(doping.ChargeCompensation ? "on" : "off")}",
            $"Required ratio: {DopingText.RatioText(primaryDelta, dependentDelta, doping.ChargeCompensation)}",
            $"Job templates: {usage}",
        ];
    }

    /// <inheritdoc />
    protected override void RefreshOptions(ProjectModel project)
    {
        UpdateAuxiliaryPanel();
        auxiliary?.Refresh(project);
        base.RefreshOptions(project);
    }

    /// <inheritdoc />
    protected override void OnDisposed()
    {
        auxiliary?.Dispose();
        auxiliary = null;
        base.OnDisposed();
    }

    private void AddDoping(Doping doping)
    {
        var result = Coordinator.Apply(
            "Add doping",
            (editor, project) => editor.AddDoping(project, doping));
        if (result.Outcome != EditApplyOutcome.Applied || !result.HasChange)
        {
            LastEditError = result.Message ?? "The doping was refused.";
            return;
        }

        LastEditError = null;
        RequestSelection(doping.Id.Value);
    }

    private void Move(int delta)
    {
        var selected = Table.SelectedRow;
        if (selected is null)
        {
            return;
        }

        List<Doping> ordered = Project.Dopings.IsDefault
            ? []
            : [.. Project.Dopings
                .OrderBy(static doping => doping.Priority)
                .ThenBy(static doping => doping.Id.Value)];
        var index = ordered.FindIndex(doping => doping.Id.Value == selected.ObjectId);
        var target = index + delta;
        if (index < 0 || target < 0 || target >= ordered.Count)
        {
            return;
        }

        (ordered[index], ordered[target]) = (ordered[target], ordered[index]);
        var ids = ordered.Select(static doping => doping.Id).ToImmutableArray();
        var result = Coordinator.Apply(
            "Reorder dopings",
            (editor, project) => editor.ReorderDopings(project, ids));
        if (result.Outcome != EditApplyOutcome.Applied || !result.HasChange)
        {
            LastEditError = result.Message;
            return;
        }

        LastEditError = null;
    }

    private bool CanMove(int delta)
    {
        if (!CanEdit || Table.SelectedRow is not { } selected)
        {
            return false;
        }

        List<Doping> ordered = Project.Dopings.IsDefault
            ? []
            : [.. Project.Dopings
                .OrderBy(static doping => doping.Priority)
                .ThenBy(static doping => doping.Id.Value)];
        var index = ordered.FindIndex(doping => doping.Id.Value == selected.ObjectId);
        var target = index + delta;
        return index >= 0 && target >= 0 && target < ordered.Count;
    }

    private int? NextPriority()
    {
        HashSet<int> used = Project.Dopings.IsDefault
            ? []
            : [.. Project.Dopings.Select(static doping => doping.Priority)];
        if (used.Count == 0)
        {
            return 0;
        }

        var max = used.Max();
        if (max < 9999)
        {
            return max + 1;
        }

        for (var priority = 0; priority <= 9999; priority++)
        {
            if (!used.Contains(priority))
            {
                return priority;
            }
        }

        return null;
    }

    private void OnAuxiliaryNavigationRequested(object? sender, ModelPath path) => RequestNavigation(path);

    private void UpdateAuxiliaryPanel()
    {
        if (Project.Dopings.IsDefaultOrEmpty)
        {
            auxiliary?.Dispose();
            auxiliary = null;
            AuxiliaryPanel = HasLastEditError ? LastEditError : null;
            return;
        }

        if (auxiliary is null)
        {
            auxiliary = new DopingEditorAuxiliaryViewModel(
                Project,
                previewSource,
                modelHasher,
                timeProvider,
                dispatcher,
                viewerSceneService: viewerSceneService,
                selectedDopingId: () => Table.SelectedRow?.ObjectId);
            auxiliary.NavigationRequested += OnAuxiliaryNavigationRequested;
        }

        auxiliary.EditError = LastEditError;
        AuxiliaryPanel = auxiliary;
    }

    private ImmutableArray<Diagnostic> DiagnosticsFor(Guid objectId) =>
        [
            .. Session.ValidationCoordinator.Diagnostics
                .Concat(DiagnosticSummary.Diagnostics)
                .Where(diagnostic => diagnostic.Path is { } path
                    && path.ObjectId == objectId
                    && string.Equals(path.Domain, ModelEditorDomains.Doping, StringComparison.Ordinal)),
        ];

    private string NextName()
    {
        var names = Names();
        for (var index = 1; ; index++)
        {
            var candidate = string.Create(CultureInfo.InvariantCulture, $"Doping {index}");
            if (!names.Contains(candidate))
            {
                return candidate;
            }
        }
    }

    private string UniqueName(string baseName)
    {
        var names = Names();
        if (!names.Contains(baseName))
        {
            return baseName;
        }

        for (var suffix = 2; ; suffix++)
        {
            var candidate = string.Create(CultureInfo.InvariantCulture, $"{baseName} {suffix}");
            if (!names.Contains(candidate))
            {
                return candidate;
            }
        }
    }

    private HashSet<string> Names() =>
        Project.Dopings.IsDefault
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : Project.Dopings
                .Select(static doping => doping.Name)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
}
