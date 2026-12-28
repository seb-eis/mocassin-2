// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.ModelTable;
using Mocassin.App.ViewModels.Editors.Transitions.Preview;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.ViewModels.Viewer.Scene;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Transitions;
using Mocassin.Packages.Transitions;
using Mocassin.Symmetry.Transitions;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Transitions.Kmc;

/// <summary>
/// The KMC-transition master-detail editor. The table shows the chain, path length, advisory expanded count,
/// stability summary, and reverse-link count; the detail owns the ordered reference path and its pre-apply gate.
/// </summary>
internal sealed class KineticTransitionEditorViewModel : ModelEditorViewModel<KineticTransition>
{
    /// <summary>
    /// The KMC-transition table's column policy.
    /// </summary>
    public static readonly IReadOnlyList<ModelColumn> Columns =
    [
        new("Name", ModelColumnWidth.Star(1.6d)),
        new("Chain", ModelColumnWidth.Star(1.4d)),
        new("Points", ModelColumnWidth.Fixed(56d), SortKind: ModelSortKind.Number),
        new("Expanded", ModelColumnWidth.Fixed(68d), SortKind: ModelSortKind.Number),
        new("Stability", ModelColumnWidth.Star(1.2d), IsSortable: false),
        new("Reverse", ModelColumnWidth.Fixed(64d), SortKind: ModelSortKind.Number),
    ];

    private static readonly ITransitionPreviewService fallbackPreviewService = new TransitionPreviewService();

    private readonly ITransitionPreviewService? previewService;
    private readonly TransitionPathValidator pathValidator;
    private readonly PreviewScheduler? previewScheduler;
    private readonly TransitionCompilePreviewController compileController;
    private readonly ViewerSceneService? viewerSceneService;
    private string? lastEditError;

    /// <summary>
    /// Initializes the KMC-transition editor.
    /// </summary>
    /// <param name="session">The project session.</param>
    /// <param name="layout">The shell-owned editor pane layout.</param>
    /// <param name="previewService">The shared transition preview service.</param>
    /// <param name="pathValidator">The symmetry path validator.</param>
    /// <param name="previewScheduler">The optional debounced preview scheduler.</param>
    /// <param name="rulePreviewSource">The optional app-internal compiler-preview source.</param>
    /// <param name="viewerSceneService">The optional shared viewer scene service.</param>
    public KineticTransitionEditorViewModel(
        ProjectSession session,
        IEditorPaneLayout layout,
        ITransitionPreviewService previewService,
        TransitionPathValidator pathValidator,
        PreviewScheduler? previewScheduler = null,
        ITransitionRulePreviewSource? rulePreviewSource = null,
        ViewerSceneService? viewerSceneService = null)
        : base(session, ModelEditorDomains.KineticTransitions, layout)
    {
        this.previewService = previewService ?? throw new ArgumentNullException(nameof(previewService));
        this.pathValidator = pathValidator ?? throw new ArgumentNullException(nameof(pathValidator));
        this.previewScheduler = previewScheduler;
        this.viewerSceneService = viewerSceneService;
        compileController = new TransitionCompilePreviewController(
            rulePreviewSource ?? new TransitionRulePreviewSource(new TransitionRulePreviewService()));
        Table.SetColumns(Columns);
        RebuildRows();
    }

    /// <summary>Gets the most recent Add/Duplicate refusal message.</summary>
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

    /// <summary>Gets a value indicating whether the last Add/Duplicate attempt was refused.</summary>
    public bool HasLastEditError => !string.IsNullOrWhiteSpace(LastEditError);

    /// <inheritdoc />
    protected override IReadOnlyCollection<string> Domains => [ModelEditorDomains.KineticTransition];

    /// <inheritdoc />
    protected override ImmutableArray<KineticTransition> GetModels(ProjectModel project) =>
        project.KineticTransitions.IsDefault ? [] : project.KineticTransitions;

    /// <inheritdoc />
    protected override Guid GetId(KineticTransition model) => model.Id.Value;

    /// <inheritdoc />
    protected override ModelTableRow ToRow(KineticTransition model)
    {
        var severity = SeverityFor(model.Id.Value);
        var chain = Project.Find(model.ChainId);
        var service = previewService ?? fallbackPreviewService;
        var preview = service.TryCreatePreview(model, Project, 1, 1, 1, out _);
        var points = model.ReferencePath.IsDefault ? 0 : model.ReferencePath.Length;
        var expanded = preview is null ? "—" : preview.ExpandedPaths.Length.ToString(CultureInfo.InvariantCulture);
        var stability = preview is null
            ? "—"
            : KineticTransitionRules.StabilitySummary(preview.ResolvedPath);
        var reverseCount = (Project.KineticTransitions.IsDefault ? [] : Project.KineticTransitions)
            .Count(candidate => candidate.ReverseTransitionId == model.Id);
        return new ModelTableRow(
            model.Id.Value,
            [
                ModelTableCell.OfText(model.Name),
                ModelTableCell.OfText(chain is null ? "—" : chain.Name),
                ModelTableCell.OfNumber(points),
                ModelTableCell.OfText(expanded),
                ModelTableCell.OfText(stability),
                ModelTableCell.OfNumber(reverseCount),
            ],
            severity,
            severity.ToString());
    }

    /// <inheritdoc />
    protected override ModelDetailViewModel? CreateDetailFor(KineticTransition model)
    {
        var service = previewService ?? fallbackPreviewService;
        return new KineticTransitionDetailViewModel(
            model,
            Project,
            service,
            pathValidator,
            previewScheduler,
            compileController,
            viewerSceneService);
    }

    /// <inheritdoc />
    protected override void AddCore()
    {
        LastEditError = null;
        if (TotalTransitionCount() >= 100)
        {
            LastEditError = "TRN019: keep at most 100 kinetic and Metropolis transitions in total.";
            return;
        }

        var chains = Project.Chains.IsDefault ? [] : Project.Chains;
        var chain = chains.FirstOrDefault(KineticTransitionRules.IsKineticCompatible);
        if (chain is null)
        {
            LastEditError = "Add a kinetic-compatible transition chain first.";
            return;
        }

        var transition = new KineticTransition(
            KineticTransitionId.New(),
            NextName(),
            chain.Id,
            [],
            null);
        AddTransition(transition);
    }

    /// <inheritdoc />
    protected override void DuplicateCore(Guid objectId)
    {
        LastEditError = null;
        var source = Project.Find(KineticTransitionId.Create(objectId));
        if (source is null)
        {
            return;
        }

        AddTransition(source with
        {
            Id = KineticTransitionId.New(),
            Name = UniqueName(source.Name + " copy"),
            ReverseTransitionId = null,
        });
    }

    /// <inheritdoc />
    protected override bool RemoveCore(Guid objectId)
    {
        var result = Coordinator.Apply(
            "Remove kinetic transition",
            (editor, project) => editor.RemoveKineticTransition(project, KineticTransitionId.Create(objectId)));
        LastEditError = result.Outcome == EditApplyOutcome.Applied ? null : result.Message;
        return result.Outcome == EditApplyOutcome.Applied && result.HasChange;
    }

    /// <inheritdoc />
    protected override IReadOnlyList<string> GetInspectorDetails(ModelTableRow row)
    {
        var transition = Project.Find(KineticTransitionId.Create(row.ObjectId));
        if (transition is null)
        {
            return [];
        }

        var chain = Project.Find(transition.ChainId);
        var service = previewService ?? fallbackPreviewService;
        var preview = service.TryCreatePreview(transition, Project, 1, 1, 1, out _);
        var reverseCount = (Project.KineticTransitions.IsDefault ? [] : Project.KineticTransitions)
            .Count(candidate => candidate.ReverseTransitionId == transition.Id);
        return
        [
            $"Chain: {(chain is null ? "—" : $"{chain.Name} ({chain.Pattern})")}",
            $"Path points: {(transition.ReferencePath.IsDefault ? 0 : transition.ReferencePath.Length)}",
            $"Expanded paths (advisory): {(preview is null ? "—" : preview.ExpandedPaths.Length.ToString(CultureInfo.InvariantCulture))}",
            $"Expected rules before conservation filtering: {(preview is null ? "—" : preview.ExpectedRuleCount.ToString(CultureInfo.InvariantCulture))}",
            $"Stability: {(preview is null ? "—" : KineticTransitionRules.StabilitySummary(preview.ResolvedPath))}",
            $"Reverse links: {reverseCount}",
        ];
    }

    private void AddTransition(KineticTransition transition)
    {
        var result = Coordinator.Apply(
            "Add kinetic transition",
            (editor, project) => editor.AddKineticTransition(project, transition));
        if (result.Outcome != EditApplyOutcome.Applied || !result.HasChange)
        {
            LastEditError = result.Message ?? "The kinetic transition was refused.";
            return;
        }

        RequestSelection(transition.Id.Value);
    }

    private int TotalTransitionCount()
    {
        var kinetic = Project.KineticTransitions.IsDefault ? 0 : Project.KineticTransitions.Length;
        var metropolis = Project.MetropolisTransitions.IsDefault ? 0 : Project.MetropolisTransitions.Length;
        return kinetic + metropolis;
    }

    private ModelRowSeverity SeverityFor(Guid objectId)
    {
        var diagnostics = Session.ValidationCoordinator.Diagnostics
            .Concat(DiagnosticSummary.Diagnostics)
            .Where(diagnostic => diagnostic.Path is { } path
                && path.ObjectId == objectId
                && string.Equals(path.Domain, ModelEditorDomains.KineticTransition, StringComparison.Ordinal))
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

    /// <inheritdoc />
    protected override void OnDetailReleased(ModelDetailViewModel? detail)
    {
        if (detail is KineticTransitionDetailViewModel transitionDetail)
        {
            transitionDetail.Dispose();
        }

        base.OnDetailReleased(detail);
    }

    /// <inheritdoc />
    protected override void OnDisposed()
    {
        previewScheduler?.Dispose();
        base.OnDisposed();
    }

    private string NextName()
    {
        var names = (Project.KineticTransitions.IsDefault ? [] : Project.KineticTransitions)
            .Select(static transition => transition.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var index = 1; ; index++)
        {
            var candidate = string.Create(CultureInfo.InvariantCulture, $"Kinetic transition {index}");
            if (!names.Contains(candidate))
            {
                return candidate;
            }
        }
    }

    private string UniqueName(string baseName)
    {
        var names = (Project.KineticTransitions.IsDefault ? [] : Project.KineticTransitions)
            .Select(static transition => transition.Name)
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
