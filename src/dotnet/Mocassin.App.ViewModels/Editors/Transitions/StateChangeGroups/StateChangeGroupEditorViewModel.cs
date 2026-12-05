// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.ModelTable;
using Mocassin.App.ViewModels.Editors.Usage;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Transitions;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Transitions.StateChangeGroups;

/// <summary>
/// The state-change-group master-detail editor. The table shows member and direct chain counts; the detail edits
/// the ordered membership. A group can also be made from a multi-selection of state changes as one typed
/// <see cref="ProjectEditor"/> operation and one undo entry.
/// </summary>
internal sealed partial class StateChangeGroupEditorViewModel : ModelEditorViewModel<StateChangeGroup>
{
    /// <summary>
    /// The group table's column policy.
    /// </summary>
    public static readonly IReadOnlyList<ModelColumn> Columns =
    [
        new("Name", ModelColumnWidth.Star(2d)),
        new("Members", ModelColumnWidth.Fixed(90d), SortKind: ModelSortKind.Number),
        new("Chains", ModelColumnWidth.Fixed(84d), SortKind: ModelSortKind.Number),
        new("Status", ModelColumnWidth.Fixed(90d), IsSortable: false),
    ];

    private readonly MakeStateChangeGroupPanelViewModel makeGroupPanel;

    /// <summary>
    /// Initializes the state-change-group editor.
    /// </summary>
    /// <param name="session">The project session.</param>
    /// <param name="layout">The shell-owned editor pane layout.</param>
    public StateChangeGroupEditorViewModel(ProjectSession session, IEditorPaneLayout layout)
        : base(session, ModelEditorDomains.StateChangeGroups, layout)
    {
        makeGroupPanel = new MakeStateChangeGroupPanelViewModel(
            NextName,
            CreateGroupFromPanel,
            () => CanEdit);
        AuxiliaryPanel = makeGroupPanel;
        Table.SetColumns(Columns);
        Table.IsMultiSelectEnabled = true;
        RebuildRows();
        RefreshOptions(Project);
    }

    /// <summary>
    /// Gets the last refusal message from <see cref="MakeGroupFromSelection"/>.
    /// </summary>
    public string? LastMakeGroupError { get; private set; }

    /// <inheritdoc />
    protected override ImmutableArray<StateChangeGroup> GetModels(ProjectModel project) =>
        project.StateChangeGroups.IsDefault ? [] : project.StateChangeGroups;

    /// <inheritdoc />
    protected override Guid GetId(StateChangeGroup model) => model.Id.Value;

    /// <inheritdoc />
    protected override ModelTableRow ToRow(StateChangeGroup model)
    {
        var diagnostics = DiagnosticsFor(model.Id.Value);
        var severity = SeverityOf(diagnostics);
        return new ModelTableRow(
            model.Id.Value,
            [
                ModelTableCell.OfText(model.Name),
                ModelTableCell.OfNumber(model.StateChangeIds.IsDefault ? 0 : model.StateChangeIds.Length),
                ModelTableCell.OfNumber(DirectChainCount(model.Id)),
                ModelTableCell.OfText(severity == ModelRowSeverity.None ? string.Empty : severity.ToString()),
            ],
            severity,
            severity == ModelRowSeverity.None ? string.Empty : severity.ToString());
    }

    /// <inheritdoc />
    protected override ModelDetailViewModel? CreateDetailFor(StateChangeGroup model) =>
        new StateChangeGroupDetailViewModel(model, Project);

    /// <inheritdoc />
    protected override void AddCore()
    {
        if (Project.StateChanges.IsDefaultOrEmpty)
        {
            return;
        }

        MakeGroupFromSelection(NextName(), [Project.StateChanges[0].Id.Value]);
    }

    /// <inheritdoc />
    protected override void DuplicateCore(Guid objectId)
    {
        var source = Project.Find(StateChangeGroupId.Create(objectId));
        if (source is null)
        {
            return;
        }

        var group = source with
        {
            Id = StateChangeGroupId.New(),
            Name = UniqueName(source.Name + " copy"),
        };
        var result = Coordinator.Apply(
            "Duplicate state-change group",
            (editor, project) => editor.AddStateChangeGroup(project, group));
        if (result.Outcome == EditApplyOutcome.Applied && result.HasChange)
        {
            RequestSelection(group.Id.Value);
        }
    }

    /// <inheritdoc />
    protected override bool RemoveManyCore(IReadOnlyList<Guid> objectIds)
    {
        var steps = objectIds
            .Select(id => (Func<ProjectEditor, ProjectModel, ProjectEditResult>)((editor, project) =>
                editor.RemoveStateChangeGroup(project, StateChangeGroupId.Create(id))))
            .ToArray();
        if (steps.Length == 0)
        {
            return false;
        }

        var result = Coordinator.Apply("Remove state-change group(s)", BulkEditComposer.Compose(steps));
        return result.Outcome == EditApplyOutcome.Applied && result.HasChange;
    }

    /// <inheritdoc />
    protected override void RefreshOptions(ProjectModel project)
    {
        makeGroupPanel.Refresh(project);
    }

    /// <summary>
    /// Makes a group from an ordered state-change selection in one typed operation and one undo entry.
    /// </summary>
    /// <param name="name">The new group name.</param>
    /// <param name="stateChangeIds">The ordered state-change ids.</param>
    /// <returns>The new group id, or <see langword="null"/> when the edit was refused.</returns>
    public StateChangeGroupId? MakeGroupFromSelection(string name, IReadOnlyList<Guid> stateChangeIds)
    {
        LastMakeGroupError = null;
        if (string.IsNullOrWhiteSpace(name))
        {
            LastMakeGroupError = "TRN017: a state-change-group name must not be empty.";
            return null;
        }

        if (stateChangeIds.Count == 0)
        {
            LastMakeGroupError = "TRN005: a state-change group must contain at least one state change.";
            return null;
        }

        var ids = stateChangeIds.Select(StateChangeId.Create).ToImmutableArray();
        var result = Coordinator.Apply(
            "Make state-change group",
            (editor, project) => editor.MakeStateChangeGroup(project, name, ids));
        if (result.Outcome != EditApplyOutcome.Applied || !result.HasChange)
        {
            LastMakeGroupError = result.Message;
            return null;
        }

        var created = Project.StateChangeGroups.FirstOrDefault(candidate =>
            string.Equals(candidate.Name, name, StringComparison.Ordinal));
        if (created is not null)
        {
            RequestSelection(created.Id.Value);
        }

        return created?.Id;
    }

    /// <summary>
    /// Removes one group and its transitive dependents as one typed operation and one undo entry.
    /// </summary>
    /// <param name="objectId">The group id.</param>
    /// <returns>The app-level result.</returns>
    public EditApplyResult RemoveWithDependents(Guid objectId) =>
        Coordinator.Apply(
            "Remove state-change group and dependents",
            (editor, project) => editor.RemoveStateChangeGroup(
                project,
                StateChangeGroupId.Create(objectId),
                removeDependents: true));

    /// <summary>
    /// Gets the transitive dependents of one group for the cascade confirmation.
    /// </summary>
    /// <param name="objectId">The group id.</param>
    /// <returns>The chains, transitions, and reverse links that would be removed.</returns>
    public ImmutableArray<ModelUsageEntry> GetCascadeDependents(Guid objectId) =>
        Usages.GetTransitiveDependents(ModelObjectRef.StateChangeGroup(StateChangeGroupId.Create(objectId)));

    private string? CreateGroupFromPanel(string name, IReadOnlyList<Guid> stateChangeIds)
    {
        var id = MakeGroupFromSelection(name, stateChangeIds);
        return id is null ? LastMakeGroupError ?? "The group was refused." : null;
    }

    private int DirectChainCount(StateChangeGroupId id) =>
        Usages.GetDependents(ModelObjectRef.StateChangeGroup(id))
            .Count(static usage => usage.Kind == ModelUsageKind.TransitionChain);

    private ImmutableArray<Diagnostic> DiagnosticsFor(Guid objectId) =>
        [
            .. Session.ValidationCoordinator.Diagnostics
                .Concat(DiagnosticSummary.Diagnostics)
                .Where(diagnostic => diagnostic.Path is { } path
                    && path.ObjectId == objectId
                    && string.Equals(path.Domain, ModelEditorDomains.StateChangeGroup, StringComparison.Ordinal)),
        ];

    private static ModelRowSeverity SeverityOf(ImmutableArray<Diagnostic> diagnostics)
    {
        if (diagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
        {
            return ModelRowSeverity.Error;
        }

        if (diagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Warning))
        {
            return ModelRowSeverity.Warning;
        }

        return diagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Info)
            ? ModelRowSeverity.Info
            : ModelRowSeverity.None;
    }

    private string NextName()
    {
        var names = Project.StateChangeGroups
            .Select(static group => group.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var index = 1; ; index++)
        {
            var candidate = string.Create(CultureInfo.InvariantCulture, $"State-change group {index}");
            if (!names.Contains(candidate))
            {
                return candidate;
            }
        }
    }

    private string UniqueName(string baseName)
    {
        var names = Project.StateChangeGroups
            .Select(static group => group.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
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
}
