// SPDX-License-Identifier: MIT

using Mocassin.Compilation.Compiler;
using Mocassin.Compilation.Context;
using Mocassin.Compilation.Diagnostics;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Model.Structure;
using static Mocassin.Compilation.Transitions.TransitionRuleHelpers;

namespace Mocassin.Compilation.Transitions;

internal sealed partial class TransitionCompilationStage
{
    private static RuleOutcome? Evaluate(
        CompilationContext context,
        SiteStability[] stability,
        int[] state0,
        int[] state1,
        int[] state2,
        bool allowVoidDonor,
        int[] rejectionCounts)
    {
        for (var node = 0; node < state0.Length; node++)
        {
            if (stability[node] == SiteStability.Stable
                && state0[node] == 0
                && !allowVoidDonor)
            {
                rejectionCounts[2]++;
                return null;
            }
        }

        if (!MassConserved(context, state0, state2))
        {
            rejectionCounts[0]++;
            return null;
        }

        if (!ChargeConserved(context, state0, state2))
        {
            rejectionCounts[1]++;
            return null;
        }

        var mobileOrder = ComputeMobileTrackerOrder(context, state0, state2);
        if (mobileOrder.IsDefault)
        {
            rejectionCounts[0]++;
            return null;
        }

        return new RuleOutcome(
            EncodeState(state0),
            EncodeState(state1),
            EncodeState(state2),
            mobileOrder,
            IsInverse: false);
    }

    private static bool AddRule(
        CompilationContext context,
        TransitionWork work,
        RuleOutcome outcome,
        Dictionary<(int Collection, ulong State0), RuleDraft> rules,
        out CompilationStageOutcome? ambiguity)
    {
        ambiguity = null;
        if (rules.Count >= context.Options.MaxRuleCount)
        {
            ambiguity = CompilationFailure.FromMessage(
                context,
                CompilationDiagnosticCodes.CompileLimit,
                $"Rule generation exceeded the hard limit {context.Options.MaxRuleCount}.");
            return false;
        }

        var ruleGeometryId = ComputeRuleGeometryId(work, outcome);
        var key = (work.CollectionIndex, outcome.State0);
        if (rules.TryGetValue(key, out var existing))
        {
            if (existing.OutcomeKey == outcome.OutcomeKey)
            {
                return true;
            }

            ambiguity = CompilationFailure.FromMessage(
                context,
                CompilationDiagnosticCodes.RuleAmbiguity,
                $"Two rules in collection {work.CollectionIndex} share state0 {outcome.State0} with different outcomes " +
                $"('{existing.ProvisionalRuleId}' and '{ruleGeometryId}').",
                new ModelPath(
                    work.IsKinetic ? "kineticTransition" : "metropolisTransition",
                    work.Transition.Id,
                    "state0"));
            return false;
        }

        rules.Add(key, new RuleDraft(
            work.CollectionIndex,
            outcome.State0,
            outcome.State1,
            outcome.State2,
            outcome.OutcomeKey,
            outcome.MobileTrackerOrder,
            outcome.IsInverse,
            ruleGeometryId));
        return true;
    }
}
