// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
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
    long MaxDocumentBytes { get; }

    /// <summary>Validates and compiles the model-only snapshot.</summary>
    ParameterizationWorkspaceCompilation Compile(Project project, CancellationToken cancellationToken = default);

    /// <summary>Creates a header-only template for the model-only snapshot.</summary>
    ParameterizationWorkspaceCreationResult CreateTemplate(
        Project project,
        ParameterizationTemplateOptions options,
        CancellationToken cancellationToken = default);

    /// <summary>Describes one template against the compiled handle.</summary>
    ParameterizationSummary DescribeSummary(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        CancellationToken cancellationToken = default);

    /// <summary>Validates one template against the compiled handle.</summary>
    ImmutableArray<Diagnostic> ValidateTemplate(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        ParameterizationOptions? options = null,
        CancellationToken cancellationToken = default);

    /// <summary>Builds the quality report.</summary>
    ParameterizationWorkspaceReport Inspect(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        ImmutableArray<Diagnostic> retainedRebaseDiagnostics = default,
        CancellationToken cancellationToken = default);

    /// <summary>Lists pair catalog entries.</summary>
    ImmutableArray<ParameterizationPairSetCatalogEntry> DescribePairSets(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template);

    /// <summary>Gets pair-set slots.</summary>
    ParameterizationPairSetSlots GetPairSetSlots(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        ParameterizationValueKind kind,
        string energyId);

    /// <summary>Lists group catalog entries.</summary>
    ImmutableArray<ParameterizationGroupSetCatalogEntry> DescribeGroupSets(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template);

    /// <summary>Gets one page of group slots.</summary>
    ParameterizationGroupSlotPage GetGroupSetSlots(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        string clusterEnergyId,
        int offset,
        int count);

    /// <summary>Lists rule-set catalog entries.</summary>
    ImmutableArray<ParameterizationRuleSetCatalogEntry> DescribeRuleSets(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template);

    /// <summary>Gets one page of rule slots.</summary>
    ParameterizationRuleSlotPage GetRuleSetSlots(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        TransitionKind transitionKind,
        Guid transitionId,
        int offset,
        int count);

    /// <summary>Computes the template diff.</summary>
    ParameterizationDiff Diff(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        CancellationToken cancellationToken = default);

    /// <summary>Rebases the template.</summary>
    ParameterizationRebaseResult Rebase(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        ParameterizationRebaseOptions rebaseOptions,
        CancellationToken cancellationToken = default);

    /// <summary>Measures the serialized save bytes of one project snapshot.</summary>
    long MeasureDocumentBytes(Project project);

    /// <summary>Checks the candidate document size cap.</summary>
    ImmutableArray<Diagnostic> ValidateDocumentSize(Project candidate, ParameterizationId? templateId = null, CancellationToken cancellationToken = default);

    /// <summary>Fills unset required values with explicit defaults.</summary>
    ParameterizationTemplateEditResult FillUnsetDefaults(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        CancellationToken cancellationToken = default);

    /// <summary>Exports selected templates as a project fragment.</summary>
    ParameterizationTextResult Export(Project source, ImmutableArray<ParameterizationId> selectedIds);

    /// <summary>Imports a project fragment.</summary>
    ParameterizationFragmentImportResult Import(string text, Project current);
}
