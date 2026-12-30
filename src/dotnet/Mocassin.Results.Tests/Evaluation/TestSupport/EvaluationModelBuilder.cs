// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Contracts.Packages;

namespace Mocassin.Results.Tests.Evaluation.TestSupport;

internal static class EvaluationModelBuilder
{
    public static ModelPayload AddGlobalTrackerCollections(ModelPayload payload, params int[][] collections)
    {
        if (collections.Length == 0)
        {
            return payload;
        }

        var particleCount = checked((int)payload.Particle.Count);
        var oldCollections = payload.Transitions.JumpCollections;
        var oldMapping = payload.Transitions.GlobalTrackerMapping;
        var oldCollectionCount = oldCollections.Length;
        var oldSlotCount = checked(oldCollectionCount * particleCount);
        var newCollectionCount = checked(oldCollectionCount + collections.Length);
        var mapping = new int[checked(newCollectionCount * particleCount)];
        Array.Fill(mapping, -1);
        for (var index = 0; index < oldMapping.Length && index < oldSlotCount; index++)
        {
            mapping[index] = oldMapping[index];
        }

        var nextTracker = checked((int)payload.Structure.GlobalTrackerCount);
        var builder = ImmutableArray.CreateBuilder<JumpCollectionPayload>(newCollectionCount);
        builder.AddRange(oldCollections);
        var transitionId = oldCollections.Length > 0
            ? oldCollections[0].TransitionId
            : "synthetic-global-tracker";
        for (var offset = 0; offset < collections.Length; offset++)
        {
            var collectionIndex = oldCollectionCount + offset;
            var mask = 0UL;
            foreach (var particle in collections[offset])
            {
                if (particle <= 0 || particle >= particleCount)
                {
                    throw new ArgumentOutOfRangeException(nameof(collections));
                }

                var slot = checked(collectionIndex * particleCount + particle);
                if (mapping[slot] >= 0)
                {
                    throw new InvalidOperationException("A collection cannot map the same particle twice.");
                }

                mask |= 1UL << particle;
                mapping[slot] = nextTracker++;
            }

            builder.Add(new JumpCollectionPayload("kmc", transitionId, mask, [], []));
        }

        var structure = payload.Structure with { GlobalTrackerCount = checked((uint)nextTracker) };
        var transitions = payload.Transitions with
        {
            JumpCollections = builder.ToImmutable(),
            GlobalTrackerMapping = [.. mapping],
        };
        return payload with { Structure = structure, Transitions = transitions };
    }
}
