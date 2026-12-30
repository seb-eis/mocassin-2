// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Mocassin.Compilation.Compiler;
using Mocassin.Compilation.Context;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Geometry;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Structure;
using Mocassin.Core.Model.Transitions;
using Mocassin.Symmetry.SpaceGroups;
using Mocassin.Symmetry.Transitions;
using static Mocassin.Compilation.Transitions.TransitionRuleHelpers;

using Mocassin.Compilation.Diagnostics;

namespace Mocassin.Compilation.Transitions;

/// <summary>
/// Expands transition paths and compiles forward, inverse, and merged jump rules.
/// </summary>
internal sealed partial class TransitionCompilationStage : ICompilationStage
{

    /// <inheritdoc />
    public CompilationStage Stage => CompilationStage.Rules;

    /// <inheritdoc />
    public CompilationStageOutcome Execute(CompilationContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (context.Structure is null || context.Encoder is null || context.Cell is null || context.Setting is null
            || context.Particles is null)
        {
            throw new InvalidOperationException("The rule stage requires the compiled structure and particles.");
        }

        if (context.Cache is not null &&
            context.Cache.TryGet<CompiledTransitionModel>(StageCacheKeys.Rules(context), out var cachedRules) &&
            cachedRules is not null &&
            cachedRules.ParticleCount == context.Particles.Count &&
            cachedRules.PositionCount == context.Structure.PositionCount)
        {
            return new CompilationStageOutcome(context with { Transitions = cachedRules }, []);
        }

        if (!TryBuildWorks(context, out var works, out var workDiagnostics))
        {
            return CompilationFailure.FromSource(
                context,
                CompilationDiagnosticCodes.Precondition,
                "A simulation transition cannot be resolved for compilation.",
                workDiagnostics);
        }

        if (works.Length == 0)
        {
            return new CompilationStageOutcome(
                context with { Transitions = CompiledTransitionModel.Empty },
                []);
        }

        if (!TransitionPathResolver.TryCreate(context.Project.Structure, context.Catalog, out var resolver, out var resolverDiagnostics)
            || resolver is null)
        {
            return CompilationFailure.FromSource(
                context,
                CompilationDiagnosticCodes.PathExpansion,
                "The transition path resolver cannot be built.",
                resolverDiagnostics);
        }

        var warnings = new DiagnosticBag();
        AddUnusedTransitionWarnings(context, works, warnings);
        var pureTranslations = context.Setting!.Operations
            .Where(static operation => operation.Linear == Int3x3.Identity)
            .ToImmutableArray();
        var drafts = new List<DirectionDraft>();
        var workStability = new Dictionary<int, SiteStability[]>();
        foreach (var work in works)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!TryBuildDirections(context, resolver, work, drafts, pureTranslations, out var stability, out var diagnostics))
            {
                return CompilationFailure.FromSource(
                    context,
                    CompilationDiagnosticCodes.PathExpansion,
                    "A transition path cannot be expanded into compiled directions.",
                    diagnostics);
            }

            workStability[work.CollectionIndex] = stability;
        }

        drafts.Sort(CompareDrafts);
        for (var index = 0; index < drafts.Count; index++)
        {
            drafts[index].Index = index;
        }

        var ruleStore = new Dictionary<(int Collection, ulong State0), RuleDraft>();
        var rejectionCounts = new int[3];
        foreach (var work in works)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!TryGenerateForwardRules(context, work, workStability[work.CollectionIndex], ruleStore, rejectionCounts, out var error))
            {
                return error!;
            }

            if (work.Chain.GeneratesReverse
                && !TryGenerateInverseRules(context, work, workStability[work.CollectionIndex], ruleStore, rejectionCounts, out error))
            {
                return error!;
            }
        }

        foreach (var work in works)
        {
            if (!ruleStore.Keys.Any(key => key.Collection == work.CollectionIndex))
            {
                return CompilationFailure.FromMessage(
                    context,
                    CompilationDiagnosticCodes.NoValidRules,
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"Transition '{work.Transition.Id:D}' produced no valid rules after conservation filtering " +
                        $"(mass {rejectionCounts[0]}, charge {rejectionCounts[1]}, invalid state {rejectionCounts[2]})."),
                    new ModelPath(work.IsKinetic ? "kineticTransition" : "metropolisTransition", work.Transition.Id));
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        var rulesByCollection = ruleStore.Values
            .OrderBy(static rule => rule.CollectionIndex)
            .ThenBy(static rule => rule.State0)
            .ThenBy(static rule => rule.State1)
            .ThenBy(static rule => rule.State2)
            .ThenBy(static rule => rule.ProvisionalRuleId, StringComparer.Ordinal)
            .ToArray();
        var rules = ImmutableArray.CreateBuilder<CompiledJumpRule>(rulesByCollection.Length);
        for (var index = 0; index < rulesByCollection.Length; index++)
        {
            var draft = rulesByCollection[index];
            if (index % 250 == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            rules.Add(new CompiledJumpRule(
                index,
                draft.ProvisionalRuleId,
                draft.CollectionIndex,
                draft.State0,
                draft.State1,
                draft.State2,
                StaticCorrection: null,
                [],
                draft.IsInverse,
                CompiledJumpRule.DefaultFrequencyHz)
            {
                MobileTrackerOrder = draft.MobileTrackerOrder,
            });
        }

        var directions = ImmutableArray.CreateBuilder<CompiledJumpDirection>(drafts.Count);
        foreach (var draft in drafts)
        {
            ImmutableArray<Fractional3> movement = [.. draft.Movement];
            var pathVector = SumMovement(context.Cell, movement);
            directions.Add(new CompiledJumpDirection(
                draft.Index,
                ComputeDirectionId(draft),
                draft.CollectionIndex,
                draft.StartP,
                [.. draft.Relative],
                movement,
                pathVector,
                pathVector.Length,
                draft.IsInverse,
                [.. draft.EquivalentStarts.Order()])
            {
                NodeDisplacements = [.. draft.NodeDisplacements],
            });
        }

        var collections = ImmutableArray.CreateBuilder<CompiledJumpCollection>(works.Length);
        foreach (var work in works)
        {
            var collectionRules = rules.Where(rule => rule.CollectionIndex == work.CollectionIndex).ToArray();
            var collectionDirections = directions
                .Where(direction => direction.CollectionIndex == work.CollectionIndex)
                .Select(static direction => direction.Index)
                .ToArray();
            var nodeCount = workStability[work.CollectionIndex].Length;
            var mask = collectionRules
                .SelectMany(rule => DecodeState(rule.State0, nodeCount))
                .Where(static particle => particle != 0)
                .Aggregate(0UL, static (current, particle) => current | (1UL << particle));
            collections.Add(new CompiledJumpCollection(
                work.CollectionIndex,
                work.Transition,
                work.IsKinetic ? Core.Model.Simulations.SimulationKind.Kmc : Core.Model.Simulations.SimulationKind.Mmc,
                mask,
                [.. collectionDirections],
                [.. collectionRules.Select(static rule => rule.Index)]));
        }

        if (rulesByCollection.Length > context.Options.MaxRuleCount)
        {
            return CompilationFailure.FromMessage(
                context,
                CompilationDiagnosticCodes.CompileLimit,
                $"The compiled rule count {rulesByCollection.Length} exceeds the hard limit {context.Options.MaxRuleCount}.");
        }

        if (rulesByCollection.Length > context.Options.AdvisoryRuleCount)
        {
            warnings.Add(new Diagnostic(
                CompilationDiagnosticCodes.AdvisoryBudget,
                DiagnosticSeverity.Warning,
                $"The compiled rule count {rulesByCollection.Length} exceeds the advisory budget " +
                $"{context.Options.AdvisoryRuleCount}; the hard limit was not exceeded."));
        }

        var model = new CompiledTransitionModel(
            collections.MoveToImmutable(),
            directions.MoveToImmutable(),
            rules.MoveToImmutable(),
            [],
            [],
            [],
            context.Particles.Count,
            context.Structure.PositionCount)
        {
            RejectedByMass = rejectionCounts[0],
            RejectedByCharge = rejectionCounts[1],
            RejectedByInvalidState = rejectionCounts[2],
        };
        context.Cache?.GetOrAdd(StageCacheKeys.Rules(context), () => model);
        return new CompilationStageOutcome(context with { Transitions = model }, warnings.Sorted);
    }

    private static void AddUnusedTransitionWarnings(
        CompilationContext context,
        ImmutableArray<TransitionWork> works,
        DiagnosticBag bag)
    {
        if (!context.Options.EmitUnusedTransitionWarnings)
        {
            return;
        }

        var referenced = works.Select(static work => work.Transition).ToHashSet();
        if (!context.Project.KineticTransitions.IsDefault)
        {
            foreach (var transition in context.Project.KineticTransitions)
            {
                var reference = TransitionRef.From(transition.Id);
                if (!referenced.Contains(reference))
                {
                    bag.Add(new Diagnostic(
                        CompilationDiagnosticCodes.UnusedTransition,
                        DiagnosticSeverity.Warning,
                        $"Kinetic transition '{transition.Name}' is not referenced by any simulation and was not compiled.",
                        new ModelPath("kineticTransition", transition.Id.Value)));
                }
            }
        }

        if (!context.Project.MetropolisTransitions.IsDefault)
        {
            foreach (var transition in context.Project.MetropolisTransitions)
            {
                var reference = TransitionRef.From(transition.Id);
                if (!referenced.Contains(reference))
                {
                    bag.Add(new Diagnostic(
                        CompilationDiagnosticCodes.UnusedTransition,
                        DiagnosticSeverity.Warning,
                        $"Metropolis transition '{transition.Name}' is not referenced by any simulation and was not compiled.",
                        new ModelPath("metropolisTransition", transition.Id.Value)));
                }
            }
        }
    }

    private static bool TryBuildWorks(
        CompilationContext context,
        out ImmutableArray<TransitionWork> works,
        out ImmutableArray<Diagnostic> diagnostics)
    {
        var bag = new DiagnosticBag();
        var references = context.Simulations
            .SelectMany(static simulation => simulation.TransitionIds.IsDefault ? [] : simulation.TransitionIds)
            .Distinct()
            .ToArray();
        var kinetic = references
            .Where(static reference => reference.IsKinetic)
            .OrderBy(static reference => reference.Id)
            .ToArray();
        var metropolis = references
            .Where(static reference => !reference.IsKinetic)
            .OrderBy(static reference => reference.Id)
            .ToArray();
        var builder = ImmutableArray.CreateBuilder<TransitionWork>(kinetic.Length + metropolis.Length);
        var collection = 0;
        foreach (var reference in kinetic)
        {
            var transition = context.Project.Find(new KineticTransitionId(reference.Id));
            var chain = transition is null ? null : context.Project.Find(transition.ChainId);
            if (transition is null || chain is null)
            {
                bag.Add(new Diagnostic(
                    CompilationDiagnosticCodes.Precondition,
                    DiagnosticSeverity.Error,
                    $"Simulation kinetic transition '{reference.Id:D}' cannot be resolved.",
                    new ModelPath("kineticTransition", reference.Id)));
                continue;
            }

            builder.Add(new TransitionWork(collection++, reference, chain, IsKinetic: true));
        }

        foreach (var reference in metropolis)
        {
            var transition = context.Project.Find(new MetropolisTransitionId(reference.Id));
            var chain = transition is null ? null : context.Project.Find(transition.ChainId);
            if (transition is null || chain is null)
            {
                bag.Add(new Diagnostic(
                    CompilationDiagnosticCodes.Precondition,
                    DiagnosticSeverity.Error,
                    $"Simulation Metropolis transition '{reference.Id:D}' cannot be resolved.",
                    new ModelPath("metropolisTransition", reference.Id)));
                continue;
            }

            builder.Add(new TransitionWork(collection++, reference, chain, IsKinetic: false));
        }

        works = builder.ToImmutable();
        diagnostics = bag.Sorted;
        return !bag.HasErrors;
    }

    private static bool TryBuildDirections(
        CompilationContext context,
        TransitionPathResolver resolver,
        TransitionWork work,
        List<DirectionDraft> drafts,
        ImmutableArray<SymmetryOperation> pureTranslations,
        out SiteStability[] stability,
        out ImmutableArray<Diagnostic> diagnostics)
    {
        var bag = new DiagnosticBag();
        var setting = context.Setting!;
        var encoder = resolver.Encoder;
        var forwardPaths = new List<TransitionEquivalentStarts.RawForwardPath>();
        stability = [];
        if (work.IsKinetic)
        {
            var transition = context.Project.Find(new KineticTransitionId(work.Transition.Id))!;
            if (!resolver.TryResolvePath(transition.ReferencePath, out var referencePositions, out var referenceDiagnostics))
            {
                bag.AddRange(referenceDiagnostics);
                diagnostics = bag.Sorted;
                return false;
            }

            stability = referencePositions.Select(static position => position.Stability).ToArray();
            var movementPattern = ComputeMovementPattern(context, work.Chain, stability);
            foreach (var operation in setting.Operations)
            {
                var transformed = referencePositions
                    .Select(position => operation.Transform(encoder.Decode(position.Encoding)))
                    .ToImmutableArray();
                if (!resolver.TryResolvePath(transformed, out var resolved, out var pathDiagnostics))
                {
                    bag.AddRange(pathDiagnostics);
                    continue;
                }

                AddForwardDraft(context, drafts, forwardPaths, work, resolved, pureTranslations, movementPattern);
            }
        }
        else
        {
            var transition = context.Project.Find(new MetropolisTransitionId(work.Transition.Id))!;
            var siteA = context.Project.Find(transition.SiteAId);
            var siteB = context.Project.Find(transition.SiteBId);
            if (siteA is null || siteB is null)
            {
                bag.Add(new Diagnostic(
                    CompilationDiagnosticCodes.PathExpansion,
                    DiagnosticSeverity.Error,
                    "A Metropolis transition references an unknown site.",
                    new ModelPath("metropolisTransition", work.Transition.Id)));
                diagnostics = bag.Sorted;
                return false;
            }

            stability = [SiteStability.Stable, SiteStability.Stable];
            var movementPattern = ComputeMovementPattern(context, work.Chain, stability);
            foreach (var operation in setting.Operations)
            {
                var resolvedB = (ResolvedPathPosition?)null;
                ImmutableArray<Diagnostic> bDiagnostics = [];
                if (!resolver.TryResolvePoint(operation.Transform(siteA.Fractional), out var resolvedA, out var aDiagnostics)
                    || resolvedA is null
                    || !resolver.TryResolvePoint(operation.Transform(siteB.Fractional), out resolvedB, out bDiagnostics)
                    || resolvedB is null)
                {
                    bag.AddRange(aDiagnostics);
                    bag.AddRange(bDiagnostics);
                    continue;
                }

                AddForwardDraft(context, drafts, forwardPaths, work, [resolvedA, resolvedB], pureTranslations, movementPattern);
            }
        }

        if (work.Chain.GeneratesReverse)
        {
            // Generate the reverse for every raw forward path, not only for each merged direction, so that
            // translation-equivalent reverse starts are collected on the reverse direction as well.
            var movementPattern = ComputeMovementPattern(context, work.Chain, stability);
            foreach (var forward in forwardPaths)
            {
                var reverseAbsolute = forward.Absolute.Reverse().ToArray();
                var reverseStability = forward.Stability.Reverse().ToArray();
                AddDraft(
                    context,
                    drafts,
                    work,
                    reverseAbsolute,
                    reverseStability,
                    isInverse: true,
                    forward.Representative.Key,
                    pureTranslations,
                    movementPattern);
            }
        }

        diagnostics = bag.Sorted;
        return !bag.HasErrors;
    }

    private static void AddForwardDraft(
        CompilationContext context,
        List<DirectionDraft> drafts,
        List<TransitionEquivalentStarts.RawForwardPath> forwardPaths,
        TransitionWork work,
        ImmutableArray<ResolvedPathPosition> resolved,
        ImmutableArray<SymmetryOperation> pureTranslations,
        int[] movementPattern)
    {
        if (resolved.IsDefaultOrEmpty)
        {
            return;
        }

        var absolute = resolved.Select(static position => position.Encoding).ToArray();
        var stability = resolved.Select(static position => position.Stability).ToArray();
        var draft = AddDraft(
            context,
            drafts,
            work,
            absolute,
            stability,
            isInverse: false,
            forwardKey: null,
            pureTranslations,
            movementPattern);
        if (draft is not null)
        {
            forwardPaths.Add(new TransitionEquivalentStarts.RawForwardPath(draft, absolute, stability));
        }
    }

    private static DirectionDraft? AddDraft(
        CompilationContext context,
        List<DirectionDraft> all,
        TransitionWork work,
        Vector4I[] absolute,
        SiteStability[] stability,
        bool isInverse,
        string? forwardKey,
        ImmutableArray<SymmetryOperation> pureTranslations,
        int[] movementPattern)
    {
        if (absolute.Length == 0)
        {
            return null;
        }

        var start = absolute[0];
        var existing = all.FirstOrDefault(draft =>
            draft.CollectionIndex == work.CollectionIndex &&
            TransitionEquivalentStarts.IsEquivalent(context, draft, absolute, pureTranslations));
        if (existing is not null)
        {
            // The compiled direction is an orbit representative; its equivalent starts are mapped into
            // every matching jump_mapping bucket. Keep the representative start in the set as well, but
            // leave the set empty for a single-start direction so existing signatures are unchanged.
            if (!existing.EquivalentStarts.Contains(existing.StartP))
            {
                existing.EquivalentStarts.Add(existing.StartP);
            }

            if (!existing.EquivalentStarts.Contains(start.P))
            {
                existing.EquivalentStarts.Add(start.P);
            }

            return existing;
        }

        var relative = absolute
            .Select(encoding => new Vector4I(
                encoding.A - start.A,
                encoding.B - start.B,
                encoding.C - start.C,
                encoding.P))
            .ToArray();
        var key = DirectionKey(work.CollectionIndex, relative, isInverse);
        var draft = new DirectionDraft(
            work.CollectionIndex,
            work.Transition,
            work.Chain,
            work.IsKinetic,
            isInverse,
            absolute,
            relative,
            start.P,
            stability,
            ComputeDirectionMovement(context, movementPattern, absolute),
            ComputeNodeDisplacements(context, absolute),
            key,
            forwardKey);
        all.Add(draft);
        return draft;
    }

    private static bool TryGenerateForwardRules(
        CompilationContext context,
        TransitionWork work,
        SiteStability[] stability,
        Dictionary<(int Collection, ulong State0), RuleDraft> rules,
        int[] rejectionCounts,
        out CompilationStageOutcome? error)
    {
        error = null;
        var chain = work.Chain;
        var groups = chain.GroupIds.IsDefault ? [] : chain.GroupIds;
        if (groups.Length != stability.Length)
        {
            error = CompilationFailure.FromMessage(
                context,
                CompilationDiagnosticCodes.Conservation,
                "The transition chain length does not match the compiled path length.");
            return false;
        }

        var choices = new List<List<(int S0, int S1, int S2)>>(groups.Length);
        for (var node = 0; node < groups.Length; node++)
        {
            var group = context.Project.Find(groups[node]);
            if (group is null)
            {
                error = CompilationFailure.FromMessage(
                    context,
                    CompilationDiagnosticCodes.Conservation,
                    $"The transition chain references an unknown state-change group '{groups[node]:D}'.");
                return false;
            }

            var nodeChoices = new List<(int S0, int S1, int S2)>();
            var stateChanges = group.StateChangeIds.IsDefault ? [] : group.StateChangeIds;
            if (stability[node] == SiteStability.Stable)
            {
                foreach (var stateChangeId in stateChanges)
                {
                    var stateChange = context.Project.Find(stateChangeId);
                    if (stateChange is null)
                    {
                        error = CompilationFailure.FromMessage(
                            context,
                            CompilationDiagnosticCodes.Conservation,
                            $"A state-change group references an unknown state change '{stateChangeId:D}'.");
                        return false;
                    }

                    if (!context.Particles!.TryGetIndex(stateChange.DonorParticleId, out _) ||
                        !context.Particles.TryGetIndex(stateChange.AcceptorParticleId, out _))
                    {
                        error = CompilationFailure.FromMessage(
                            context,
                            CompilationDiagnosticCodes.Conservation,
                            "A state change references an uncompiled particle.");
                        return false;
                    }
                }

                // Stable pairs are interchangeable: the shared helper yields both directions unless the chain
                // already authors the reverse direction as a separate state change.
                foreach (var stableDirection in StateChangePairSemantics.GetStableDirections(
                    context.Project,
                    chain,
                    group))
                {
                    if (!context.Particles!.TryGetIndex(stableDirection.StartParticleId, out var start) ||
                        !context.Particles.TryGetIndex(stableDirection.EndParticleId, out var end))
                    {
                        error = CompilationFailure.FromMessage(
                            context,
                            CompilationDiagnosticCodes.Conservation,
                            "A state change references an uncompiled particle.");
                        return false;
                    }

                    nodeChoices.Add((start, 0, end));
                }
            }
            else
            {
                var valid = stateChanges
                    .Select(context.Project.Find)
                    .Where(static stateChange => stateChange is not null)
                    .Select(static stateChange => stateChange!)
                    .Where(static stateChange => stateChange.AcceptorParticleId == ParticleId.Void)
                    .ToArray();
                if (valid.Length != 1 ||
                    !context.Particles!.TryGetIndex(valid[0].DonorParticleId, out var donor))
                {
                    rejectionCounts[2]++;
                    continue;
                }

                nodeChoices.Add((0, donor, 0));
            }

            if (nodeChoices.Count == 0)
            {
                rejectionCounts[2]++;
                continue;
            }

            choices.Add(nodeChoices);
        }

        if (choices.Count != groups.Length)
        {
            return true;
        }

        var state0 = new int[groups.Length];
        var state1 = new int[groups.Length];
        var state2 = new int[groups.Length];
        var allowVoidDonor = work.IsKinetic
            && context.Project.Find(new KineticTransitionId(work.Transition.Id))?.ReverseTransitionId is not null;
        CompilationStageOutcome? failure = null;
        var generated = 0;
        Enumerate(0);

        void Enumerate(int node)
        {
            if (node == choices.Count)
            {
                generated++;
                if (generated > context.Options.MaxRuleCount)
                {
                    failure ??= CompilationFailure.FromMessage(
                        context,
                        CompilationDiagnosticCodes.CompileLimit,
                        $"Rule generation exceeded the hard limit {context.Options.MaxRuleCount}.");
                    return;
                }

                var outcome = Evaluate(
                    context,
                    stability,
                    state0,
                    state1,
                    state2,
                    allowVoidDonor,
                    rejectionCounts);
                if (outcome is null)
                {
                    return;
                }

                if (!AddRule(context, work, outcome, rules, out var ambiguity))
                {
                    failure ??= ambiguity;
                }

                return;
            }

            foreach (var choice in choices[node])
            {
                state0[node] = choice.S0;
                state1[node] = choice.S1;
                state2[node] = choice.S2;
                Enumerate(node + 1);
                if (failure is not null)
                {
                    return;
                }
            }
        }

        error = failure;
        return failure is null;
    }

    private static bool TryGenerateInverseRules(
        CompilationContext context,
        TransitionWork work,
        SiteStability[] stability,
        Dictionary<(int Collection, ulong State0), RuleDraft> rules,
        int[] rejectionCounts,
        out CompilationStageOutcome? error)
    {
        error = null;
        var inverseStability = stability.Reverse().ToArray();
        var forwardRules = rules.Values
            .Where(rule => rule.CollectionIndex == work.CollectionIndex)
            .ToArray();
        foreach (var rule in forwardRules)
        {
            var state0 = DecodeState(rule.State2, inverseStability.Length);
            var state1 = DecodeState(rule.State1, inverseStability.Length);
            var state2 = DecodeState(rule.State0, inverseStability.Length);
            var outcome = Evaluate(
                context,
                inverseStability,
                state0,
                state1,
                state2,
                allowVoidDonor: false,
                rejectionCounts);
            if (outcome is null)
            {
                continue;
            }

            outcome = outcome with { IsInverse = true };
            if (!AddRule(context, work, outcome, rules, out var ambiguity))
            {
                error = ambiguity;
                return false;
            }
        }

        return true;
    }
}
