// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Compilation.Compiler;
using Mocassin.Compilation.Structure;
using Mocassin.Compilation.Transitions;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Project;
using Mocassin.Packages.Projects;

namespace Mocassin.Packages.Transitions.Internal;

/// <summary>
/// The shared validate + compile + map implementation of the transition rule preview.
/// </summary>
internal static class TransitionRulePreviewRunner
{
    /// <summary>
    /// Creates the preview for one project snapshot.
    /// </summary>
    public static TransitionRulePreview Create(Project project, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        cancellationToken.ThrowIfCancellationRequested();

        var validation = ProjectValidationService.Validate(project);
        if (validation.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
        {
            return Failure(validation);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var result = new ModelCompiler().Compile(project, cancellationToken: cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (!result.IsSuccess || result.Model is null)
        {
            return Failure(result.Diagnostics);
        }

        var model = result.Model;
        var collections = model.Transitions.Collections
            .Select(collection => new TransitionRulePreviewCollection(
                collection.Index,
                collection.Transition,
                collection.Kind,
                collection.DirectionIndices.IsDefault ? 0 : collection.DirectionIndices.Length,
                collection.RuleIndices.IsDefault ? 0 : collection.RuleIndices.Length))
            .ToImmutableArray();
        var rules = model.Transitions.Rules
            .Select(rule => MapRule(rule, model))
            .ToImmutableArray();
        return new TransitionRulePreview(
            result.Report.ModelSignature,
            collections,
            rules,
            result.Diagnostics,
            model.Transitions.RejectedByMass,
            model.Transitions.RejectedByCharge,
            model.Transitions.RejectedByInvalidState);
    }

    private static TransitionRulePreviewRule MapRule(CompiledJumpRule rule, CompiledModel model)
    {
        var nodeCount = model.Transitions.GetCollectionNodeCount(rule.CollectionIndex);
        var state0 = Decode(rule.State0, nodeCount);
        var state1 = Decode(rule.State1, nodeCount);
        var state2 = Decode(rule.State2, nodeCount);
        var nodes = ImmutableArray.CreateBuilder<TransitionRulePreviewNode>(nodeCount);
        for (var node = 0; node < nodeCount; node++)
        {
            nodes.Add(new TransitionRulePreviewNode(
                ResolveParticle(model.Particles, state0[node]),
                ResolveParticle(model.Particles, state1[node]),
                ResolveParticle(model.Particles, state2[node])));
        }

        return new TransitionRulePreviewRule(
            rule.Index,
            rule.RuleGeometryId,
            rule.CollectionIndex,
            nodes.ToImmutable(),
            rule.IsInverse);
    }

    private static int[] Decode(ulong code, int nodeCount)
    {
        var state = new int[nodeCount];
        for (var node = 0; node < nodeCount; node++)
        {
            state[node] = (int)((code >> (6 * node)) & 63);
        }

        return state;
    }

    private static ParticleId ResolveParticle(CompiledParticleTable particles, int code)
    {
        if (code < 0 || code >= particles.Particles.Length)
        {
            throw new InvalidOperationException(
                $"The compiled state code {code} is outside the compiled particle table.");
        }

        return particles.Particles[code].Id;
    }

    private static TransitionRulePreview Failure(ImmutableArray<Diagnostic> diagnostics) =>
        new(null, [], [], diagnostics, 0, 0, 0);
}
