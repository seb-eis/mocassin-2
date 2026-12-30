// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Contracts.Packages;

namespace Mocassin.Results.Packages.Internal;

/// <summary>
/// Shared nested model and job validation helpers used by the package verifier.
/// </summary>
internal static class PackageValidationRules
{
    public static bool ValidateCellVectors(ImmutableArray<ImmutableArray<double>> vectors, List<string> errors)
    {
        if (vectors.IsDefault || vectors.Length != 3 ||
            vectors.Any(static row => row.IsDefault || row.Length != 3 || row.Any(static value => !double.IsFinite(value))))
        {
            errors.Add("cell_vectors_ang must be a finite 3×3 matrix.");
            return false;
        }

        return true;
    }

    public static bool ValidateOccupationCodes(
        ImmutableArray<ulong> codes,
        int particleCount,
        List<string> errors)
    {
        foreach (var code in codes)
        {
            if (code >> 60 != 0)
            {
                errors.Add("A cluster occupation code has bits above the ten six-bit slots.");
                return false;
            }

            for (var slot = 0; slot < 10; slot++)
            {
                if ((int)((code >> (6 * slot)) & 0x3F) >= particleCount)
                {
                    return false;
                }
            }
        }

        return true;
    }

    public static void ValidateDirectionGeometry(
        JumpDirectionPayload direction,
        ImmutableArray<ImmutableArray<double>> cells,
        List<string> errors)
    {
        var expected = new double[3];
        foreach (var movement in direction.Movement)
        {
            for (var axis = 0; axis < 3; axis++)
            {
                expected[axis] += (movement[0] * cells[0][axis]) +
                                  (movement[1] * cells[1][axis]) +
                                  (movement[2] * cells[2][axis]);
            }
        }

        if (direction.PathVector.Length != 3 || direction.PathVector.Any(static value => !double.IsFinite(value)))
        {
            return;
        }

        for (var axis = 0; axis < 3; axis++)
        {
            var declared = direction.PathVector[axis];
            var tolerance = 1e-9 * Math.Max(Math.Abs(declared), 1.0);
            if (Math.Abs(expected[axis] - declared) > tolerance)
            {
                errors.Add("A jump direction path_vector does not match the movement sum.");
                return;
            }
        }

        var length = Math.Sqrt(
            (direction.PathVector[0] * direction.PathVector[0]) +
            (direction.PathVector[1] * direction.PathVector[1]) +
            (direction.PathVector[2] * direction.PathVector[2]));
        var lengthTolerance = 1e-9 * Math.Max(length, 1.0);
        if (double.IsFinite(direction.Length) &&
            direction.Length >= 0.0 &&
            Math.Abs(direction.Length - length) > lengthTolerance)
        {
            errors.Add("A jump direction length does not match the path-vector norm.");
        }
    }

    public static void ValidateCollectionsAndRules(
        ModelPayload payload,
        int particleCount,
        ulong[] positionAllowedMasks,
        List<string> errors)
    {
        var collections = payload.Transitions.JumpCollections;
        var directions = payload.Transitions.JumpDirections;
        var rules = payload.Transitions.JumpRules;
        var collectionPathLengths = new int[collections.Length];
        var unionMasks = new ulong[collections.Length][];

        var directionsByCollection = Enumerable.Range(0, collections.Length)
            .Select(static _ => new List<int>())
            .ToArray();
        for (var index = 0; index < directions.Length; index++)
        {
            var collection = directions[index].CollectionId;
            if (collection < directionsByCollection.Length)
            {
                directionsByCollection[collection].Add(index);
            }
        }

        var rulesByCollection = Enumerable.Range(0, collections.Length)
            .Select(static _ => new List<int>())
            .ToArray();
        for (var index = 0; index < rules.Length; index++)
        {
            var collection = rules[index].CollectionId;
            if (collection < rulesByCollection.Length)
            {
                rulesByCollection[collection].Add(index);
            }
        }

        for (var collectionIndex = 0; collectionIndex < collections.Length; collectionIndex++)
        {
            var collection = collections[collectionIndex];
            var actualDirections = directionsByCollection[collectionIndex];
            var actualRules = rulesByCollection[collectionIndex];
            var expectedDirections = collection.DirectionIds.Select(static id => (int)id).Order().ToArray();
            var expectedRules = collection.RuleIds.Select(static id => (int)id).Order().ToArray();

            if (actualDirections.Count == 0)
            {
                errors.Add("A jump collection has no directions.");
            }
            else if (!expectedDirections.SequenceEqual(actualDirections.Order()))
            {
                errors.Add("A jump collection direction_ids do not match the directions that reference it.");
            }

            if (!expectedRules.SequenceEqual(actualRules.Order()))
            {
                errors.Add("A jump collection rule_ids do not match the rules that reference it.");
            }

            var pathLength = actualDirections.Count > 0 ? directions[actualDirections[0]].Path.Length : 0;
            if (actualDirections.Any(index => directions[index].Path.Length != pathLength))
            {
                errors.Add("Directions in one jump collection must share a path length.");
            }

            collectionPathLengths[collectionIndex] = pathLength;
            unionMasks[collectionIndex] = ComputeUnionMasks(
                collection,
                directions,
                positionAllowedMasks,
                pathLength);
        }

        for (var index = 0; index < rules.Length; index++)
        {
            var rule = rules[index];
            if (rule.RuleId != (uint)index)
            {
                errors.Add("A jump rule rule_id does not equal its dense index.");
            }

            if (rule.CollectionId >= collections.Length)
            {
                errors.Add("A jump rule has an invalid collection or frequency.");
                continue;
            }

            if (!double.IsFinite(rule.FrequencyHz) || rule.FrequencyHz < 0.0)
            {
                errors.Add("A jump rule has an invalid collection or frequency.");
            }

            if (rule.StaticCorrection is { } correction &&
                (correction.Length != 3 || !correction.All(double.IsFinite)))
            {
                errors.Add("A jump rule static correction is not a finite three-vector.");
            }

            var collectionIndex = (int)rule.CollectionId;
            var collection = collections[collectionIndex];
            var pathLength = collectionPathLengths[collectionIndex];

            foreach (var (name, state) in new[]
                     {
                         ("state0", rule.State0),
                         ("state1", rule.State1),
                         ("state2", rule.State2),
                     })
            {
                var invalidParticle = false;
                for (var slot = 0; slot < PackageVerificationChecks.MaxTrackerNodes; slot++)
                {
                    if ((int)((state >> (6 * slot)) & 0x3F) >= particleCount)
                    {
                        errors.Add($"A jump rule {name} has a particle outside the declared particle count.");
                        invalidParticle = true;
                        break;
                    }
                }

                if (!invalidParticle &&
                    pathLength > 0 &&
                    pathLength <= PackageVerificationChecks.MaxTrackerNodes &&
                    (state >> (6 * pathLength)) != 0)
                {
                    errors.Add($"A jump rule {name} uses bits above the collection path length.");
                }
            }

            if (collection.Kind == "mmc" && rule.State1 != 0)
            {
                errors.Add("An MMC jump rule must have state1 equal to zero.");
            }

            if (rule.TrackerOrder.IsDefaultOrEmpty || rule.TrackerOrder.Length > PackageVerificationChecks.MaxTrackerNodes)
            {
                errors.Add("A jump rule tracker_order is empty or exceeds the documented node bound.");
            }
            else
            {
                if (pathLength > 0 && rule.TrackerOrder.Length != pathLength)
                {
                    errors.Add("A jump rule tracker_order length does not match the collection path length.");
                }

                if (rule.TrackerOrder.Any(tracker =>
                        tracker != 0xFF && tracker >= payload.Structure.GlobalTrackerCount))
                {
                    errors.Add("A jump rule tracker_order references a tracker out of range.");
                }
            }

            if (rule.MobileTrackerOrder is { } mobileTrackerOrder)
            {
                var validPermutation = !mobileTrackerOrder.IsDefaultOrEmpty &&
                                       mobileTrackerOrder.Length <= PackageVerificationChecks.MaxTrackerNodes &&
                                       (pathLength <= 0 || mobileTrackerOrder.Length == pathLength) &&
                                       mobileTrackerOrder.All(destination => destination < mobileTrackerOrder.Length) &&
                                       mobileTrackerOrder.Distinct().Count() == mobileTrackerOrder.Length;
                if (!validPermutation)
                {
                    errors.Add("A jump rule mobile_tracker_order is not a path-node permutation.");
                }
            }

            if (pathLength > 0 &&
                pathLength <= PackageVerificationChecks.MaxTrackerNodes &&
                unionMasks[collectionIndex].Length == pathLength)
            {
                ValidateRuleStateAdmission(
                    rule,
                    collectionPathLengths[collectionIndex],
                    unionMasks[collectionIndex],
                    payload,
                    errors);
            }
        }
    }

    public static ulong[] ComputeUnionMasks(
        JumpCollectionPayload collection,
        ImmutableArray<JumpDirectionPayload> directions,
        ulong[] positionAllowedMasks,
        int pathLength)
    {
        var masks = new ulong[pathLength];
        foreach (var directionId in collection.DirectionIds)
        {
            if (directionId >= directions.Length)
            {
                continue;
            }

            var direction = directions[(int)directionId];
            for (var node = 0; node < direction.Path.Length && node < pathLength; node++)
            {
                var pathNode = direction.Path[node];
                if (pathNode.Length != 4 || pathNode[3] < 0 || pathNode[3] >= positionAllowedMasks.Length)
                {
                    continue;
                }

                masks[node] |= positionAllowedMasks[pathNode[3]];
            }
        }

        return masks;
    }

    public static void ValidateRuleStateAdmission(
        JumpRulePayload rule,
        int pathLength,
        ulong[] unionMasks,
        ModelPayload payload,
        List<string> errors)
    {
        var particleCount = payload.Particle.Count;

        for (var node = 0; node < pathLength; node++)
        {
            foreach (var (name, state) in new[]
                     {
                         ("state0", rule.State0),
                         ("state1", rule.State1),
                         ("state2", rule.State2),
                     })
            {
                var particle = (int)((state >> (6 * node)) & 0x3F);
                if (particle != 0 && (unionMasks[node] & (1UL << particle)) == 0)
                {
                    errors.Add(
                        $"A jump rule {name} node {node} particle {particle} is not admitted by any direction of the collection.");
                    return;
                }
            }
        }

        if (payload.Particle.Symbols.Length != particleCount ||
            payload.Particle.Charges.Length != particleCount)
        {
            return;
        }

        var startSymbols = new List<string>();
        var endSymbols = new List<string>();
        double startCharge = 0.0;
        double endCharge = 0.0;
        for (var node = 0; node < pathLength; node++)
        {
            var start = (int)((rule.State0 >> (6 * node)) & 0x3F);
            var end = (int)((rule.State2 >> (6 * node)) & 0x3F);
            if (start != 0)
            {
                startSymbols.Add(payload.Particle.Symbols[start]);
            }

            if (end != 0)
            {
                endSymbols.Add(payload.Particle.Symbols[end]);
            }

            startCharge += payload.Particle.Charges[start];
            endCharge += payload.Particle.Charges[end];
        }

        startSymbols.Sort(StringComparer.Ordinal);
        endSymbols.Sort(StringComparer.Ordinal);
        if (!startSymbols.SequenceEqual(endSymbols, StringComparer.Ordinal))
        {
            errors.Add("A jump rule state0/state2 non-void particle symbols are not conserved.");
        }

        if (Math.Abs(startCharge - endCharge) > 1e-9)
        {
            errors.Add("A jump rule state0/state2 charges are not conserved within 1e-9.");
        }
    }

    public static void ValidateSettings(
        string kind,
        double temperatureK,
        ulong targetMcsp,
        ulong preRunMcsp,
        ulong? timeLimitS,
        double? minSuccessRate,
        double electricFieldVm,
        ImmutableArray<double> electricFieldDirection,
        double? normalizationEnergyEv,
        double? maxAttemptFrequencyHz,
        double? breakTolerance,
        ulong? breakSampleLengthMcsp,
        ulong? breakSampleIntervalMcsp,
        ulong? resultSampleMcsp,
        uint? authoredFlags,
        List<string> errors)
    {
        if (!double.IsFinite(temperatureK) || temperatureK <= 0.0)
        {
            errors.Add("The simulation settings temperature_k must be positive and finite.");
        }

        if (targetMcsp == 0)
        {
            errors.Add("The simulation settings target_mcsp must be positive.");
        }

        if (timeLimitS == 0)
        {
            errors.Add("The simulation settings time_limit_s must be positive when present.");
        }

        if (minSuccessRate is { } rate && (!double.IsFinite(rate) || rate < 0.0))
        {
            errors.Add("The simulation settings min_success_rate must be finite and non-negative.");
        }

        if (!double.IsFinite(electricFieldVm) || electricFieldVm < 0.0)
        {
            errors.Add("The simulation settings electric_field_vm must be finite and non-negative.");
        }

        if (electricFieldDirection.Length != 3 ||
            !electricFieldDirection.All(double.IsFinite))
        {
            errors.Add("The simulation settings electric_field_direction must be a finite three-vector.");
        }
        else if (electricFieldVm > 0.0)
        {
            var norm = Math.Sqrt(
                (electricFieldDirection[0] * electricFieldDirection[0]) +
                (electricFieldDirection[1] * electricFieldDirection[1]) +
                (electricFieldDirection[2] * electricFieldDirection[2]));
            if (Math.Abs(norm - 1.0) > 1e-9)
            {
                errors.Add("The simulation settings electric_field_direction is not a unit vector.");
            }
        }

        if (normalizationEnergyEv is { } normalization && !double.IsFinite(normalization))
        {
            errors.Add("The simulation settings normalization_energy_ev is not finite.");
        }

        if (maxAttemptFrequencyHz is { } frequency &&
            (!double.IsFinite(frequency) || frequency <= 0.0))
        {
            errors.Add("The simulation settings max_attempt_frequency_hz must be positive and finite.");
        }

        if (breakTolerance is { } tolerance && (!double.IsFinite(tolerance) || tolerance < 0.0))
        {
            errors.Add("The simulation settings break_tolerance must be finite and non-negative.");
        }

        if (kind == "mmc" && preRunMcsp != 0)
        {
            errors.Add("The simulation settings pre_run_mcsp must be zero for MMC.");
        }

        if (kind == "kmc")
        {
            if (breakTolerance is { } breakToleranceValue && breakToleranceValue != 0.0)
            {
                errors.Add("The simulation settings break fields are MMC-only.");
            }

            if (breakSampleLengthMcsp is { } length && length != 0 ||
                breakSampleIntervalMcsp is { } interval && interval != 0 ||
                resultSampleMcsp is { } result && result != 0)
            {
                errors.Add("The simulation settings break fields are MMC-only.");
            }
        }

        if (authoredFlags is { } flags && (flags & ~0x0Fu) != 0)
        {
            errors.Add("Simulation default flags may contain authored bits 0-3 only.");
        }
    }

    public static ulong AllowedParticleMask(int particleCount) =>
        particleCount >= PackageVerificationChecks.MaxParticles ? ulong.MaxValue : (1UL << particleCount) - 1;

    public static bool IsStrictlyAscending(ImmutableArray<byte> values)
    {
        for (var index = 1; index < values.Length; index++)
        {
            if (values[index] <= values[index - 1])
            {
                return false;
            }
        }

        return true;
    }

    public static bool IsStrictlyAscending(ImmutableArray<uint> values)
    {
        for (var index = 1; index < values.Length; index++)
        {
            if (values[index] <= values[index - 1])
            {
                return false;
            }
        }

        return true;
    }

    public static bool IsStrictlyAscending(ImmutableArray<ulong> values)
    {
        for (var index = 1; index < values.Length; index++)
        {
            if (values[index] <= values[index - 1])
            {
                return false;
            }
        }

        return true;
    }

    public static void ValidateCodeExpansions(
        ClusterTablePayload table,
        CodeExpansionPayload expansions,
        int particleCount,
        List<string> errors)
    {
        if (expansions.ExpandedCodes.IsDefault || expansions.CanonicalIndices.IsDefault)
        {
            errors.Add("A cluster code_expansions member has a missing array.");
            return;
        }

        var codes = expansions.ExpandedCodes;
        var indices = expansions.CanonicalIndices;
        if (codes.Length != indices.Length)
        {
            errors.Add("A cluster code_expansions member has unequal expanded_codes and canonical_indices lengths.");
        }

        var ascending = IsStrictlyAscending(codes);
        if (!ascending)
        {
            errors.Add("A cluster code_expansions expanded_codes sequence is not strictly ascending.");
        }

        if (indices.Any(index => index >= table.OccupationCodes.Length))
        {
            errors.Add("A cluster code_expansions canonical index is out of range.");
        }

        foreach (var code in codes)
        {
            if (code >> 60 != 0)
            {
                errors.Add("A cluster code_expansions code has bits above the ten six-bit slots.");
                break;
            }

            var outsideRange = false;
            for (var slot = 0; slot < 10; slot++)
            {
                if ((int)((code >> (6 * slot)) & 0x3F) >= particleCount)
                {
                    outsideRange = true;
                    break;
                }
            }

            if (outsideRange)
            {
                errors.Add("A cluster code_expansions code has a particle outside the declared particle count.");
                break;
            }
        }

        if (!ascending)
        {
            return;
        }

        for (var index = 0; index < table.OccupationCodes.Length; index++)
        {
            var canonical = table.OccupationCodes[index];
            var position = codes.AsSpan().BinarySearch(canonical);
            if (position < 0 || position >= indices.Length || indices[position] != (uint)index)
            {
                errors.Add("A cluster code_expansions member is missing a canonical self-entry.");
                break;
            }
        }
    }
}
