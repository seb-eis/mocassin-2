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
/// Production adapter over the Packages workspace service and template exchange.
/// </summary>
internal sealed class ParameterizationWorkspaceSource : IParameterizationWorkspaceSource
{
    private readonly ParameterizationWorkspaceService service;
    private readonly ParameterizationTemplateExchange exchange;

    /// <summary>
    /// Initializes the adapter.
    /// </summary>
    /// <param name="service">The workspace service.</param>
    /// <param name="exchange">The project-fragment exchange.</param>
    public ParameterizationWorkspaceSource(
        ParameterizationWorkspaceService service,
        ParameterizationTemplateExchange exchange)
    {
        this.service = service ?? throw new ArgumentNullException(nameof(service));
        this.exchange = exchange ?? throw new ArgumentNullException(nameof(exchange));
    }

    /// <inheritdoc />
    public long MaxDocumentBytes => service.MaxDocumentBytes;

    /// <inheritdoc />
    public ParameterizationWorkspaceCompilation Compile(Project project, CancellationToken cancellationToken = default) =>
        service.Compile(project, cancellationToken);

    /// <inheritdoc />
    public ParameterizationWorkspaceCreationResult CreateTemplate(
        Project project,
        ParameterizationTemplateOptions options,
        CancellationToken cancellationToken = default) =>
        service.CreateTemplate(project, options, cancellationToken);

    /// <inheritdoc />
    public ParameterizationSummary DescribeSummary(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        CancellationToken cancellationToken = default) =>
        service.DescribeSummary(project, compilation, template, cancellationToken);

    /// <inheritdoc />
    public ImmutableArray<Diagnostic> ValidateTemplate(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        ParameterizationOptions? options = null,
        CancellationToken cancellationToken = default) =>
        service.ValidateTemplate(project, compilation, template, options, cancellationToken);

    /// <inheritdoc />
    public ParameterizationWorkspaceReport Inspect(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        ImmutableArray<Diagnostic> retainedRebaseDiagnostics = default,
        CancellationToken cancellationToken = default) =>
        service.Inspect(project, compilation, template, retainedRebaseDiagnostics, cancellationToken);

    /// <inheritdoc />
    public ImmutableArray<ParameterizationPairSetCatalogEntry> DescribePairSets(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template) =>
        service.DescribePairSets(project, compilation, template);

    /// <inheritdoc />
    public ParameterizationPairSetSlots GetPairSetSlots(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        ParameterizationValueKind kind,
        string energyId) =>
        service.GetPairSetSlots(project, compilation, template, kind, energyId);

    /// <inheritdoc />
    public ImmutableArray<ParameterizationGroupSetCatalogEntry> DescribeGroupSets(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template) =>
        service.DescribeGroupSets(project, compilation, template);

    /// <inheritdoc />
    public ParameterizationGroupSlotPage GetGroupSetSlots(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        string clusterEnergyId,
        int offset,
        int count) =>
        service.GetGroupSetSlots(project, compilation, template, clusterEnergyId, offset, count);

    /// <inheritdoc />
    public ImmutableArray<ParameterizationRuleSetCatalogEntry> DescribeRuleSets(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template) =>
        service.DescribeRuleSets(project, compilation, template);

    /// <inheritdoc />
    public ParameterizationRuleSlotPage GetRuleSetSlots(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        TransitionKind transitionKind,
        Guid transitionId,
        int offset,
        int count) =>
        service.GetRuleSetSlots(project, compilation, template, transitionKind, transitionId, offset, count);

    /// <inheritdoc />
    public ParameterizationDiff Diff(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        CancellationToken cancellationToken = default) =>
        service.Diff(project, compilation, template, cancellationToken);

    /// <inheritdoc />
    public ParameterizationRebaseResult Rebase(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        ParameterizationRebaseOptions rebaseOptions,
        CancellationToken cancellationToken = default) =>
        service.Rebase(project, compilation, template, rebaseOptions, cancellationToken);

    /// <inheritdoc />
    public long MeasureDocumentBytes(Project project) => service.MeasureDocumentBytes(project);

    /// <inheritdoc />
    public ImmutableArray<Diagnostic> ValidateDocumentSize(
        Project candidate,
        ParameterizationId? templateId = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return service.ValidateDocumentSize(candidate, templateId);
    }

    /// <inheritdoc />
    public ParameterizationTemplateEditResult FillUnsetDefaults(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        CancellationToken cancellationToken = default) =>
        service.FillUnsetDefaults(project, compilation, template, cancellationToken);

    /// <inheritdoc />
    public ParameterizationTextResult Export(Project source, ImmutableArray<ParameterizationId> selectedIds) =>
        exchange.Export(source, selectedIds);

    /// <inheritdoc />
    public ParameterizationFragmentImportResult Import(string text, Project current) =>
        exchange.Import(text, current);
}
