// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.Diagnostics;
using Mocassin.App.ViewModels.Editors.ModelTable;
using Mocassin.App.ViewModels.Editors.Usage;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Diagnostics;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors;

/// <summary>
/// The shared model-editor base: row projection, selection, search/filter/sort, the lazy usage index, inline
/// diagnostics, the empty/read-only state, and the document-scoped edit commands.
/// </summary>
/// <remarks>
/// The editor never mutates a project or a domain object and never builds a <c>ProjectChange</c>. A detail commits
/// a typed <c>ProjectEditor</c> operation through <see cref="ProjectEditCoordinator"/>, which remains the single
/// write path. Subscriptions are removed on <see cref="Dispose"/> or document close.
/// </remarks>
internal abstract partial class ModelEditorViewModel : ObservableObject, IDisposable
{
    private readonly ProjectSession session;
    private readonly IEditorPaneLayout layout;
    private ModelUsageIndex? usageIndex;
    private ProjectModel? usageSnapshot;
    private ImmutableArray<Diagnostic> rejectedDiagnostics = [];
    private string? pendingFocus;
    private readonly Removal.PendingRemovalViewModel pendingRemoval;
    private string? detailMessage;
    private ModelEditorState state;
    private ModelDetailViewModel? detail;
    private object? auxiliaryPanel;
    private bool disposed;

    /// <summary>
    /// Initializes a model editor.
    /// </summary>
    /// <param name="session">The project session that owns the document and coordinator.</param>
    /// <param name="descriptor">The domain descriptor.</param>
    /// <param name="layout">The shell-owned editor pane layout.</param>
    /// <param name="openProblems">The optional Problems-channel activation.</param>
    protected ModelEditorViewModel(
        ProjectSession session,
        ModelEditorDescriptor descriptor,
        IEditorPaneLayout layout,
        Action? openProblems = null)
    {
        this.session = session ?? throw new ArgumentNullException(nameof(session));
        this.layout = layout ?? throw new ArgumentNullException(nameof(layout));
        Descriptor = descriptor ?? throw new ArgumentNullException(nameof(descriptor));
        Coordinator = session.EditCoordinator;
        Table = new ModelTableViewModel { EmptyMessage = descriptor.EmptyMessage };
        DiagnosticSummary = new ModelDiagnosticSummaryViewModel(openProblems);

        AddCommand = new RelayCommand(Add, () => CanAdd);
        RemoveCommand = new RelayCommand(
            () => TryRemoveSelected(),
            () => CanMutateSelection);
        DuplicateCommand = new RelayCommand(
            () => DuplicateSelected(),
            () => CanDuplicateSelection);
        ShowUsagesCommand = new RelayCommand(ShowUsages, () => Table.SelectedRow is not null);
        OpenUsageCommand = new RelayCommand<ModelUsageEntry>(
            entry => RequestNavigation(entry!.ToPath()),
            entry => entry is { IsNavigable: true });
        pendingRemoval = new Removal.PendingRemovalViewModel(
            objectIds => RemoveManyCore(objectIds));
        pendingRemoval.PropertyChanged += OnPendingRemovalChanged;

        Table.PropertyChanged += OnTablePropertyChanged;
        Coordinator.ProjectChanged += OnProjectChanged;
        Coordinator.EditRejected += OnEditRejected;
        session.ValidationCoordinator.Changed += OnValidationChanged;
        layout.PropertyChanged += OnLayoutPropertyChanged;

        Reload(preserveSelection: null);
    }

    /// <summary>
    /// Gets the project session.
    /// </summary>
    public ProjectSession Session => session;

    /// <summary>
    /// Gets the single write path.
    /// </summary>
    public ProjectEditCoordinator Coordinator { get; }

    /// <summary>
    /// Gets the table surface state.
    /// </summary>
    public ModelTableViewModel Table { get; }

    /// <summary>
    /// Gets the domain descriptor.
    /// </summary>
    public ModelEditorDescriptor Descriptor { get; }

    /// <summary>
    /// Gets the inline validation summary.
    /// </summary>
    public ModelDiagnosticSummaryViewModel DiagnosticSummary { get; }

    /// <summary>
    /// Gets the editor state.
    /// </summary>
    public ModelEditorState State
    {
        get => state;
        private set => SetProperty(ref state, value);
    }

    /// <summary>
    /// Gets a value indicating whether the session may edit.
    /// </summary>
    public bool CanEdit => Coordinator.CanEdit;

    /// <summary>
    /// Gets a value indicating whether the session is read-only.
    /// </summary>
    public bool IsReadOnly => !CanEdit;

    /// <summary>
    /// Gets the shell-owned editor pane layout.
    /// </summary>
    public IEditorPaneLayout PaneLayout => layout;

    /// <summary>
    /// Gets a value indicating whether the document can add a new object. A read-only-by-nature document
    /// overrides this to false; the default preserves the historical <see cref="CanEdit"/> predicate.
    /// </summary>
    protected virtual bool CanAdd => CanEdit;

    /// <summary>
    /// Gets a value indicating whether the selected row can be mutated.
    /// </summary>
    public virtual bool CanMutateSelection =>
        CanEdit && Table.SelectedRow is not null && !IsSelectedObjectReadOnly;

    /// <summary>
    /// Gets a value indicating whether the selected row can be duplicated.
    /// </summary>
    protected virtual bool CanDuplicateSelection => CanMutateSelection;

    /// <summary>
    /// Gets the selection pane's share of the editor width.
    /// </summary>
    public double EditorFraction => layout.EditorFraction;

    /// <summary>
    /// Gets the active detail editor, if a row is selected.
    /// </summary>
    public ModelDetailViewModel? Detail
    {
        get => detail;
        private set => SetProperty(ref detail, value);
    }

    /// <summary>
    /// Gets the optional domain-specific auxiliary panel (for example an Add/Duplicate refusal message or the
    /// doping sequence/preview panel). The shared document view resolves its template through the view locator and
    /// places it according to <see cref="AuxiliaryPlacement"/>.
    /// </summary>
    public object? AuxiliaryPanel
    {
        get => auxiliaryPanel;
        protected set => SetProperty(ref auxiliaryPanel, value);
    }

    /// <summary>
    /// Gets where the shared document view places <see cref="AuxiliaryPanel"/>. The default is the top auto-sized
    /// card stack, above the master-detail surface; an editor with a tall auxiliary panel overrides this to
    /// <see cref="ModelEditorAuxiliaryPlacement.Bottom"/>.
    /// </summary>
    public virtual ModelEditorAuxiliaryPlacement AuxiliaryPlacement => ModelEditorAuxiliaryPlacement.Top;

    /// <summary>
    /// Gets the read-only explanation shown when a selected row has no editable detail (for example the void
    /// particle).
    /// </summary>
    public string? DetailMessage
    {
        get => detailMessage;
        private set => SetProperty(ref detailMessage, value);
    }

    /// <summary>
    /// Gets a value indicating whether the selected row is read-only (frameworks can pin a synthetic row).
    /// </summary>
    public bool IsSelectedObjectReadOnly => Table.SelectedRow is { } row && IsReadOnlyObject(row.ObjectId);

    /// <summary>Gets a value indicating whether a removal awaits confirmation.</summary>
    public bool HasPendingRemove => pendingRemoval.IsPending;

    /// <summary>Gets the confirmation prompt for the pending removal.</summary>
    public string? PendingRemoveText => pendingRemoval.Text;

    /// <summary>
    /// Gets the pending focus request for a view that attaches after navigation.
    /// </summary>
    public string? PendingFocus => pendingFocus;

    /// <summary>
    /// Gets the command that adds a new object.
    /// </summary>
    public IRelayCommand AddCommand { get; }

    /// <summary>
    /// Gets the command that removes the selected object after the blocked-delete check.
    /// </summary>
    public IRelayCommand RemoveCommand { get; }

    /// <summary>
    /// Gets the command that duplicates the selected object.
    /// </summary>
    public IRelayCommand DuplicateCommand { get; }

    /// <summary>
    /// Gets the command that shows the selected object's usages.
    /// </summary>
    public IRelayCommand ShowUsagesCommand { get; }

    /// <summary>
    /// Gets the ordered shared list actions for the main table.
    /// </summary>
    public virtual IReadOnlyList<EditableListAction> ListActions =>
    [
        new("add", "Add", AddCommand, false, "Add a new object (Ctrl+N)."),
        new("remove", "Remove", RemoveCommand, true, "Remove the selected object (Delete)."),
        new("duplicate", "Duplicate", DuplicateCommand, true, "Duplicate the selected object (Ctrl+D)."),
    ];

    /// <summary>
    /// Gets the command that navigates to one usage entry.
    /// </summary>
    public IRelayCommand<ModelUsageEntry> OpenUsageCommand { get; }

    /// <summary>
    /// Gets the command that confirms a pending removal.
    /// </summary>
    public IRelayCommand ConfirmRemoveCommand => pendingRemoval.ConfirmCommand;

    /// <summary>
    /// Gets the command that cancels a pending removal.
    /// </summary>
    public IRelayCommand CancelRemoveCommand => pendingRemoval.CancelCommand;

    /// <summary>
    /// Raised when a navigation request asks a view to focus a field.
    /// </summary>
    public event EventHandler<string>? FocusRequested;

    /// <summary>
    /// Raised when a usage/dependent action asks the shell to navigate to a model path.
    /// </summary>
    public event EventHandler<ModelPath>? NavigationRequested;

    /// <summary>
    /// Gets the model-path domains whose diagnostics belong to this editor.
    /// </summary>
    protected virtual IReadOnlyCollection<string> Domains => [Descriptor.Domain];

    /// <summary>
    /// Rebuilds the rows after a domain editor has configured its column policy.
    /// </summary>
    protected void RebuildRows() => Reload(Table.SelectedRow?.ObjectId);

    /// <summary>
    /// Determines whether one projected row is read-only (the default is editable).
    /// </summary>
    /// <param name="objectId">The row's object id.</param>
    /// <returns><see langword="true"/> when the row is a pinned, read-only row.</returns>
    protected virtual bool IsReadOnlyObject(Guid objectId) => false;

    /// <summary>
    /// Gets the explanation for a selected row that has no detail.
    /// </summary>
    /// <param name="objectId">The row's object id.</param>
    /// <returns>The explanation, or <see langword="null"/>.</returns>
    protected virtual string? GetDetailMessage(Guid objectId) => null;

    /// <summary>
    /// Removes several objects after the framework's per-object blocked-delete check.
    /// </summary>
    /// <param name="objectIds">The selected object ids.</param>
    /// <returns><see langword="true"/> when the removal was attempted.</returns>
    protected virtual bool RemoveManyCore(IReadOnlyList<Guid> objectIds) =>
        objectIds.All(RemoveCore);

    /// <summary>
    /// Gets the current project snapshot.
    /// </summary>
    protected ProjectModel Project => session.Project;

    /// <summary>
    /// Gets the lazy usage index for the current snapshot.
    /// </summary>
    public ModelUsageIndex Usages => EnsureUsages();

    /// <summary>
    /// Projects the domain objects into rows.
    /// </summary>
    /// <param name="project">The current snapshot.</param>
    /// <returns>The rows in domain order.</returns>
    protected abstract ImmutableArray<ModelTableRow> BuildRows(ProjectModel project);

    /// <summary>
    /// Creates the detail editor for one object.
    /// </summary>
    /// <param name="project">The current snapshot.</param>
    /// <param name="objectId">The selected object id.</param>
    /// <returns>The detail, or <see langword="null"/>.</returns>
    protected abstract ModelDetailViewModel? CreateDetail(ProjectModel project, Guid objectId);

    /// <summary>
    /// Determines whether an object's value changed between two snapshots.
    /// </summary>
    /// <param name="previous">The snapshot before the change.</param>
    /// <param name="current">The snapshot after the change.</param>
    /// <param name="objectId">The object id.</param>
    /// <returns><see langword="true"/> when the value changed.</returns>
    protected abstract bool IsValueChanged(ProjectModel previous, ProjectModel current, Guid objectId);

    /// <summary>
    /// Adds a new object. The domain editor overrides this.
    /// </summary>
    protected virtual void AddCore()
    {
    }

    /// <summary>
    /// Removes one object after the framework's blocked-delete pre-check.
    /// </summary>
    /// <param name="objectId">The object id.</param>
    /// <returns><see langword="true"/> when the removal was attempted.</returns>
    protected virtual bool RemoveCore(Guid objectId) => false;

    /// <summary>
    /// Duplicates one object.
    /// </summary>
    /// <param name="objectId">The object id.</param>
    protected virtual void DuplicateCore(Guid objectId)
    {
    }

    /// <summary>
    /// Refreshes reference options after a foreign edit.
    /// </summary>
    /// <param name="project">The current snapshot.</param>
    protected virtual void RefreshOptions(ProjectModel project)
    {
    }

    /// <summary>
    /// Selects one object by id.
    /// </summary>
    /// <param name="objectId">The object id.</param>
    /// <returns><see langword="true"/> when the object exists and was selected.</returns>
    public bool RequestSelection(Guid objectId)
    {
        if (!Table.SelectObject(objectId))
        {
            return false;
        }

        RefreshDetail();
        return true;
    }

    /// <summary>
    /// Applies a navigation intent. The master-detail base uses the table; form editors override this to resolve
    /// their own fields and matrix/child selections without a table row.
    /// </summary>
    /// <param name="path">The model path.</param>
    /// <param name="intent">The navigation intent.</param>
    /// <returns><see langword="false"/> when the target object does not exist.</returns>
    public virtual bool TryNavigate(ModelPath path, NavigationIntent intent)
    {
        ArgumentNullException.ThrowIfNull(path);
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

                if (!string.IsNullOrWhiteSpace(path.Property))
                {
                    RequestFocus(path.Property);
                }

                return true;
            default:
                return true;
        }
    }

    /// <summary>
    /// Requests focus for one property.
    /// </summary>
    /// <param name="property">The property name.</param>
    public void RequestFocus(string property)
    {
        if (string.IsNullOrWhiteSpace(property))
        {
            return;
        }

        pendingFocus = property;
        Detail?.FocusField(property);
        FocusRequested?.Invoke(this, property);
    }

    /// <summary>
    /// Requests shell navigation to one model path.
    /// </summary>
    /// <param name="path">The target path.</param>
    public void RequestNavigation(ModelPath path) => NavigationRequested?.Invoke(this, path);

    /// <summary>
    /// Consumes the pending focus request when a view attaches.
    /// </summary>
    /// <returns>The property name, or <see langword="null"/>.</returns>
    public string? ConsumePendingFocus()
    {
        var pending = pendingFocus;
        pendingFocus = null;
        return pending;
    }

    /// <summary>
    /// Shows a domain-created detail that is not tied to a selected row (for example an add form).
    /// </summary>
    /// <param name="detail">The detail, or <see langword="null"/> to clear it.</param>
    protected void ShowDetail(ModelDetailViewModel? detail)
    {
        // A new-object form is not tied to a table row. Clear the whole selection, not just SelectedRow, so a
        // stale multi-select entry cannot re-select the previously open object and replace the add form.
        if (detail?.IsNewDetail == true)
        {
            Table.UpdateSelection([]);
        }

        if (ReferenceEquals(deferredDetailRelease, detail))
        {
            deferredDetailRelease = null;
        }

        var previousDetail = Detail;
        if (previousDetail is not null)
        {
            previousDetail.NavigationRequested -= OnDetailNavigationRequested;
            if (!ReferenceEquals(previousDetail, detail))
            {
                ReleaseDetailOrDefer(previousDetail);
            }
        }

        if (detail is not null)
        {
            detail.Attach(Coordinator);
            detail.NavigationRequested += OnDetailNavigationRequested;
        }

        Detail = detail;
        DetailMessage = null;
        OnPropertyChanged(nameof(IsSelectedObjectReadOnly));
    }

    /// <summary>
    /// Removes the selected object unless the usage index reports a dependent. This is the direct, unconfirmed
    /// action; the <c>Delete</c> gesture goes through <see cref="RequestRemove"/>.
    /// </summary>
    /// <returns><see langword="true"/> when the removal was attempted.</returns>
    public bool TryRemoveSelected()
    {
        if (!TryGetRemovableSelection(out var removable) || BlockOnDependents(removable))
        {
            return false;
        }

        BlockedDeleteMessage = null;
        return RemoveManyCore(removable);
    }

    /// <summary>
    /// Requests removal of the selection after the blocked-delete check and asks for confirmation first.
    /// </summary>
    public void RequestRemove()
    {
        if (!TryGetRemovableSelection(out var removable) || BlockOnDependents(removable))
        {
            return;
        }

        BlockedDeleteMessage = null;
        pendingRemoval.Request(
            removable.Length == 1
                ? string.Create(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"Remove the selected {Descriptor.ObjectNoun}?")
                : string.Create(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"Remove {removable.Length} selected {Descriptor.ObjectNoun}s?"),
            removable);
    }

    private bool TryGetRemovableSelection(out Guid[] removable)
    {
        var rows = Table.SelectedRows.Count > 0
            ? Table.SelectedRows.ToArray()
            : Table.SelectedRow is { } single
                ? new[] { single }
                : Array.Empty<ModelTableRow>();
        removable = rows
            .Where(row => !IsReadOnlyObject(row.ObjectId))
            .Select(static row => row.ObjectId)
            .ToArray();
        return removable.Length > 0;
    }

    private void ClearPendingRemove() => pendingRemoval.Clear();

    /// <summary>
    /// Creates the inspector content for the active selection.
    /// </summary>
    /// <returns>The inspector summary.</returns>
    public object CreateInspector()
    {
        if (Table.SelectedRow is not { } row)
        {
            var noRowDetails = new List<string>
            {
                Table.MatchCountText,
                DiagnosticSummary.SummaryText,
            };
            noRowDetails.AddRange(GetInspectorDetails());
            return new InspectorSummaryViewModel(Descriptor.Title, noRowDetails);
        }

        var name = row.Cells.Length > 0 ? row.Cells[0].Text : Descriptor.ObjectNoun;
        var dependents = EnsureUsages().GetDependents(new ModelObjectRef(Descriptor.Domain, row.ObjectId));
        var details = new List<string>
        {
            $"{dependents.Length} usage(s)",
            DiagnosticSummary.SummaryText,
        };
        details.AddRange(GetInspectorDetails(row));
        details.AddRange(dependents.Select(static entry => $"{entry.DisplayName} — {entry.Description}"));
        return new InspectorSummaryViewModel(name, details);
    }

    /// <summary>
    /// Gets domain-specific inspector facts for the selected row.
    /// </summary>
    /// <param name="row">The selected row.</param>
    /// <returns>The additional facts, or an empty list.</returns>
    protected virtual IReadOnlyList<string> GetInspectorDetails(ModelTableRow row) => [];

    /// <summary>
    /// Gets domain-specific inspector facts for a form document with no selected row.
    /// </summary>
    /// <returns>The additional facts, or an empty list.</returns>
    protected virtual IReadOnlyList<string> GetInspectorDetails() => [];

    /// <inheritdoc />
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        Table.PropertyChanged -= OnTablePropertyChanged;
        Coordinator.ProjectChanged -= OnProjectChanged;
        Coordinator.EditRejected -= OnEditRejected;
        session.ValidationCoordinator.Changed -= OnValidationChanged;
        layout.PropertyChanged -= OnLayoutPropertyChanged;
        pendingRemoval.PropertyChanged -= OnPendingRemovalChanged;
        if (Detail is not null)
        {
            Detail.NavigationRequested -= OnDetailNavigationRequested;
            ReleaseDetailNow(Detail);
        }

        CompleteDeferredDetailRelease();
        usageIndex = null;
        usageSnapshot = null;
        FocusRequested = null;
        NavigationRequested = null;
        OnDisposed();
    }

    /// <summary>
    /// Called when the current detail is replaced or cleared, so a disposable detail can release resources.
    /// </summary>
    /// <param name="detail">The detail that is no longer active.</param>
    protected virtual void OnDetailReleased(ModelDetailViewModel? detail)
    {
    }

    /// <summary>
    /// Called after the editor unsubscribes; a parent editor disposes its child forms here.
    /// </summary>
    protected virtual void OnDisposed()
    {
    }

    private ModelUsageIndex EnsureUsages()
    {
        var project = session.Project;
        if (usageIndex is null || !ReferenceEquals(usageSnapshot, project))
        {
            usageIndex = ModelUsageIndex.Create(project);
            usageSnapshot = project;
        }

        return usageIndex;
    }

    private void Add()
    {
        if (!CanEdit)
        {
            return;
        }

        AddCore();
    }

    /// <summary>
    /// Duplicates several selected objects in one domain action. The default duplicates each object through
    /// <see cref="DuplicateCore"/>; a multi-select batch editor overrides this to commit one atomic batch.
    /// </summary>
    /// <param name="objectIds">The selected object ids in table order.</param>
    protected virtual void DuplicateManyCore(IReadOnlyList<Guid> objectIds)
    {
        foreach (var objectId in objectIds)
        {
            DuplicateCore(objectId);
        }
    }

    private void DuplicateSelected()
    {
        if (!CanEdit || !CanDuplicateSelection || Table.SelectedRow is null)
        {
            return;
        }

        var ids = Table.SelectedRows.Count > 0
            ? Table.SelectedRows.Select(static row => row.ObjectId).ToArray()
            : [Table.SelectedRow.ObjectId];
        if (ids.Length > 0)
        {
            DuplicateManyCore(ids);
        }
    }

    private void Reload(Guid? preserveSelection)
    {
        var project = session.Project;
        Table.SetRows(BuildRows(project), preserveSelection);
        usageIndex = null;
        usageSnapshot = null;
        State = !CanEdit
            ? ModelEditorState.ReadOnly
            : Table.TotalCount == 0 ? ModelEditorState.Empty : ModelEditorState.Ready;
        RefreshDiagnostics();
        RefreshDetail();
        RefreshCommands();
    }

    private void OnEditRejected(object? sender, EditRejectedEventArgs args)
    {
        rejectedDiagnostics = args.Diagnostics.IsDefault ? [] : args.Diagnostics;
        RefreshDiagnostics();
    }

    private void OnValidationChanged(object? sender, EventArgs args)
    {
        RefreshDiagnostics();
        OnValidationStateChanged();
    }

    /// <summary>
    /// Called after the private diagnostics refresh when the validation coordinator reports a change.
    /// A detail with validation-driven notes (for example the simulation transition section) overrides this
    /// rather than re-running validation.
    /// </summary>
    protected virtual void OnValidationStateChanged()
    {
    }

    private void OnLayoutPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(IEditorPaneLayout.EditorFraction))
        {
            OnPropertyChanged(nameof(EditorFraction));
        }
    }

    private void OnTablePropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(ModelTableViewModel.SelectedRow))
        {
            SelectedUsages = [];
            BlockedDeleteMessage = null;
            RefreshDetail();
            RefreshCommands();
        }
    }

    private void OnPendingRemovalChanged(object? sender, PropertyChangedEventArgs args)
    {
        switch (args.PropertyName)
        {
            case nameof(Removal.PendingRemovalViewModel.IsPending):
                OnPropertyChanged(nameof(HasPendingRemove));
                break;
            case nameof(Removal.PendingRemovalViewModel.Text):
                OnPropertyChanged(nameof(PendingRemoveText));
                break;
        }
    }

    private bool RowExists(Guid objectId) => Table.ContainsObject(objectId);

    private void OnDetailNavigationRequested(object? sender, ModelPath path) => RequestNavigation(path);

    private void RefreshDetail()
    {
        var selected = Table.SelectedRow;
        if (selected is null)
        {
            if (Detail is not null)
            {
                Detail.NavigationRequested -= OnDetailNavigationRequested;
                ReleaseDetailOrDefer(Detail);
            }

            Detail = null;
            DetailMessage = null;
            OnPropertyChanged(nameof(IsSelectedObjectReadOnly));
            return;
        }

        if (Detail is not null && Detail.ObjectId == selected.ObjectId)
        {
            DetailMessage = null;
            OnPropertyChanged(nameof(IsSelectedObjectReadOnly));
            return;
        }

        if (Detail is not null)
        {
            Detail.NavigationRequested -= OnDetailNavigationRequested;
            ReleaseDetailOrDefer(Detail);
        }

        var created = CreateDetail(session.Project, selected.ObjectId);
        if (created is not null)
        {
            created.Attach(Coordinator);
            created.NavigationRequested += OnDetailNavigationRequested;
            if (pendingFocus is { } focus)
            {
                created.FocusField(focus);
            }
        }

        Detail = created;
        DetailMessage = created is null ? GetDetailMessage(selected.ObjectId) : null;
        OnPropertyChanged(nameof(IsSelectedObjectReadOnly));
    }

    private void RefreshCommands()
    {
        AddCommand.NotifyCanExecuteChanged();
        RemoveCommand.NotifyCanExecuteChanged();
        DuplicateCommand.NotifyCanExecuteChanged();
        ShowUsagesCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanEdit));
        OnPropertyChanged(nameof(IsReadOnly));
        OnPropertyChanged(nameof(CanMutateSelection));
        OnPropertyChanged(nameof(IsSelectedObjectReadOnly));
        OnPropertyChanged(nameof(State));
    }

    private void RefreshDiagnostics()
    {
        var domains = Domains;
        var validation = session.ValidationCoordinator.Diagnostics;
        var filtered = validation
            .Where(diagnostic => diagnostic.Path is null
                || domains.Contains(diagnostic.Path.Domain, StringComparer.Ordinal))
            .Concat(rejectedDiagnostics)
            .Distinct()
            .OrderBy(static diagnostic => diagnostic.Path?.Domain, StringComparer.Ordinal)
            .ThenBy(static diagnostic => diagnostic.Code, StringComparer.Ordinal);
        DiagnosticSummary.SetDiagnostics(filtered);
    }
}
