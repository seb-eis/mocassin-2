// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Mocassin.Compilation.Compiler;
using Mocassin.Compilation.Energy;
using Mocassin.Compilation.Structure;
using Mocassin.Compilation.Transitions;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Editing;
using Mocassin.Core.Geometry;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Structure;
using Mocassin.Core.Model.Transitions;
using Mocassin.Core.Project;
using Mocassin.Core.Units;
using Mocassin.Packages.Projects;
using Mocassin.Packages.Projects.Validation;

namespace Mocassin.Packages.Parameterization;

/// <summary>
/// The compiled-model, read-model, validation, rebase, and document-size seam for the parameterization workspace.
/// </summary>
/// <remarks>
/// The service compiles a model-only project snapshot, returns opaque compiled handles to the app, and projects all
/// compiled catalog/slot data and diagnostics needed by the workspace. It never mutates the project.
/// </remarks>
public sealed class ParameterizationWorkspaceService
{
    private readonly ProjectStoreOptions options;
    private readonly ParameterizationService parameterization = new();

    /// <summary>
    /// Initializes the workspace service with the effective store options/cap.
    /// </summary>
    /// <param name="options">The effective store options; <see langword="null"/> uses a fresh default instance.</param>
    public ParameterizationWorkspaceService(ProjectStoreOptions? options = null)
    {
        this.options = options ?? new ProjectStoreOptions();
        if (this.options.MaxDocumentBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxDocumentBytes must be positive.");
        }
    }

    /// <summary>
    /// Gets the effective document-size cap in bytes.
    /// </summary>
    public long MaxDocumentBytes => options.MaxDocumentBytes;

    /// <summary>
    /// Validates and compiles the model-only snapshot of one project.
    /// </summary>
    /// <param name="project">The project snapshot.</param>
    /// <param name="cancellationToken">Cancels compilation.</param>
    /// <returns>The opaque compilation handle and diagnostics.</returns>
    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "The approved workspace seam is an injectable instance service.")]
    public ParameterizationWorkspaceCompilation Compile(Project project, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        cancellationToken.ThrowIfCancellationRequested();
        var snapshot = project with
        {
            Parameterizations = [],
            JobTemplates = [],
            BuildTemplates = [],
        };
        var validation = ProjectValidationService.Validate(snapshot);
        if (validation.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
        {
            return ParameterizationWorkspaceCompilation.Failed(validation);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var result = new ModelCompiler().Compile(snapshot, cancellationToken: cancellationToken);
        if (!result.IsSuccess || result.Model is null)
        {
            return ParameterizationWorkspaceCompilation.Failed(result.Diagnostics);
        }

        var diagnostics = new DiagnosticBag(result.Diagnostics);
        diagnostics.AddRange(validation.Where(static diagnostic => diagnostic.Severity != DiagnosticSeverity.Error));
        return new ParameterizationWorkspaceCompilation(
            result.Report.ModelSignature,
            ProjectHasher.Compute(project),
            diagnostics.Sorted)
        {
            Model = result.Model,
        };
    }

    /// <summary>
    /// Creates a header-only template for the model-only snapshot.
    /// </summary>
    /// <param name="project">The project snapshot.</param>
    /// <param name="templateOptions">The name and optional identity/timestamp.</param>
    /// <param name="cancellationToken">Cancels compilation.</param>
    /// <returns>The created template, compilation handle, and diagnostics.</returns>
    public ParameterizationWorkspaceCreationResult CreateTemplate(
        Project project,
        ParameterizationTemplateOptions templateOptions,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(templateOptions);
        var compilation = Compile(project, cancellationToken);
        if (!compilation.IsSuccess || compilation.Model is null)
        {
            return new ParameterizationWorkspaceCreationResult(null, compilation, compilation.Diagnostics);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var created = new ParameterizationFactory().Create(project, compilation.Model, templateOptions);
        var diagnostics = new DiagnosticBag(created.Diagnostics);
        diagnostics.AddRange(compilation.Diagnostics.Where(static diagnostic =>
            diagnostic.Severity != DiagnosticSeverity.Error));
        return new ParameterizationWorkspaceCreationResult(created.Template, compilation, diagnostics.Sorted);
    }

    /// <summary>
    /// Describes one template against a compiled handle.
    /// </summary>
    /// <param name="project">The project snapshot.</param>
    /// <param name="compilation">The successful compiled handle.</param>
    /// <param name="template">The template to describe.</param>
    /// <param name="cancellationToken">Cancels the summary walk.</param>
    /// <returns>The summary.</returns>
    /// <exception cref="InvalidOperationException">The compilation handle has no compiled model.</exception>
    public ParameterizationSummary DescribeSummary(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(compilation);
        ArgumentNullException.ThrowIfNull(template);
        var model = RequireModel(compilation);
        return parameterization.Describe(project, model, template, cancellationToken);
    }

    /// <summary>
    /// Validates one template against a compiled handle.
    /// </summary>
    /// <param name="project">The project snapshot.</param>
    /// <param name="compilation">The compiled handle.</param>
    /// <param name="template">The template to validate.</param>
    /// <param name="options">The validation options, or <see langword="null"/> for defaults.</param>
    /// <param name="cancellationToken">Cancels validation.</param>
    /// <returns>The merged diagnostics.</returns>
    public ImmutableArray<Diagnostic> ValidateTemplate(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        ParameterizationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(compilation);
        ArgumentNullException.ThrowIfNull(template);
        var structural = ProjectValidator.ValidateTemplate(template);
        if (compilation.Model is null)
        {
            return MergeDiagnostics(
                structural,
                ProjectLevelTemplateDiagnostics(project, template));
        }

        var compiled = parameterization.Validate(project, compilation.Model, template, options, cancellationToken);
        return MergeDiagnostics(
            structural,
            ProjectLevelTemplateDiagnostics(project, template),
            compiled);
    }

    /// <summary>
    /// Builds the completeness/quality report for one template.
    /// </summary>
    /// <param name="project">The project snapshot.</param>
    /// <param name="compilation">The compiled handle, successful or failed.</param>
    /// <param name="template">The template to inspect.</param>
    /// <param name="retainedRebaseDiagnostics">The workspace's retained rebase diagnostics, if any.</param>
    /// <param name="cancellationToken">Cancels validation/report work.</param>
    /// <returns>The quality report.</returns>
    public ParameterizationWorkspaceReport Inspect(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        ImmutableArray<Diagnostic> retainedRebaseDiagnostics = default,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(compilation);
        ArgumentNullException.ThrowIfNull(template);
        var diagnostics = new List<Diagnostic>();
        diagnostics.AddRange(ProjectValidator.ValidateTemplate(template));
        diagnostics.AddRange(ProjectLevelTemplateDiagnostics(project, template));
        if (compilation.Model is not null)
        {
            diagnostics.AddRange(parameterization.Validate(project, compilation.Model, template, null, cancellationToken));
        }

        if (!retainedRebaseDiagnostics.IsDefaultOrEmpty)
        {
            diagnostics.AddRange(retainedRebaseDiagnostics.Where(diagnostic =>
                diagnostic.Path is null ||
                (string.Equals(diagnostic.Path.Domain, "parameterization", StringComparison.Ordinal) &&
                 (diagnostic.Path.ObjectId == template.Id.Value || diagnostic.Path.ObjectId == Guid.Empty))));
        }

        var merged = MergeDiagnostics([.. diagnostics]);
        var zeroPair = 0;
        var zeroGroup = 0;
        var zeroSite = 0;
        foreach (var set in template.StablePairSets.Concat(template.UnstablePairSets))
        {
            if (set?.Entries is not { IsDefaultOrEmpty: false } entries)
            {
                continue;
            }

            zeroPair += entries.Count(static entry => entry is not null && entry.Energy.Value == 0.0);
        }

        foreach (var set in template.GroupSets)
        {
            if (set?.Entries is not { IsDefaultOrEmpty: false } entries)
            {
                continue;
            }

            zeroGroup += entries.Count(static entry => entry is not null && entry.Energy.Value == 0.0);
        }

        foreach (var entry in template.SiteEnergies)
        {
            if (entry is not null && entry.Energy.Value == 0.0)
            {
                zeroSite++;
            }
        }

        var chiralConflicts = CountChiralConflicts(template);
        if (compilation.Model is null)
        {
            return new ParameterizationWorkspaceReport(
                null,
                merged,
                zeroPair,
                zeroGroup,
                zeroSite,
                CountChiralTables(template),
                chiralConflicts,
                EmptyFrequencyDistribution());
        }

        var summary = parameterization.Describe(project, compilation.Model, template, cancellationToken);
        return new ParameterizationWorkspaceReport(
            summary,
            merged,
            zeroPair,
            zeroGroup,
            zeroSite,
            summary.ChiralPairTableCount,
            chiralConflicts,
            BuildFrequencyDistribution(compilation.Model, template));
    }

    /// <summary>
    /// Lists the compiled pair-set catalog entries for one template.
    /// </summary>
    /// <param name="project">The project snapshot.</param>
    /// <param name="compilation">The successful compiled handle.</param>
    /// <param name="template">The template.</param>
    /// <returns>The catalog entries.</returns>
    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "The approved workspace seam is an injectable instance service.")]
    public ImmutableArray<ParameterizationPairSetCatalogEntry> DescribePairSets(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(template);
        var model = RequireModel(compilation);
        var descriptors = CompiledModelContract.DescribePairTables(model);
        var entries = ImmutableArray.CreateBuilder<ParameterizationPairSetCatalogEntry>(descriptors.Length);
        foreach (var descriptor in descriptors)
        {
            var kind = descriptor.Stability == SiteStability.Stable
                ? ParameterizationValueKind.StablePair
                : ParameterizationValueKind.UnstablePair;
            var set = FindPairSet(template, kind, descriptor.EnergyId);
            var explicitCount = 0;
            var nonZeroCount = 0;
            if (set?.Entries is { IsDefaultOrEmpty: false } setEntries)
            {
                foreach (var entry in setEntries)
                {
                    if (entry is null || !IsAllowedPairEntry(model, descriptor, entry))
                    {
                        continue;
                    }

                    explicitCount++;
                    if (entry.Energy.Value != 0.0)
                    {
                        nonZeroCount++;
                    }
                }
            }

            var partners = descriptor.IsChiral
                ? model.Energy.PairGeometries
                    .Where(geometry => geometry.PairTableIndex == descriptor.TableIndex &&
                        !string.Equals(geometry.GeometryId, descriptor.GeometryId, StringComparison.Ordinal))
                    .Select(static geometry => new ParameterizationPairChiralPartner(
                        geometry.CenterSiteId,
                        geometry.PartnerSiteId,
                        geometry.DistanceBucketFm))
                    .Distinct()
                    .ToImmutableArray()
                : [];
            entries.Add(new ParameterizationPairSetCatalogEntry(
                kind,
                descriptor.EnergyId,
                descriptor.CenterSiteId,
                descriptor.PartnerSiteId,
                descriptor.DistanceBucketFm,
                descriptor.IsChiral,
                partners,
                descriptor.RequiredSlotCount,
                explicitCount,
                nonZeroCount,
                explicitCount < descriptor.RequiredSlotCount));
        }

        return entries.ToImmutable();
    }

    /// <summary>
    /// Lists the compiled group-set catalog entries for one template.
    /// </summary>
    /// <param name="project">The project snapshot.</param>
    /// <param name="compilation">The successful compiled handle.</param>
    /// <param name="template">The template.</param>
    /// <returns>The catalog entries.</returns>
    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "The approved workspace seam is an injectable instance service.")]
    public ImmutableArray<ParameterizationGroupSetCatalogEntry> DescribeGroupSets(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(template);
        var model = RequireModel(compilation);
        var entries = ImmutableArray.CreateBuilder<ParameterizationGroupSetCatalogEntry>(model.Energy.ClusterTables.Length);
        foreach (var table in model.Energy.ClusterTables)
        {
            var centerSiteId = model.Structure.Sites[table.CenterSiteIndex].Id;
            var set = template.GroupSets.FirstOrDefault(candidate =>
                candidate is not null &&
                string.Equals(candidate.ClusterEnergyId, table.ClusterEnergyId, StringComparison.Ordinal) &&
                candidate.ClusterId == table.ClusterId &&
                candidate.CenterSiteId == centerSiteId);
            var occupationKeys = BuildOccupationKeys(model, table);
            var explicitCount = 0;
            var nonZeroCount = 0;
            if (set?.Entries is { IsDefaultOrEmpty: false } setEntries)
            {
                foreach (var entry in setEntries)
                {
                    if (entry is null)
                    {
                        continue;
                    }

                    var occupation = entry.OccupationParticleIds.IsDefault
                        ? ImmutableArray<ParticleId>.Empty
                        : entry.OccupationParticleIds;
                    if (!occupationKeys.Contains(OccupationKey(occupation)))
                    {
                        continue;
                    }

                    explicitCount++;
                    if (entry.Energy.Value != 0.0)
                    {
                        nonZeroCount++;
                    }
                }
            }

            entries.Add(new ParameterizationGroupSetCatalogEntry(
                table.ClusterEnergyId,
                table.ClusterId,
                centerSiteId,
                table.OccupationCount,
                explicitCount,
                nonZeroCount,
                explicitCount < table.OccupationCount));
        }

        return entries.ToImmutable();
    }

    /// <summary>
    /// Lists the compiled kinetic rule-set catalog entries for one template.
    /// </summary>
    /// <param name="project">The project snapshot.</param>
    /// <param name="compilation">The successful compiled handle.</param>
    /// <param name="template">The template.</param>
    /// <returns>The catalog entries.</returns>
    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "The approved workspace seam is an injectable instance service.")]
    public ImmutableArray<ParameterizationRuleSetCatalogEntry> DescribeRuleSets(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(template);
        var model = RequireModel(compilation);
        var entries = ImmutableArray.CreateBuilder<ParameterizationRuleSetCatalogEntry>();
        foreach (var collection in model.Transitions.Collections)
        {
            if (collection.Transition.Kind != TransitionKind.Kinetic)
            {
                continue;
            }

            var set = template.TransitionRuleSets.FirstOrDefault(candidate =>
                candidate is not null &&
                candidate.TransitionKind == TransitionKind.Kinetic &&
                candidate.TransitionId == collection.Transition.Id);
            var ruleById = new Dictionary<string, RuleFrequencyEntry>(StringComparer.Ordinal);
            if (set?.Rules is { IsDefaultOrEmpty: false } rules)
            {
                foreach (var rule in rules)
                {
                    if (rule is not null && rule.RuleGeometryId is not null && !ruleById.ContainsKey(rule.RuleGeometryId))
                    {
                        ruleById[rule.RuleGeometryId] = rule;
                    }
                }
            }

            var explicitCount = 0;
            var nonDefaultCount = 0;
            foreach (var ruleIndex in collection.RuleIndices)
            {
                var rule = model.Transitions.Rules[ruleIndex];
                if (!ruleById.TryGetValue(rule.RuleGeometryId, out var entry))
                {
                    continue;
                }

                explicitCount++;
                if (entry.Frequency.Value != rule.FrequencyHz)
                {
                    nonDefaultCount++;
                }
            }

            var ruleCount = collection.RuleIndices.IsDefault ? 0 : collection.RuleIndices.Length;
            entries.Add(new ParameterizationRuleSetCatalogEntry(
                TransitionKind.Kinetic,
                collection.Transition.Id,
                ruleCount,
                explicitCount,
                nonDefaultCount,
                explicitCount < ruleCount));
        }

        return entries.ToImmutable();
    }

    /// <summary>
    /// Gets the particle axes and canonical required slots of one pair set.
    /// </summary>
    /// <param name="project">The project snapshot.</param>
    /// <param name="compilation">The successful compiled handle.</param>
    /// <param name="template">The template.</param>
    /// <param name="kind">The pair kind.</param>
    /// <param name="energyId">The pair energy identity.</param>
    /// <returns>The pair set slots.</returns>
    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "The approved workspace seam is an injectable instance service.")]
    public ParameterizationPairSetSlots GetPairSetSlots(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        ParameterizationValueKind kind,
        string energyId)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(energyId);
        var model = RequireModel(compilation);
        var descriptors = CompiledModelContract.DescribePairTables(model);
        var descriptor = descriptors.FirstOrDefault(candidate =>
            string.Equals(candidate.EnergyId, energyId, StringComparison.Ordinal) &&
            (candidate.Stability == SiteStability.Stable) == (kind == ParameterizationValueKind.StablePair));
        if (descriptor is null)
        {
            return new ParameterizationPairSetSlots([], [], []);
        }

        var particles = model.Particles.Particles;
        var centerParticles = EnumerateMaskParticles(descriptor.CenterMask, particles);
        var partnerParticles = EnumerateMaskParticles(descriptor.PartnerMask, particles);
        var set = FindPairSet(template, kind, energyId);
        var slots = ImmutableArray.CreateBuilder<ParameterizationPairSlot>();
        foreach (var (centerIndex, partnerIndex) in EnumeratePairSlots(descriptor, model.Particles.Count))
        {
            var centerId = particles[centerIndex].Id;
            var partnerId = particles[partnerIndex].Id;
            if (descriptor.IsChiral && partnerId.Value.CompareTo(centerId.Value) < 0)
            {
                (centerId, partnerId) = (partnerId, centerId);
            }

            var entry = FindPairEntry(set, centerId, partnerId, descriptor.IsChiral);
            slots.Add(new ParameterizationPairSlot(
                centerId,
                partnerId,
                true,
                entry?.Energy.Value,
                entry is not null));
        }

        return new ParameterizationPairSetSlots(centerParticles, partnerParticles, slots.ToImmutable());
    }

    /// <summary>
    /// Gets one page of canonical group occupations.
    /// </summary>
    /// <param name="project">The project snapshot.</param>
    /// <param name="compilation">The successful compiled handle.</param>
    /// <param name="template">The template.</param>
    /// <param name="clusterEnergyId">The cluster energy identity.</param>
    /// <param name="offset">The zero-based offset.</param>
    /// <param name="count">The maximum number of rows.</param>
    /// <returns>The page of slots.</returns>
    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "The approved workspace seam is an injectable instance service.")]
    public ParameterizationGroupSlotPage GetGroupSetSlots(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        string clusterEnergyId,
        int offset,
        int count)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(clusterEnergyId);
        var model = RequireModel(compilation);
        var table = model.Energy.ClusterTables.FirstOrDefault(candidate =>
            string.Equals(candidate.ClusterEnergyId, clusterEnergyId, StringComparison.Ordinal));
        if (table is null)
        {
            return new ParameterizationGroupSlotPage(0, 0, []);
        }

        var centerSiteId = model.Structure.Sites[table.CenterSiteIndex].Id;
        var set = template.GroupSets.FirstOrDefault(candidate =>
            candidate is not null &&
            string.Equals(candidate.ClusterEnergyId, clusterEnergyId, StringComparison.Ordinal) &&
            candidate.ClusterId == table.ClusterId &&
            candidate.CenterSiteId == centerSiteId);
        offset = Math.Clamp(offset, 0, table.OccupationCount);
        count = Math.Max(0, Math.Min(count, table.OccupationCount - offset));
        var particles = model.Particles.Particles;
        var slots = ImmutableArray.CreateBuilder<ParameterizationGroupSlot>(count);
        for (var index = offset; index < offset + count; index++)
        {
            var occupation = table.Occupations[index];
            var ids = occupation.CanonicalTuple
                .Select(particleIndex => particles[particleIndex].Id)
                .ToImmutableArray();
            var entry = FindGroupEntry(set, ids);
            slots.Add(new ParameterizationGroupSlot(
                ids,
                occupation.Expansions.IsDefault ? 0 : occupation.Expansions.Length,
                entry?.Energy.Value,
                entry is not null));
        }

        return new ParameterizationGroupSlotPage(offset, table.OccupationCount, slots.ToImmutable());
    }

    /// <summary>
    /// Gets one page of transition rule rows.
    /// </summary>
    /// <param name="project">The project snapshot.</param>
    /// <param name="compilation">The successful compiled handle.</param>
    /// <param name="template">The template.</param>
    /// <param name="transitionKind">The transition kind.</param>
    /// <param name="transitionId">The transition identifier.</param>
    /// <param name="offset">The zero-based offset.</param>
    /// <param name="count">The maximum number of rows.</param>
    /// <returns>The page of rule slots.</returns>
    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "The approved workspace seam is an injectable instance service.")]
    public ParameterizationRuleSlotPage GetRuleSetSlots(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        TransitionKind transitionKind,
        Guid transitionId,
        int offset,
        int count)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(template);
        var model = RequireModel(compilation);
        var collection = model.Transitions.Collections.FirstOrDefault(candidate =>
            candidate.Transition.Kind == transitionKind && candidate.Transition.Id == transitionId);
        if (collection is null || collection.RuleIndices.IsDefault)
        {
            return new ParameterizationRuleSlotPage(0, 0, []);
        }

        var set = template.TransitionRuleSets.FirstOrDefault(candidate =>
            candidate is not null &&
            candidate.TransitionKind == transitionKind &&
            candidate.TransitionId == transitionId);
        var ruleEntries = new Dictionary<string, RuleFrequencyEntry>(StringComparer.Ordinal);
        if (set?.Rules is { IsDefaultOrEmpty: false } rules)
        {
            foreach (var rule in rules)
            {
                if (rule is not null && rule.RuleGeometryId is not null && !ruleEntries.ContainsKey(rule.RuleGeometryId))
                {
                    ruleEntries[rule.RuleGeometryId] = rule;
                }
            }
        }

        var total = collection.RuleIndices.Length;
        offset = Math.Clamp(offset, 0, total);
        count = Math.Max(0, Math.Min(count, total - offset));
        var particles = model.Particles.Particles;
        var slots = ImmutableArray.CreateBuilder<ParameterizationRuleSlot>(count);
        for (var index = offset; index < offset + count; index++)
        {
            var rule = model.Transitions.Rules[collection.RuleIndices[index]];
            var nodeCount = rule.Movement.IsDefault ? 0 : rule.Movement.Length;
            var nodes = ImmutableArray.CreateBuilder<ParameterizationRuleNode>(nodeCount);
            for (var node = 0; node < nodeCount; node++)
            {
                var state0 = (int)((rule.State0 >> (6 * node)) & 63);
                var state1 = (int)((rule.State1 >> (6 * node)) & 63);
                var state2 = (int)((rule.State2 >> (6 * node)) & 63);
                nodes.Add(new ParameterizationRuleNode(
                    particles[state0].Id,
                    particles[state1].Id,
                    particles[state2].Id));
            }

            ruleEntries.TryGetValue(rule.RuleGeometryId, out var entry);
            var effective = entry?.Frequency.Value ?? rule.FrequencyHz;
            slots.Add(new ParameterizationRuleSlot(
                rule.RuleGeometryId,
                rule.DirectionIndex,
                Math.Max(0, (rule.DirectionIndices.IsDefault ? 0 : rule.DirectionIndices.Length) - 1),
                rule.IsInverse,
                nodes.ToImmutable(),
                rule.FrequencyHz,
                effective,
                entry?.Frequency.Value,
                entry is not null,
                entry is not null && entry.Frequency.Value != rule.FrequencyHz,
                ComputeRuleCopyKey(model.Transitions, rule)));
        }

        return new ParameterizationRuleSlotPage(offset, total, slots.ToImmutable());
    }

    /// <summary>
    /// Compares a template with the current compiled handle.
    /// </summary>
    /// <param name="project">The project snapshot.</param>
    /// <param name="compilation">The successful compiled handle.</param>
    /// <param name="template">The template.</param>
    /// <param name="cancellationToken">Cancels the diff.</param>
    /// <returns>The diff.</returns>
    public ParameterizationDiff Diff(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(template);
        return parameterization.Diff(project, RequireModel(compilation), template, cancellationToken);
    }

    /// <summary>
    /// Rebuilds a template against the current compiled handle.
    /// </summary>
    /// <param name="project">The project snapshot.</param>
    /// <param name="compilation">The successful compiled handle.</param>
    /// <param name="template">The template.</param>
    /// <param name="rebaseOptions">The rebase strategy and selection.</param>
    /// <param name="cancellationToken">Cancels the rebase.</param>
    /// <returns>The rebased template, report, and diagnostics.</returns>
    public ParameterizationRebaseResult Rebase(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        ParameterizationRebaseOptions rebaseOptions,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(rebaseOptions);
        return parameterization.Rebase(project, RequireModel(compilation), template, rebaseOptions, cancellationToken);
    }

    /// <summary>
    /// Measures the serialized save bytes of one project snapshot.
    /// </summary>
    /// <param name="project">The project snapshot.</param>
    /// <returns>The serialized byte length.</returns>
    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "The approved workspace seam is an injectable instance service.")]
    public long MeasureDocumentBytes(Project project)
    {
        ArgumentNullException.ThrowIfNull(project);
        return ProjectJson.SerializeToUtf8Bytes(project, indented: true).Length;
    }

    /// <summary>
    /// Checks a candidate project against the effective document-size cap.
    /// </summary>
    /// <param name="candidate">The candidate project.</param>
    /// <param name="templateId">The template id for the diagnostic path, or <see langword="null"/> for a multi-template path.</param>
    /// <returns>An empty array when within the cap; otherwise one <c>PRM013</c> diagnostic.</returns>
    public ImmutableArray<Diagnostic> ValidateDocumentSize(
        Project candidate,
        ParameterizationId? templateId = null)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        var bytes = ProjectJson.SerializeToUtf8Bytes(candidate, indented: true);
        if (bytes.Length <= options.MaxDocumentBytes)
        {
            return [];
        }

        return
        [
            new Diagnostic(
                ParameterizationDiagnosticCodes.LimitExceeded,
                DiagnosticSeverity.Error,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The candidate project document requires {bytes.Length} bytes, which exceeds the configured {options.MaxDocumentBytes} byte limit."),
                new ModelPath("parameterization", templateId?.Value ?? Guid.Empty),
                ParameterizationDiagnosticCodes.HelpFor(ParameterizationDiagnosticCodes.LimitExceeded)),
        ];
    }

    /// <summary>
    /// Fills every unset required pair/group/rule slot with its explicit default value.
    /// </summary>
    /// <param name="project">The project snapshot.</param>
    /// <param name="compilation">The successful compiled handle.</param>
    /// <param name="template">The current template.</param>
    /// <param name="cancellationToken">Cancels the fill.</param>
    /// <returns>The candidate template and diagnostics.</returns>
    public ParameterizationTemplateEditResult FillUnsetDefaults(
        Project project,
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(compilation);
        ArgumentNullException.ThrowIfNull(template);
        if (!compilation.IsSuccess || compilation.Model is null)
        {
            return Failure(template, ProjectDiagnosticCodes.InvalidDocument, "The model is not compiled.");
        }

        var model = compilation.Model;
        if (!string.Equals(template.ModelSignature, model.ModelSignature, StringComparison.Ordinal))
        {
            return Failure(
                template,
                ParameterizationDiagnosticCodes.ModelSignatureMismatch,
                "The template model signature does not match the compiled model.");
        }

        var diagnostics = parameterization.Validate(project, model, template, null, cancellationToken);
        var blocking = diagnostics.Where(static diagnostic =>
            diagnostic.Severity == DiagnosticSeverity.Error ||
            diagnostic.Code is ParameterizationDiagnosticCodes.UnknownReference
                or ParameterizationDiagnosticCodes.InvalidSiteEnergyTarget
                or ParameterizationDiagnosticCodes.MetropolisRuleSetIgnored
                or ParameterizationDiagnosticCodes.ForbiddenParticle).ToImmutableArray();
        if (!blocking.IsEmpty)
        {
            return new ParameterizationTemplateEditResult(template, blocking);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var descriptors = CompiledModelContract.DescribePairTables(model);
        var pairSlots = descriptors.Sum(static descriptor => descriptor.RequiredSlotCount);
        var groupSlots = model.Energy.ClusterTables.Sum(static table => table.OccupationCount);
        var kineticRuleSlots = model.Transitions.Collections
            .Where(static collection => collection.Transition.Kind == TransitionKind.Kinetic)
            .Sum(static collection => collection.RuleIndices.IsDefault ? 0 : collection.RuleIndices.Length);
        var existingSiteEntries = template.SiteEnergies.IsDefault
            ? 0
            : template.SiteEnergies.Count(static entry => entry is not null);
        long explicitTotal = (long)pairSlots + groupSlots + kineticRuleSlots + existingSiteEntries;
        if (explicitTotal > ParameterizationLimits.TotalExplicitValueEntriesPerTemplate ||
            PermanentSetLimitExceeded(descriptors, model))
        {
            return Failure(
                template,
                ParameterizationDiagnosticCodes.LimitExceeded,
                "Filling unset defaults would exceed the parameterization template limits.");
        }

        var headers = ParameterizationFactory.CreateHeaders(
            model,
            descriptors,
            template.Id,
            template.Name,
            template.CreatedUtc);
        var candidate = headers with
        {
            StablePairSets = FillPairSets(headers.StablePairSets, template.StablePairSets, model, descriptors, ParameterizationValueKind.StablePair),
            UnstablePairSets = FillPairSets(headers.UnstablePairSets, template.UnstablePairSets, model, descriptors, ParameterizationValueKind.UnstablePair),
            GroupSets = FillGroupSets(headers.GroupSets, template.GroupSets, model),
            TransitionRuleSets = FillRuleSets(headers.TransitionRuleSets, template.TransitionRuleSets, model),
            SiteEnergies = template.SiteEnergies.Where(static entry => entry is not null).ToImmutableArray(),
        };
        var validation = ProjectValidator.ValidateTemplate(candidate);
        if (validation.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
        {
            return new ParameterizationTemplateEditResult(template, validation);
        }

        return new ParameterizationTemplateEditResult(candidate, validation);
    }

    private static bool PermanentSetLimitExceeded(
        ImmutableArray<PairTableDescriptor> descriptors,
        CompiledModel model) =>
        descriptors.Length > ParameterizationLimits.PairSetsPerTemplate ||
        model.Energy.ClusterTables.Length > ParameterizationLimits.GroupSetsPerTemplate ||
        model.Transitions.Collections.Count(static collection =>
            collection.Transition.Kind == TransitionKind.Kinetic) > ParameterizationLimits.TransitionRuleSetsPerTemplate;

    private static ImmutableArray<PairEnergySet> FillPairSets(
        ImmutableArray<PairEnergySet> headers,
        ImmutableArray<PairEnergySet> existingSets,
        CompiledModel model,
        ImmutableArray<PairTableDescriptor> descriptors,
        ParameterizationValueKind kind)
    {
        var result = ImmutableArray.CreateBuilder<PairEnergySet>(headers.Length);
        foreach (var header in headers)
        {
            var descriptor = descriptors.First(candidate =>
                string.Equals(candidate.EnergyId, header.EnergyId, StringComparison.Ordinal) &&
                (candidate.Stability == SiteStability.Stable) == (kind == ParameterizationValueKind.StablePair));
            var existing = existingSets.FirstOrDefault(set =>
                set is not null && string.Equals(set.EnergyId, header.EnergyId, StringComparison.Ordinal));
            var entries = ImmutableArray.CreateBuilder<PairEnergyEntry>();
            var particles = model.Particles.Particles;
            foreach (var (centerIndex, partnerIndex) in EnumeratePairSlots(descriptor, model.Particles.Count))
            {
                var centerId = particles[centerIndex].Id;
                var partnerId = particles[partnerIndex].Id;
                if (descriptor.IsChiral && partnerId.Value.CompareTo(centerId.Value) < 0)
                {
                    (centerId, partnerId) = (partnerId, centerId);
                }

                var entry = FindPairEntry(existing, centerId, partnerId, descriptor.IsChiral);
                entries.Add(new PairEnergyEntry(centerId, partnerId, new EnergyEv(entry?.Energy.Value ?? 0.0)));
            }

            result.Add(header with { Entries = entries.ToImmutable() });
        }

        return result.ToImmutable();
    }

    private static ImmutableArray<GroupEnergySet> FillGroupSets(
        ImmutableArray<GroupEnergySet> headers,
        ImmutableArray<GroupEnergySet> existingSets,
        CompiledModel model)
    {
        var tablesByEnergy = model.Energy.ClusterTables.ToDictionary(
            static table => table.ClusterEnergyId,
            StringComparer.Ordinal);
        var particles = model.Particles.Particles;
        var result = ImmutableArray.CreateBuilder<GroupEnergySet>(headers.Length);
        foreach (var header in headers)
        {
            if (!tablesByEnergy.TryGetValue(header.ClusterEnergyId, out var table))
            {
                result.Add(header);
                continue;
            }

            var existing = existingSets.FirstOrDefault(set =>
                set is not null && string.Equals(set.ClusterEnergyId, header.ClusterEnergyId, StringComparison.Ordinal));
            var entries = ImmutableArray.CreateBuilder<GroupEnergyEntry>(table.OccupationCount);
            foreach (var occupation in table.Occupations)
            {
                var ids = occupation.CanonicalTuple.Select(index => particles[index].Id).ToImmutableArray();
                var entry = FindGroupEntry(existing, ids);
                entries.Add(new GroupEnergyEntry(ids, new EnergyEv(entry?.Energy.Value ?? 0.0)));
            }

            result.Add(header with { Entries = entries.ToImmutable() });
        }

        return result.ToImmutable();
    }

    private static ImmutableArray<TransitionRuleSet> FillRuleSets(
        ImmutableArray<TransitionRuleSet> headers,
        ImmutableArray<TransitionRuleSet> existingSets,
        CompiledModel model)
    {
        var collections = model.Transitions.Collections
            .Where(static collection => collection.Transition.Kind == TransitionKind.Kinetic)
            .ToDictionary(static collection => (collection.Transition.Kind, collection.Transition.Id));
        var result = ImmutableArray.CreateBuilder<TransitionRuleSet>(headers.Length);
        foreach (var header in headers)
        {
            if (!collections.TryGetValue((header.TransitionKind, header.TransitionId), out var collection))
            {
                result.Add(header);
                continue;
            }

            var existing = existingSets.FirstOrDefault(set =>
                set is not null &&
                set.TransitionKind == header.TransitionKind &&
                set.TransitionId == header.TransitionId);
            var existingByRule = new Dictionary<string, RuleFrequencyEntry>(StringComparer.Ordinal);
            if (existing?.Rules is { IsDefaultOrEmpty: false } rules)
            {
                foreach (var rule in rules)
                {
                    if (rule is not null && rule.RuleGeometryId is not null && !existingByRule.ContainsKey(rule.RuleGeometryId))
                    {
                        existingByRule[rule.RuleGeometryId] = rule;
                    }
                }
            }

            var entries = ImmutableArray.CreateBuilder<RuleFrequencyEntry>();
            foreach (var ruleIndex in collection.RuleIndices)
            {
                var rule = model.Transitions.Rules[ruleIndex];
                var existingRule = existingByRule.GetValueOrDefault(rule.RuleGeometryId);
                entries.Add(new RuleFrequencyEntry(
                    rule.RuleGeometryId,
                    new FrequencyHz(existingRule?.Frequency.Value ?? rule.FrequencyHz)));
            }

            result.Add(header with
            {
                Rules = [.. entries.OrderBy(static entry => entry.RuleGeometryId, StringComparer.Ordinal)],
            });
        }

        return result.ToImmutable();
    }

    private static Diagnostic Error(string code, string message, Guid templateId) =>
        new(
            code,
            DiagnosticSeverity.Error,
            message,
            new ModelPath("parameterization", templateId),
            ParameterizationDiagnosticCodes.HelpFor(code));

    private static ParameterizationTemplateEditResult Failure(
        ParameterizationTemplate template,
        string code,
        string message) =>
        new(template, [Error(code, message, template.Id.Value)]);

    private static ImmutableArray<Diagnostic> ProjectLevelTemplateDiagnostics(
        Project project,
        ParameterizationTemplate template) =>
        [
            .. ProjectValidator.Validate(project)
                .Where(diagnostic => diagnostic.Path is { } path &&
                    string.Equals(path.Domain, "parameterization", StringComparison.Ordinal)),
        ];

    private static ImmutableArray<Diagnostic> MergeDiagnostics(params ImmutableArray<Diagnostic>[] groups)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var bag = new DiagnosticBag();
        foreach (var diagnostic in groups.SelectMany(static group => group.IsDefault ? [] : group))
        {
            if (diagnostic is null)
            {
                continue;
            }

            var key = string.Create(
                CultureInfo.InvariantCulture,
                $"{diagnostic.Code}\u001f{(int)diagnostic.Severity}\u001f{diagnostic.Message}\u001f{diagnostic.Path?.Domain}\u001f{diagnostic.Path?.ObjectId}\u001f{diagnostic.Path?.Property}");
            if (seen.Add(key))
            {
                bag.Add(diagnostic);
            }
        }

        return bag.Sorted;
    }

    private static CompiledModel RequireModel(ParameterizationWorkspaceCompilation compilation)
    {
        ArgumentNullException.ThrowIfNull(compilation);
        return compilation.Model
            ?? throw new InvalidOperationException("The workspace compilation did not produce a compiled model.");
    }

    private static PairEnergySet? FindPairSet(
        ParameterizationTemplate template,
        ParameterizationValueKind kind,
        string energyId)
    {
        var sets = kind == ParameterizationValueKind.StablePair
            ? template.StablePairSets
            : template.UnstablePairSets;
        return sets.IsDefault
            ? null
            : sets.FirstOrDefault(set =>
                set is not null && string.Equals(set.EnergyId, energyId, StringComparison.Ordinal));
    }

    private static PairEnergyEntry? FindPairEntry(
        PairEnergySet? set,
        ParticleId center,
        ParticleId partner,
        bool isChiral)
    {
        if (set?.Entries is not { IsDefaultOrEmpty: false } entries)
        {
            return null;
        }

        foreach (var entry in entries)
        {
            if (entry is null)
            {
                continue;
            }

            if (entry.CenterParticleId == center && entry.PartnerParticleId == partner)
            {
                return entry;
            }

            if (isChiral && entry.CenterParticleId == partner && entry.PartnerParticleId == center)
            {
                return entry;
            }
        }

        return null;
    }

    private static GroupEnergyEntry? FindGroupEntry(GroupEnergySet? set, ImmutableArray<ParticleId> occupation)
    {
        if (set?.Entries is not { IsDefaultOrEmpty: false } entries)
        {
            return null;
        }

        foreach (var entry in entries)
        {
            if (entry is null)
            {
                continue;
            }

            var candidate = entry.OccupationParticleIds.IsDefault
                ? ImmutableArray<ParticleId>.Empty
                : entry.OccupationParticleIds;
            if (candidate.SequenceEqual(occupation))
            {
                return entry;
            }
        }

        return null;
    }

    private static bool IsAllowedPairEntry(CompiledModel model, PairTableDescriptor descriptor, PairEnergyEntry entry)
    {
        if (!model.Particles.TryGetIndex(entry.CenterParticleId, out var center) ||
            !model.Particles.TryGetIndex(entry.PartnerParticleId, out var partner))
        {
            return false;
        }

        var ordered = Contains(descriptor.CenterMask, center) && Contains(descriptor.PartnerMask, partner);
        var mirrored = descriptor.IsChiral &&
                       Contains(descriptor.CenterMask, partner) && Contains(descriptor.PartnerMask, center);
        return ordered || mirrored;
    }

    private static ImmutableArray<ParticleId> EnumerateMaskParticles(
        ulong mask,
        ImmutableArray<CompiledParticle> particles)
    {
        var result = ImmutableArray.CreateBuilder<ParticleId>();
        for (var index = 1; index < particles.Length; index++)
        {
            if (Contains(mask, index))
            {
                result.Add(particles[index].Id);
            }
        }

        return result.ToImmutable();
    }

    private static IEnumerable<(int Center, int Partner)> EnumeratePairSlots(
        PairTableDescriptor descriptor,
        int particleCount)
    {
        if (!descriptor.IsChiral)
        {
            for (var center = 1; center < particleCount; center++)
            {
                if (!Contains(descriptor.CenterMask, center))
                {
                    continue;
                }

                for (var partner = 1; partner < particleCount; partner++)
                {
                    if (Contains(descriptor.PartnerMask, partner))
                    {
                        yield return (center, partner);
                    }
                }
            }

            yield break;
        }

        var seen = new HashSet<(int Center, int Partner)>();
        for (var center = 1; center < particleCount; center++)
        {
            if (!Contains(descriptor.CenterMask, center))
            {
                continue;
            }

            for (var partner = 1; partner < particleCount; partner++)
            {
                if (!Contains(descriptor.PartnerMask, partner))
                {
                    continue;
                }

                var pair = center <= partner ? (center, partner) : (partner, center);
                if (seen.Add(pair))
                {
                    yield return pair;
                }
            }
        }
    }

    private static HashSet<string> BuildOccupationKeys(CompiledModel model, CompiledClusterTable table)
    {
        var particles = model.Particles.Particles;
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var occupation in table.Occupations)
        {
            keys.Add(OccupationKey(occupation.CanonicalTuple.Select(index => particles[index].Id)));
        }

        return keys;
    }

    private static string OccupationKey(IEnumerable<ParticleId> occupation) =>
        string.Join('/', occupation.Select(static id => id.Value.ToString("D", CultureInfo.InvariantCulture)));

    private static int CountChiralConflicts(ParameterizationTemplate template)
    {
        var conflicts = 0;
        foreach (var set in template.StablePairSets.Concat(template.UnstablePairSets))
        {
            if (set is null || !set.IsChiral || set.Entries is not { IsDefaultOrEmpty: false } entries)
            {
                continue;
            }

            var byPair = new Dictionary<(Guid Low, Guid High), HashSet<double>>();
            foreach (var entry in entries)
            {
                if (entry is null)
                {
                    continue;
                }

                var low = entry.CenterParticleId.Value.CompareTo(entry.PartnerParticleId.Value) <= 0
                    ? entry.CenterParticleId.Value
                    : entry.PartnerParticleId.Value;
                var high = low == entry.CenterParticleId.Value
                    ? entry.PartnerParticleId.Value
                    : entry.CenterParticleId.Value;
                if (!byPair.TryGetValue((low, high), out var values))
                {
                    values = [];
                    byPair[(low, high)] = values;
                }

                values.Add(entry.Energy.Value);
            }

            conflicts += byPair.Values.Count(static values => values.Count > 1);
        }

        return conflicts;
    }

    private static int CountChiralTables(ParameterizationTemplate template) =>
        template.StablePairSets.Concat(template.UnstablePairSets)
            .Count(static set => set is not null && set.IsChiral);

    private static ParameterizationFrequencyDistribution EmptyFrequencyDistribution() =>
        new(null, null, null, []);

    private static ParameterizationFrequencyDistribution BuildFrequencyDistribution(
        CompiledModel model,
        ParameterizationTemplate template)
    {
        var templateRules = new Dictionary<(TransitionKind Kind, Guid TransitionId), Dictionary<string, double>>();
        if (!template.TransitionRuleSets.IsDefault)
        {
            foreach (var set in template.TransitionRuleSets)
            {
                if (set is null || set.TransitionKind != TransitionKind.Kinetic || set.Rules.IsDefaultOrEmpty)
                {
                    continue;
                }

                var map = new Dictionary<string, double>(StringComparer.Ordinal);
                foreach (var rule in set.Rules)
                {
                    if (rule is not null && rule.RuleGeometryId is not null)
                    {
                        map[rule.RuleGeometryId] = rule.Frequency.Value;
                    }
                }

                templateRules[(set.TransitionKind, set.TransitionId)] = map;
            }
        }

        var frequencies = new List<double>();
        foreach (var collection in model.Transitions.Collections)
        {
            if (collection.Transition.Kind != TransitionKind.Kinetic || collection.RuleIndices.IsDefault)
            {
                continue;
            }

            templateRules.TryGetValue((collection.Transition.Kind, collection.Transition.Id), out var overrides);
            foreach (var ruleIndex in collection.RuleIndices)
            {
                var rule = model.Transitions.Rules[ruleIndex];
                var effective = overrides is not null && overrides.TryGetValue(rule.RuleGeometryId, out var value)
                    ? value
                    : rule.FrequencyHz;
                frequencies.Add(effective);
            }
        }

        var buckets = BuildHistogramBuckets(frequencies);
        if (frequencies.Count == 0)
        {
            return new ParameterizationFrequencyDistribution(null, null, null, buckets);
        }

        frequencies.Sort();
        var middle = frequencies.Count / 2;
        var median = frequencies.Count % 2 == 1
            ? frequencies[middle]
            : 0.5 * (frequencies[middle - 1] + frequencies[middle]);
        return new ParameterizationFrequencyDistribution(
            frequencies[0],
            median,
            frequencies[^1],
            buckets);
    }

    private static ImmutableArray<ParameterizationFrequencyBucket> BuildHistogramBuckets(IReadOnlyList<double> values)
    {
        var definitions = new List<(string Label, double? Low, double? High)>
        {
            ("< 1e-3", null, 1e-3),
        };
        for (var exponent = -3; exponent <= 17; exponent++)
        {
            var low = Math.Pow(10, exponent);
            var high = Math.Pow(10, exponent + 1);
            definitions.Add((
                string.Create(CultureInfo.InvariantCulture, $"1e{exponent}–1e{exponent + 1}"),
                low,
                high));
        }

        definitions.Add((">= 1e18", 1e18, null));
        var counts = new int[definitions.Count];
        foreach (var value in values)
        {
            for (var index = 0; index < definitions.Count; index++)
            {
                var (_, low, high) = definitions[index];
                if ((low is null || value >= low) && (high is null || value < high))
                {
                    counts[index]++;
                    break;
                }
            }
        }

        return
        [
            .. definitions.Select((definition, index) =>
                new ParameterizationFrequencyBucket(definition.Label, definition.Low, definition.High, counts[index])),
        ];
    }

    private static string ComputeRuleCopyKey(CompiledTransitionModel transitions, CompiledJumpRule rule)
    {
        var direction = transitions.Directions[rule.DirectionIndex];
        var builder = new StringBuilder();
        builder.Append("mocassin/rule-copy-key/v1\u001f");
        builder.Append(rule.IsInverse ? "1" : "0");
        builder.Append('\u001f');
        foreach (var movement in rule.Movement.IsDefault ? [] : rule.Movement)
        {
            AppendPoint(builder, movement);
            builder.Append(';');
        }

        builder.Append('\u001f');
        foreach (var movement in direction.Movement.IsDefault ? [] : direction.Movement)
        {
            AppendPoint(builder, movement);
            builder.Append(';');
        }

        builder.Append('\u001f');
        foreach (var point in direction.Path.IsDefault ? [] : direction.Path)
        {
            builder.Append(string.Create(
                CultureInfo.InvariantCulture,
                $"{point.A},{point.B},{point.C},{point.P};"));
        }

        builder.Append('\u001f');
        builder.Append(string.Create(
            CultureInfo.InvariantCulture,
            $"{(long)rule.State0:x16},{(long)rule.State1:x16},{(long)rule.State2:x16}"));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }

    private static void AppendPoint(StringBuilder builder, Fractional3 point) =>
        builder.Append(string.Create(
            CultureInfo.InvariantCulture,
            $"{point.A:R},{point.B:R},{point.C:R};"));

    private static bool Contains(ulong mask, int particleIndex) =>
        particleIndex > 0 && (mask & (1UL << particleIndex)) != 0;
}
