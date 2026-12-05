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

namespace Mocassin.App.ViewModels.Editors.Transitions.StateChanges;

/// <summary>
/// The state-change master-detail editor. The table shows the donor/acceptor pair and the direct group count; the
/// detail edits the name and the two particle references. Deleting is blocked by direct group dependents, and the
/// explicit cascade is one typed <see cref="ProjectEditor"/> operation and one undo entry.
/// </summary>
internal sealed class StateChangeEditorViewModel : ModelEditorViewModel<StateChange>
{
    /// <summary>
    /// The state-change table's column policy.
    /// </summary>
    public static readonly IReadOnlyList<ModelColumn> Columns =
    [
        new("Name", ModelColumnWidth.Star(2d)),
        new("Donor", ModelColumnWidth.Star(1.4d)),
        new("Acceptor", ModelColumnWidth.Star(1.4d)),
        new("Groups", ModelColumnWidth.Fixed(84d), SortKind: ModelSortKind.Number),
        new("Status", ModelColumnWidth.Fixed(90d), IsSortable: false),
    ];

    /// <summary>
    /// Initializes the state-change editor.
    /// </summary>
    /// <param name="session">The project session.</param>
    /// <param name="layout">The shell-owned editor pane layout.</param>
    public StateChangeEditorViewModel(ProjectSession session, IEditorPaneLayout layout)
        : base(session, ModelEditorDomains.StateChanges, layout)
    {
        Table.SetColumns(Columns);
        Table.IsMultiSelectEnabled = true;
        RebuildRows();
    }

    /// <inheritdoc />
    protected override ImmutableArray<StateChange> GetModels(ProjectModel project) =>
        project.StateChanges.IsDefault ? [] : project.StateChanges;

    /// <inheritdoc />
    protected override Guid GetId(StateChange model) => model.Id.Value;

    /// <inheritdoc />
    protected override ModelTableRow ToRow(StateChange model)
    {
        var diagnostics = DiagnosticsFor(model.Id.Value);
        var severity = SeverityOf(diagnostics);
        return new ModelTableRow(
            model.Id.Value,
            [
                ModelTableCell.OfText(model.Name),
                ModelTableCell.OfText(ParticleText(Project, model.DonorParticleId)),
                ModelTableCell.OfText(ParticleText(Project, model.AcceptorParticleId)),
                ModelTableCell.OfNumber(DirectGroupCount(model.Id)),
                ModelTableCell.OfText(severity == ModelRowSeverity.None ? string.Empty : severity.ToString()),
            ],
            severity,
            severity == ModelRowSeverity.None ? string.Empty : severity.ToString());
    }

    /// <inheritdoc />
    protected override ModelDetailViewModel? CreateDetailFor(StateChange model) =>
        new StateChangeDetailViewModel(model, Project);

    /// <inheritdoc />
    protected override void AddCore()
    {
        if (Project.Particles.IsDefaultOrEmpty)
        {
            return;
        }

        AddStateChange(NextName(), Project.Particles[0].Id, ParticleId.Void);
    }

    /// <inheritdoc />
    protected override void DuplicateCore(Guid objectId)
    {
        var source = Project.Find(StateChangeId.Create(objectId));
        if (source is null)
        {
            return;
        }

        AddStateChange(UniqueName(source.Name + " copy"), source.DonorParticleId, source.AcceptorParticleId);
    }

    /// <inheritdoc />
    protected override bool RemoveManyCore(IReadOnlyList<Guid> objectIds)
    {
        var steps = objectIds
            .Select(id => (Func<ProjectEditor, ProjectModel, ProjectEditResult>)((editor, project) =>
                editor.RemoveStateChange(project, StateChangeId.Create(id))))
            .ToArray();
        if (steps.Length == 0)
        {
            return false;
        }

        var result = Coordinator.Apply("Remove state change(s)", BulkEditComposer.Compose(steps));
        return result.Outcome == EditApplyOutcome.Applied && result.HasChange;
    }

    /// <summary>
    /// Adds one state change through the coordinator as one undo entry.
    /// </summary>
    /// <param name="name">The unique name.</param>
    /// <param name="donor">The donor particle.</param>
    /// <param name="acceptor">The acceptor particle.</param>
    /// <returns>The new id, or <see langword="null"/> when the edit was refused.</returns>
    public StateChangeId? AddStateChange(string name, ParticleId donor, ParticleId acceptor)
    {
        var id = StateChangeId.New();
        var result = Coordinator.Apply(
            "Add state change",
            (editor, project) => editor.AddStateChange(project, new StateChange(id, name, donor, acceptor)));
        if (result.Outcome != EditApplyOutcome.Applied || !result.HasChange)
        {
            return null;
        }

        RequestSelection(id.Value);
        return id;
    }

    /// <summary>
    /// Removes one state change and its transitive dependents as one typed operation and one undo entry.
    /// </summary>
    /// <param name="objectId">The state-change id.</param>
    /// <returns>The app-level result.</returns>
    public EditApplyResult RemoveWithDependents(Guid objectId) =>
        Coordinator.Apply(
            "Remove state change and dependents",
            (editor, project) => editor.RemoveStateChange(
                project,
                StateChangeId.Create(objectId),
                removeDependents: true));

    /// <summary>
    /// Gets the transitive dependents of one state change for the cascade confirmation.
    /// </summary>
    /// <param name="objectId">The state-change id.</param>
    /// <returns>The groups, chains, transitions, and reverse links that would be removed.</returns>
    public ImmutableArray<ModelUsageEntry> GetCascadeDependents(Guid objectId) =>
        Usages.GetTransitiveDependents(ModelObjectRef.StateChange(StateChangeId.Create(objectId)));

    /// <summary>
    /// Formats a particle reference for the table and pickers.
    /// </summary>
    /// <param name="project">The current project.</param>
    /// <param name="id">The particle id.</param>
    /// <returns>The symbol, name, and charge text.</returns>
    public static string ParticleText(ProjectModel project, ParticleId id)
    {
        if (id == ParticleId.Void)
        {
            return "∅ (Void, 0)";
        }

        var particle = project.Find(id);
        return particle is null
            ? id.Value.ToString("D", CultureInfo.InvariantCulture)
            : string.Create(
                CultureInfo.InvariantCulture,
                $"{particle.Symbol} ({particle.Name}, {FormatCharge(particle.Charge.Value)})");
    }

    /// <summary>
    /// Formats a charge with an explicit sign except for zero.
    /// </summary>
    /// <param name="charge">The charge in elementary units.</param>
    /// <returns>The invariant charge text.</returns>
    public static string FormatCharge(double charge) =>
        charge.ToString("+0.###;-0.###;0", CultureInfo.InvariantCulture);

    private int DirectGroupCount(StateChangeId id) =>
        Usages.GetDependents(ModelObjectRef.StateChange(id))
            .Count(static usage => usage.Kind == ModelUsageKind.StateChangeGroup);

    private ImmutableArray<Diagnostic> DiagnosticsFor(Guid objectId) =>
        [
            .. Session.ValidationCoordinator.Diagnostics
                .Concat(DiagnosticSummary.Diagnostics)
                .Where(diagnostic => diagnostic.Path is { } path
                    && path.ObjectId == objectId
                    && string.Equals(path.Domain, ModelEditorDomains.StateChange, StringComparison.Ordinal)),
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
        var names = Project.StateChanges
            .Select(static change => change.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var index = 1; ; index++)
        {
            var candidate = string.Create(CultureInfo.InvariantCulture, $"State change {index}");
            if (!names.Contains(candidate))
            {
                return candidate;
            }
        }
    }

    private string UniqueName(string baseName)
    {
        var names = Project.StateChanges
            .Select(static change => change.Name)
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
