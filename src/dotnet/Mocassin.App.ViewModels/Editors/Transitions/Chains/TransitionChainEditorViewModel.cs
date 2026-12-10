// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.ModelTable;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Transitions;
using Mocassin.Symmetry.Transitions;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Transitions.Chains;

/// <summary>
/// The transition-chain master-detail editor. The table shows the pattern, position and linker shape, and the
/// derived automatic-inverse value; the detail is the visual chain builder with the read-only matrix preview.
/// </summary>
internal sealed class TransitionChainEditorViewModel : ModelEditorViewModel<TransitionChain>
{
    /// <summary>
    /// The chain table's column policy.
    /// </summary>
    public static readonly IReadOnlyList<ModelColumn> Columns =
    [
        new("Name", ModelColumnWidth.Star(2d)),
        new("Pattern", ModelColumnWidth.Fixed(110d)),
        new("Positions", ModelColumnWidth.Fixed(80d), SortKind: ModelSortKind.Number),
        new("Linkers", ModelColumnWidth.Star(2d), IsSortable: false),
        new("Inverse", ModelColumnWidth.Fixed(80d), IsSortable: false),
        new("Status", ModelColumnWidth.Fixed(80d), IsSortable: false),
    ];

    private readonly ITransitionPreviewService previewService;

    /// <summary>
    /// Initializes the chain editor.
    /// </summary>
    /// <param name="session">The project session.</param>
    /// <param name="layout">The shell-owned editor pane layout.</param>
    /// <param name="previewService">The shared transition preview service.</param>
    public TransitionChainEditorViewModel(
        ProjectSession session,
        IEditorPaneLayout layout,
        ITransitionPreviewService previewService)
        : base(session, ModelEditorDomains.Chains, layout)
    {
        this.previewService = previewService ?? throw new ArgumentNullException(nameof(previewService));
        Table.SetColumns(Columns);
        RebuildRows();
    }

    /// <inheritdoc />
    protected override IReadOnlyCollection<string> Domains => [ModelEditorDomains.Chain];

    /// <inheritdoc />
    protected override ImmutableArray<TransitionChain> GetModels(ProjectModel project) =>
        project.Chains.IsDefault ? [] : project.Chains;

    /// <inheritdoc />
    protected override Guid GetId(TransitionChain model) => model.Id.Value;

    /// <inheritdoc />
    protected override ModelTableRow ToRow(TransitionChain model)
    {
        var severity = SeverityFor(model.Id.Value);
        var linkers = model.Linkers.IsDefault
            ? string.Empty
            : string.Join(
                ", ",
                model.Linkers.Select(static linker => linker == TransitionLinker.Dynamic ? "D" : "S"));
        return new ModelTableRow(
            model.Id.Value,
            [
                ModelTableCell.OfText(model.Name),
                ModelTableCell.OfText(model.Pattern.ToString()),
                ModelTableCell.OfNumber(model.GroupIds.IsDefault ? 0 : model.GroupIds.Length),
                ModelTableCell.OfText(linkers),
                ModelTableCell.OfText(model.GeneratesReverse ? "yes" : "no"),
                ModelTableCell.OfText(severity == ModelRowSeverity.None ? string.Empty : severity.ToString()),
            ],
            severity,
            severity.ToString());
    }

    /// <inheritdoc />
    protected override ModelDetailViewModel? CreateDetailFor(TransitionChain model) =>
        new TransitionChainDetailViewModel(model, Project, previewService);

    /// <inheritdoc />
    protected override void AddCore()
    {
        var groups = Project.StateChangeGroups.IsDefault ? [] : Project.StateChangeGroups;
        if (groups.Length < 2)
        {
            return;
        }

        var chain = new TransitionChain(
            TransitionChainId.New(),
            NextName(),
            TransitionPattern.Metropolis2,
            [groups[0].Id, groups[1].Id],
            [TransitionLinker.Dynamic],
            true);
        AddChain(chain);
    }

    /// <inheritdoc />
    protected override void DuplicateCore(Guid objectId)
    {
        var source = Project.Find(TransitionChainId.Create(objectId));
        if (source is null)
        {
            return;
        }

        AddChain(source with
        {
            Id = TransitionChainId.New(),
            Name = UniqueName(source.Name + " copy"),
        });
    }

    /// <inheritdoc />
    protected override bool RemoveCore(Guid objectId)
    {
        var result = Coordinator.Apply(
            "Remove transition chain",
            (editor, project) => editor.RemoveTransitionChain(project, TransitionChainId.Create(objectId)));
        return result.Outcome == EditApplyOutcome.Applied && result.HasChange;
    }

    /// <inheritdoc />
    protected override IReadOnlyList<string> GetInspectorDetails(ModelTableRow row)
    {
        var chain = Project.Find(TransitionChainId.Create(row.ObjectId));
        if (chain is null)
        {
            return [];
        }

        var kinetic = Project.KineticTransitions.IsDefault ? [] : Project.KineticTransitions;
        var metropolis = Project.MetropolisTransitions.IsDefault ? [] : Project.MetropolisTransitions;
        var bound = kinetic.Count(transition => transition.ChainId == chain.Id)
            + metropolis.Count(transition => transition.ChainId == chain.Id);
        var derived = TransitionChainPatterns.GeneratesReverse(chain.Pattern);
        var inverse = $"Automatic inverse: {(derived ? "yes" : "no")} (derived from the pattern)";
        if (chain.GeneratesReverse != derived)
        {
            inverse += " — the stored value disagrees (TRN024)";
        }

        return
        [
            $"Pattern: {chain.Pattern}",
            $"Positions: {(chain.GroupIds.IsDefault ? 0 : chain.GroupIds.Length)}",
            $"Linkers: {(chain.Linkers.IsDefault ? 0 : chain.Linkers.Length)}",
            inverse,
            $"Matrix previews: {bound} bound transition(s)",
        ];
    }

    private void AddChain(TransitionChain chain)
    {
        var result = Coordinator.Apply(
            "Add transition chain",
            (editor, project) => editor.AddTransitionChain(project, chain));
        if (result.Outcome == EditApplyOutcome.Applied && result.HasChange)
        {
            RequestSelection(chain.Id.Value);
        }
    }

    private ModelRowSeverity SeverityFor(Guid objectId)
    {
        var diagnostics = Session.ValidationCoordinator.Diagnostics
            .Concat(DiagnosticSummary.Diagnostics)
            .Where(diagnostic => diagnostic.Path is { } path
                && path.ObjectId == objectId
                && string.Equals(path.Domain, ModelEditorDomains.Chain, StringComparison.Ordinal))
            .ToArray();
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
        var names = (Project.Chains.IsDefault ? [] : Project.Chains)
            .Select(static chain => chain.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var index = 1; ; index++)
        {
            var candidate = string.Create(CultureInfo.InvariantCulture, $"Transition chain {index}");
            if (!names.Contains(candidate))
            {
                return candidate;
            }
        }
    }

    private string UniqueName(string baseName)
    {
        var names = (Project.Chains.IsDefault ? [] : Project.Chains)
            .Select(static chain => chain.Name)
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
