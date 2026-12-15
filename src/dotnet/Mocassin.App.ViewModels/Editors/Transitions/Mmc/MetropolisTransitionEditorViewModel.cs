// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.ModelTable;
using Mocassin.App.ViewModels.Editors.Transitions.Preview;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Structure;
using Mocassin.Core.Model.Transitions;
using Mocassin.Packages.Transitions;
using Mocassin.Symmetry.Transitions;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Transitions.Mmc;

/// <summary>
/// The MMC-transition master-detail editor. The table shows the chain, site A, site B, and reverse-link count;
/// the detail owns the two stable-site pickers and the exchange-matrix preview; a same-site exchange is legal with
/// no notice, warning, or error.
/// </summary>
internal sealed class MetropolisTransitionEditorViewModel : ModelEditorViewModel<MetropolisTransition>
{
    /// <summary>
    /// The MMC-transition table's column policy.
    /// </summary>
    public static readonly IReadOnlyList<ModelColumn> Columns =
    [
        new("Name", ModelColumnWidth.Star(1.8d)),
        new("Chain", ModelColumnWidth.Star(1.5d)),
        new("Site A", ModelColumnWidth.Star(1d)),
        new("Site B", ModelColumnWidth.Star(1d)),
        new("Reverse", ModelColumnWidth.Fixed(64d), SortKind: ModelSortKind.Number),
    ];

    private readonly ITransitionPreviewService previewService;
    private readonly TransitionPathValidator pathValidator;
    private readonly TransitionCompilePreviewController compileController;
    private string? lastEditError;

    /// <summary>
    /// Initializes the MMC-transition editor.
    /// </summary>
    /// <param name="session">The project session.</param>
    /// <param name="layout">The shell-owned editor pane layout.</param>
    /// <param name="previewService">The shared transition preview service.</param>
    /// <param name="pathValidator">The symmetry path validator.</param>
    /// <param name="rulePreviewSource">The optional app-internal compiler-preview source.</param>
    public MetropolisTransitionEditorViewModel(
        ProjectSession session,
        IEditorPaneLayout layout,
        ITransitionPreviewService previewService,
        TransitionPathValidator pathValidator,
        ITransitionRulePreviewSource? rulePreviewSource = null)
        : base(session, ModelEditorDomains.MetropolisTransitions, layout)
    {
        this.previewService = previewService ?? throw new ArgumentNullException(nameof(previewService));
        this.pathValidator = pathValidator ?? throw new ArgumentNullException(nameof(pathValidator));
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
    protected override IReadOnlyCollection<string> Domains => [ModelEditorDomains.MetropolisTransition];

    /// <inheritdoc />
    protected override ImmutableArray<MetropolisTransition> GetModels(ProjectModel project) =>
        project.MetropolisTransitions.IsDefault ? [] : project.MetropolisTransitions;

    /// <inheritdoc />
    protected override Guid GetId(MetropolisTransition model) => model.Id.Value;

    /// <inheritdoc />
    protected override ModelTableRow ToRow(MetropolisTransition model)
    {
        var severity = SeverityFor(model.Id.Value);
        var chain = Project.Find(model.ChainId);
        var siteA = Project.Find(model.SiteAId);
        var siteB = Project.Find(model.SiteBId);
        var reverseCount = (Project.MetropolisTransitions.IsDefault ? [] : Project.MetropolisTransitions)
            .Count(candidate => candidate.ReverseTransitionId == model.Id);
        return new ModelTableRow(
            model.Id.Value,
            [
                ModelTableCell.OfText(model.Name),
                ModelTableCell.OfText(chain is null ? "—" : chain.Name),
                ModelTableCell.OfText(siteA is null ? "—" : siteA.Name),
                ModelTableCell.OfText(siteB is null ? "—" : siteB.Name),
                ModelTableCell.OfNumber(reverseCount),
            ],
            severity,
            severity.ToString());
    }

    /// <inheritdoc />
    protected override ModelDetailViewModel? CreateDetailFor(MetropolisTransition model) =>
        new MetropolisTransitionDetailViewModel(model, Project, previewService, pathValidator, compileController);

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
        var chain = chains.FirstOrDefault(MetropolisTransitionRules.IsMetropolisCompatible);
        if (chain is null)
        {
            LastEditError = "Add a Metropolis-compatible transition chain first.";
            return;
        }

        var sites = (Project.Structure.Sites.IsDefault ? [] : Project.Structure.Sites)
            .Where(static site => site.Stability == SiteStability.Stable)
            .ToArray();
        if (sites.Length == 0)
        {
            LastEditError = "Add at least one stable reference site first.";
            return;
        }

        var siteA = sites[0].Id;
        var siteB = sites.Length > 1 ? sites[1].Id : siteA;
        AddTransition(new MetropolisTransition(
            MetropolisTransitionId.New(),
            NextName(),
            chain.Id,
            siteA,
            siteB,
            null));
    }

    /// <inheritdoc />
    protected override void DuplicateCore(Guid objectId)
    {
        LastEditError = null;
        var source = Project.Find(MetropolisTransitionId.Create(objectId));
        if (source is null)
        {
            return;
        }

        AddTransition(source with
        {
            Id = MetropolisTransitionId.New(),
            Name = UniqueName(source.Name + " copy"),
            ReverseTransitionId = null,
        });
    }

    /// <inheritdoc />
    protected override bool RemoveCore(Guid objectId)
    {
        var result = Coordinator.Apply(
            "Remove Metropolis transition",
            (editor, project) => editor.RemoveMetropolisTransition(project, MetropolisTransitionId.Create(objectId)));
        LastEditError = result.Outcome == EditApplyOutcome.Applied ? null : result.Message;
        return result.Outcome == EditApplyOutcome.Applied && result.HasChange;
    }

    /// <inheritdoc />
    protected override IReadOnlyList<string> GetInspectorDetails(ModelTableRow row)
    {
        var transition = Project.Find(MetropolisTransitionId.Create(row.ObjectId));
        if (transition is null)
        {
            return [];
        }

        var chain = Project.Find(transition.ChainId);
        var siteA = Project.Find(transition.SiteAId);
        var siteB = Project.Find(transition.SiteBId);
        return
        [
            $"Chain: {(chain is null ? "—" : $"{chain.Name} ({chain.Pattern})")}",
            $"Site A: {(siteA is null ? "—" : siteA.Name)}",
            $"Site B: {(siteB is null ? "—" : siteB.Name)}",
            transition.SiteAId == transition.SiteBId
                ? "Same-site exchange: legal intra-sublattice exchange."
                : "Two-site exchange.",
            $"Reverse links: {(Project.MetropolisTransitions.IsDefault ? 0 : Project.MetropolisTransitions.Count(candidate => candidate.ReverseTransitionId == transition.Id))}",
        ];
    }

    private void AddTransition(MetropolisTransition transition)
    {
        var result = Coordinator.Apply(
            "Add Metropolis transition",
            (editor, project) => editor.AddMetropolisTransition(project, transition));
        if (result.Outcome != EditApplyOutcome.Applied || !result.HasChange)
        {
            LastEditError = result.Message ?? "The Metropolis transition was refused.";
            return;
        }

        RequestSelection(transition.Id.Value);
    }

    /// <inheritdoc />
    protected override void OnDisposed()
    {
        if (Detail is IDisposable disposable)
        {
            disposable.Dispose();
        }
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
                && string.Equals(path.Domain, ModelEditorDomains.MetropolisTransition, StringComparison.Ordinal))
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
        var names = (Project.MetropolisTransitions.IsDefault ? [] : Project.MetropolisTransitions)
            .Select(static transition => transition.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var index = 1; ; index++)
        {
            var candidate = string.Create(CultureInfo.InvariantCulture, $"Metropolis transition {index}");
            if (!names.Contains(candidate))
            {
                return candidate;
            }
        }
    }

    private string UniqueName(string baseName)
    {
        var names = (Project.MetropolisTransitions.IsDefault ? [] : Project.MetropolisTransitions)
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
