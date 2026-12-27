// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.App.ViewModels.Editing;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Transitions;
using Mocassin.Core.Project;
using Mocassin.Packages.Parameterization;

namespace Mocassin.App.ViewModels.Editors.Parameterization;

/// <summary>
/// App-local seam over the Packages parameterization workspace service and exchange.
/// </summary>
internal interface IParameterizationWorkspaceSource
{
    /// <summary>Gets the effective document-size cap.</summary>
    public long MaxDocumentBytes { get; }

    /// <summary>Validates and compiles the model-only snapshot.</summary>
    public ParameterizationWorkspaceCompilation Compile(Project project, CancellationToken cancellationToken = default);

    /// <summary>Creates a header-only template for the model-only snapshot.</summary>
    public ParameterizationWorkspaceCreationResult CreateTemplate(
        Project project,
        ParameterizationTemplateOptions options,
        CancellationToken cancellationToken = default);

    /// <summary>Describes one template against the compiled handle.</summary>
    public ParameterizationSummary DescribeSummary(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        CancellationToken cancellationToken = default);

    /// <summary>Validates one template against the compiled handle.</summary>
    public ImmutableArray<Diagnostic> ValidateTemplate(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        ParameterizationOptions? options = null,
        CancellationToken cancellationToken = default);

    /// <summary>Builds the quality report.</summary>
    public ParameterizationWorkspaceReport Inspect(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        ImmutableArray<Diagnostic> retainedRebaseDiagnostics = default,
        CancellationToken cancellationToken = default);

    /// <summary>Lists pair catalog entries.</summary>
    public ImmutableArray<ParameterizationPairSetCatalogEntry> DescribePairSets(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template);

    /// <summary>Gets pair-set slots.</summary>
    public ParameterizationPairSetSlots GetPairSetSlots(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        ParameterizationValueKind kind,
        string energyId);

    /// <summary>Lists group catalog entries.</summary>
    public ImmutableArray<ParameterizationGroupSetCatalogEntry> DescribeGroupSets(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template);

    /// <summary>Gets one page of group slots.</summary>
    public ParameterizationGroupSlotPage GetGroupSetSlots(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        string clusterEnergyId,
        int offset,
        int count);

    /// <summary>Lists rule-set catalog entries.</summary>
    public ImmutableArray<ParameterizationRuleSetCatalogEntry> DescribeRuleSets(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template);

    /// <summary>Gets one page of rule slots.</summary>
    public ParameterizationRuleSlotPage GetRuleSetSlots(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        TransitionKind transitionKind,
        Guid transitionId,
        int offset,
        int count);

    /// <summary>Computes the template diff.</summary>
    public ParameterizationDiff Diff(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        CancellationToken cancellationToken = default);

    /// <summary>Rebases the template.</summary>
    public ParameterizationRebaseResult Rebase(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        ParameterizationRebaseOptions rebaseOptions,
        CancellationToken cancellationToken = default);

    /// <summary>Measures the serialized save bytes of one project snapshot.</summary>
    public long MeasureDocumentBytes(Project project);

    /// <summary>Checks the candidate document size cap.</summary>
    public ImmutableArray<Diagnostic> ValidateDocumentSize(Project candidate, ParameterizationId? templateId = null, CancellationToken cancellationToken = default);

    /// <summary>Fills unset required values with explicit defaults.</summary>
    public ParameterizationTemplateEditResult FillUnsetDefaults(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        CancellationToken cancellationToken = default);

    /// <summary>Exports selected templates as a project fragment.</summary>
    public ParameterizationTextResult Export(Project source, ImmutableArray<ParameterizationId> selectedIds);

    /// <summary>Imports a project fragment.</summary>
    public ParameterizationFragmentImportResult Import(string text, Project current);
}

/// <summary>
/// The narrow mutation/preflight seam the hosted site-energy section uses to reach the workspace editor without
/// depending on its presentation state.
/// </summary>
internal interface IParameterizationMutationHost
{
    /// <summary>Gets a value indicating whether the workspace session may edit.</summary>
    public bool CanEditWorkspace { get; }

    /// <summary>Gets a value indicating whether the project has structural validation errors.</summary>
    public bool HasStructuralProjectErrors { get; }

    /// <summary>Gets the explanation when a mutation is gated.</summary>
    public string WorkspaceGateMessage { get; }

    /// <summary>Determines whether one template is Incompatible.</summary>
    /// <param name="template">The template.</param>
    /// <returns><see langword="true"/> when editing is refused as Incompatible.</returns>
    public bool IsIncompatible(ParameterizationTemplate template);

    /// <summary>Determines whether one template may be edited in the workspace.</summary>
    /// <param name="template">The template, or null.</param>
    /// <returns><see langword="true"/> when value editing is allowed.</returns>
    public bool CanEditTemplate(ParameterizationTemplate? template);

    /// <summary>Determines whether invalid site-energy entries may be repaired for one template.</summary>
    /// <param name="template">The template, or null.</param>
    /// <returns><see langword="true"/> when repair may be attempted.</returns>
    public bool CanRepairTemplate(ParameterizationTemplate? template);

    /// <summary>Determines whether one template may be exported to CSV.</summary>
    /// <param name="template">The template, or null.</param>
    /// <returns><see langword="true"/> when CSV export is allowed.</returns>
    public bool CanExportTemplate(ParameterizationTemplate? template);

    /// <summary>Commits a candidate template with the cached-bound/near-cap size preflight.</summary>
    /// <param name="template">The candidate template.</param>
    /// <param name="description">The user-visible change description.</param>
    /// <param name="upperBoundDelta">A conservative upper bound of serialized byte growth.</param>
    /// <returns>The app-level result.</returns>
    public EditApplyResult CommitTemplate(
        ParameterizationTemplate template,
        string description,
        long upperBoundDelta);

    /// <summary>Commits a repaired candidate template without the ordinary structural-error UI gate.</summary>
    /// <param name="template">The candidate template.</param>
    /// <param name="description">The user-visible change description.</param>
    /// <returns>The app-level result; Core whole-project validation still decides acceptance.</returns>
    public EditApplyResult CommitRepair(ParameterizationTemplate template, string description);

    /// <summary>Commits a candidate template after an exact synchronous size preflight.</summary>
    /// <param name="template">The candidate template.</param>
    /// <param name="description">The user-visible change description.</param>
    /// <returns>The app-level result.</returns>
    public EditApplyResult CommitTemplateExact(ParameterizationTemplate template, string description);

    /// <summary>Commits a candidate template after an off-thread exact size preflight.</summary>
    /// <param name="template">The candidate template.</param>
    /// <param name="description">The user-visible change description.</param>
    /// <param name="exactPreflight">Whether to always run the exact preflight.</param>
    /// <param name="cancellationToken">Cancels the preflight.</param>
    /// <returns>The app-level result.</returns>
    public Task<EditApplyResult> CommitTemplateAsync(
        ParameterizationTemplate template,
        string description,
        bool exactPreflight,
        CancellationToken cancellationToken = default);
}
