// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Numerics;
using Mocassin.Contracts.Packages;
using Mocassin.Contracts.Parameterization;

namespace Mocassin.Results.Packages.Internal;

/// <summary>
/// Payload-only invariant checks shared by the verifier.
/// </summary>
internal static class PackageVerificationChecks
{
    /// <summary>The maximum path-node count representable by the six-bit state codes.</summary>
    public const int MaxTrackerNodes = 10;

    /// <summary>The maximum particle count representable by six-bit state codes and masks.</summary>
    private const int maxParticles = 64;

    /// <summary>Rebuilds the applied parameterization values from a model payload.</summary>
    public static ParameterizationValues ValuesFrom(ModelPayload payload) =>
        new(
            [.. payload.Energy.PairTables.Select(static table => table.Energies)],
            [.. payload.Energy.ClusterTables.Select(static table => table.Energies)],
            payload.Energy.DefectBackground,
            [.. payload.Transitions.JumpRules.Select(static rule => rule.FrequencyHz)]);

    /// <summary>Returns whether a string is 64 lowercase hexadecimal characters.</summary>
    public static bool IsHex64(string value) =>
        value.Length == 64 && value.All(static character =>
            character is >= '0' and <= '9' or >= 'a' and <= 'f');

    /// <summary>Validates the model-payload invariants that are provable from the payload alone.</summary>
    public static void ValidateModel(ModelPayload payload, List<string> errors)
    {
        var particleCount = checked((int)payload.Particle.Count);
        if (particleCount <= 0)
        {
            errors.Add("The model has no particles.");
            return;
        }

        if (particleCount > maxParticles)
        {
            errors.Add("The model particle count exceeds the 64-particle six-bit limit.");
            return;
        }

        if (payload.Particle.Charges.Length != particleCount ||
            payload.Particle.Symbols.Length != particleCount ||
            payload.Particle.IsVacancy.Length != particleCount)
        {
            errors.Add("The particle arrays do not match the declared particle count.");
        }

        foreach (var charge in payload.Particle.Charges)
        {
            if (!double.IsFinite(charge))
            {
                errors.Add("The particle charges contain NaN or Inf.");
                break;
            }
        }

        if (payload.Particle.Charges.Length > 0 && payload.Particle.Charges[0] != 0.0)
        {
            errors.Add("The void particle must carry zero charge.");
        }

        if (payload.Particle.IsVacancy.Length > 0 && payload.Particle.IsVacancy[0])
        {
            errors.Add("The void particle must not be marked as an authored vacancy.");
        }

        if (payload.Particle.Symbols.Any(static symbol => string.IsNullOrEmpty(symbol)))
        {
            errors.Add("A particle symbol is empty.");
        }

        var positionCount = payload.Structure.PositionCount;
        if (positionCount == 0)
        {
            errors.Add("The model has no canonical P1 positions.");
        }

        if (payload.Structure.Positions.Length != (long)positionCount)
        {
            errors.Add("The position array length does not match position_count.");
        }

        if (payload.Structure.Environments.Length != (long)positionCount)
        {
            errors.Add("The environments array length does not match position_count.");
        }

        if (payload.Structure.SiteCount > positionCount)
        {
            errors.Add("site_count exceeds position_count.");
        }

        var cellVectorsValid = ValidateCellVectors(payload.Structure.CellVectorsAng, errors);
        var interactionRangeValid = payload.Structure.InteractionRange.Length == 4;
        if (!interactionRangeValid)
        {
            errors.Add("interaction_range must contain four values.");
        }
        else if (payload.Structure.InteractionRange.Take(3).Any(static value => value < 0))
        {
            errors.Add("interaction_range cell bounds must be non-negative.");
            interactionRangeValid = false;
        }

        var allowedParticleMask = AllowedParticleMask(particleCount);
        var positionAllowedMasks = new ulong[payload.Structure.Positions.Length];
        for (var index = 0; index < payload.Structure.Positions.Length; index++)
        {
            var position = payload.Structure.Positions[index];
            if (position.Vector4.Length != 4 ||
                position.Vector4[0] != 0 ||
                position.Vector4[1] != 0 ||
                position.Vector4[2] != 0 ||
                position.Vector4[3] != index)
            {
                errors.Add($"Position {index} has an invalid vector4 encoding.");
            }

            if (position.SiteIndex >= payload.Structure.SiteCount)
            {
                errors.Add($"Position {index} references a site out of range.");
            }

            if (!IsStrictlyAscending(position.ParticleIds) ||
                position.ParticleIds.Any(particle => particle >= particleCount))
            {
                errors.Add($"Position {index} has invalid particle_ids.");
            }
            else
            {
                foreach (var particle in position.ParticleIds)
                {
                    positionAllowedMasks[index] |= 1UL << particle;
                }
            }

            if (position.Fractional is { } fractional &&
                (fractional.Length != 3 || fractional.Any(static value => !double.IsFinite(value))))
            {
                errors.Add($"Position {index} has invalid fractional coordinates.");
            }
        }

        if ((ulong)payload.Structure.StaticTrackersPerCell !=
            (ulong)(long)positionCount * (ulong)(particleCount - 1))
        {
            errors.Add("static_trackers_per_cell does not match position_count × (particle_count − 1).");
        }

        foreach (var (environment, index) in payload.Structure.Environments.Select((value, index) => (value, index)))
        {
            if ((environment.SelectionParticleMask & ~allowedParticleMask) != 0)
            {
                errors.Add($"Environment {index} selection_particle_mask has bits above the particle count.");
            }

            var pairKeys = new HashSet<(uint Target, int A, int B, int C)>();
            foreach (var pair in environment.Pairs)
            {
                if (pair.TargetPosition >= positionCount ||
                    pair.Offset.Length != 3 ||
                    pair.EnergyId >= payload.Energy.PairTables.Length)
                {
                    errors.Add($"Environment {index} has a pair link out of range.");
                    continue;
                }

                if (interactionRangeValid)
                {
                    for (var axis = 0; axis < 3; axis++)
                    {
                        var bound = Math.Abs((long)payload.Structure.InteractionRange[axis]) + 1;
                        if (Math.Abs((long)pair.Offset[axis]) > bound)
                        {
                            errors.Add($"Environment {index} has a pair offset outside interaction_range.");
                            break;
                        }
                    }
                }

                if (!pairKeys.Add((
                        pair.TargetPosition,
                        pair.Offset[0],
                        pair.Offset[1],
                        pair.Offset[2])))
                {
                    errors.Add($"Environment {index} has a duplicate (target_position, offset) pair link.");
                }
            }

            foreach (var cluster in environment.Clusters)
            {
                if (cluster.BytePosition >= payload.Structure.SiteCount ||
                    cluster.ClusterId >= payload.Energy.ClusterTables.Length)
                {
                    errors.Add($"Environment {index} has a cluster link out of range.");
                }
            }

            if (!IsStrictlyAscending(environment.UpdateParticleIds) ||
                environment.UpdateParticleIds.Any(particle => particle >= particleCount))
            {
                errors.Add($"Environment {index} has invalid update_particle_ids.");
            }
        }

        foreach (var table in payload.Energy.PairTables)
        {
            if (!IsHex64(table.ObjectId))
            {
                errors.Add("A pair table object_id is not a 64-hex identity string.");
            }

            if (table.Energies.Length != particleCount * particleCount)
            {
                errors.Add("A pair table length does not match particle_count².");
            }

            if (table.Energies.Any(static value => !double.IsFinite(value)))
            {
                errors.Add("A pair table contains NaN or Inf.");
            }
        }

        foreach (var table in payload.Energy.ClusterTables)
        {
            if (!IsHex64(table.ObjectId))
            {
                errors.Add("A cluster table object_id is not a 64-hex identity string.");
            }

            if (!IsStrictlyAscending(table.OccupationCodes))
            {
                errors.Add("A cluster table occupation_codes sequence is not strictly ascending.");
            }

            if (!ValidateOccupationCodes(table.OccupationCodes, particleCount, errors))
            {
                errors.Add("A cluster table occupation code is outside the declared particle range or slot bound.");
            }

            if (table.OccupationCodes.Length != table.Energies.Length)
            {
                errors.Add("A cluster table's occupation and energy lengths disagree.");
            }

            if (table.Energies.Any(static value => !double.IsFinite(value)))
            {
                errors.Add("A cluster table contains NaN or Inf.");
            }

            if (!IsStrictlyAscending(table.ParticleTableMapping))
            {
                errors.Add("A cluster particle_table_mapping is not strictly ascending.");
            }

            if (table.ParticleTableMapping.Any(particle => particle >= particleCount))
            {
                errors.Add("A cluster particle-table mapping is out of range.");
            }

            if (table.CodeExpansions is { } expansions)
            {
                ValidateCodeExpansions(table, expansions, particleCount, errors);
            }
        }

        if (payload.Energy.DefectBackground.Length != checked((long)positionCount * particleCount))
        {
            errors.Add("defect_background length does not match position_count × particle_count.");
        }

        if (payload.Energy.DefectBackground.Any(static value => !double.IsFinite(value)))
        {
            errors.Add("defect_background contains NaN or Inf.");
        }

        var selectionCells = checked((long)positionCount * particleCount);
        if (payload.Transitions.JumpCount.Length != selectionCells ||
            payload.Transitions.StaticTrackerMapping.Length != selectionCells)
        {
            errors.Add("jump_count or static_tracker_mapping length does not match position_count × particle_count.");
        }

        ulong mappingLength = 0;
        foreach (var count in payload.Transitions.JumpCount)
        {
            mappingLength += count;
            if (mappingLength > uint.MaxValue)
            {
                errors.Add("The jump_count prefix sum exceeds the 32-bit offset space.");
                break;
            }
        }

        if (mappingLength != (ulong)payload.Transitions.JumpMapping.Length)
        {
            errors.Add("jump_mapping length does not equal the sum of jump_count.");
        }

        if (payload.Transitions.JumpMapping.Any(direction =>
                direction >= payload.Transitions.JumpDirections.Length))
        {
            errors.Add("jump_mapping references a direction out of range.");
        }
        else
        {
            var offset = 0;
            foreach (var count in payload.Transitions.JumpCount)
            {
                var end = offset + checked((int)count);
                if (end > payload.Transitions.JumpMapping.Length)
                {
                    break;
                }

                if (payload.Transitions.JumpMapping
                    .Skip(offset)
                    .Take(checked((int)count))
                    .Distinct()
                    .Count() != (int)count)
                {
                    errors.Add("jump_mapping contains a direction twice in one bucket.");
                    break;
                }

                offset = end;
            }
        }

        if (payload.Transitions.StaticTrackerMapping.Any(tracker =>
                tracker < -1 || tracker >= payload.Structure.StaticTrackersPerCell))
        {
            errors.Add("static_tracker_mapping has a tracker out of range.");
        }

        if (payload.Transitions.GlobalTrackerMapping.Length !=
            (long)payload.Transitions.JumpCollections.Length * particleCount)
        {
            errors.Add("global_tracker_mapping length does not match collection_count × particle_count.");
        }

        if (payload.Transitions.GlobalTrackerMapping.Any(tracker =>
                tracker < -1 || tracker >= payload.Structure.GlobalTrackerCount))
        {
            errors.Add("global_tracker_mapping has a tracker out of range.");
        }

        foreach (var collection in payload.Transitions.JumpCollections)
        {
            if (collection.Kind is not ("kmc" or "mmc"))
            {
                errors.Add("A jump collection kind is not kmc or mmc.");
            }

            if ((collection.MobileParticleMask & ~allowedParticleMask) != 0)
            {
                errors.Add("A jump collection mobile_particle_mask has bits above the particle count.");
            }

            if (collection.RuleIds.Any(rule => rule >= payload.Transitions.JumpRules.Length) ||
                collection.DirectionIds.Any(direction =>
                    direction >= payload.Transitions.JumpDirections.Length))
            {
                errors.Add("A jump collection references a rule or direction out of range.");
            }

            if (collection.RuleIds.Distinct().Count() != collection.RuleIds.Length)
            {
                errors.Add("A jump collection contains a duplicate rule id.");
            }

            if (collection.DirectionIds.Distinct().Count() != collection.DirectionIds.Length)
            {
                errors.Add("A jump collection contains a duplicate direction id.");
            }
        }

        foreach (var direction in payload.Transitions.JumpDirections)
        {
            if (!IsHex64(direction.ObjectId))
            {
                errors.Add("A jump direction object_id is not a 64-hex identity string.");
            }

            if (direction.PositionId >= positionCount)
            {
                errors.Add("A jump direction position_id is out of range.");
            }

            if (direction.CollectionId >= payload.Transitions.JumpCollections.Length)
            {
                errors.Add("A jump direction collection_id is out of range.");
            }

            if (direction.Path.Length != direction.Movement.Length)
            {
                errors.Add("A jump direction has inconsistent path or movement data.");
            }

            if (direction.Path.Length < 2 || direction.Path.Length > MaxTrackerNodes)
            {
                errors.Add("A jump direction path must have 2 to 10 nodes.");
            }

            foreach (var node in direction.Path)
            {
                if (node.Length != 4 ||
                    node[3] < 0 ||
                    (uint)node[3] >= positionCount)
                {
                    errors.Add("A jump direction path node is malformed or references a position out of range.");
                    break;
                }
            }

            if (direction.Path.Length > 0 &&
                direction.Path[0].Length == 4 &&
                (direction.Path[0][0] != 0 ||
                 direction.Path[0][1] != 0 ||
                 direction.Path[0][2] != 0 ||
                 direction.Path[0][3] != (long)direction.PositionId))
            {
                errors.Add("A jump direction path node zero does not match its representative position.");
            }

            foreach (var movement in direction.Movement)
            {
                if (movement.Length != 3 || !movement.All(double.IsFinite))
                {
                    errors.Add("A jump direction movement vector is not a finite three-vector.");
                    break;
                }
            }

            if (direction.PathVector.Length != 3 || !direction.PathVector.All(double.IsFinite))
            {
                errors.Add("A jump direction path_vector is not a finite three-vector.");
            }

            if (!double.IsFinite(direction.Length))
            {
                errors.Add("A jump direction length is not finite.");
            }
            else if (direction.Length < 0.0)
            {
                errors.Add("A jump direction length is negative.");
            }

            if (cellVectorsValid &&
                direction.Path.Length == direction.Movement.Length &&
                direction.Movement.All(static movement => movement.Length == 3 && movement.All(double.IsFinite)))
            {
                ValidateDirectionGeometry(direction, payload.Structure.CellVectorsAng, errors);
            }

            if (direction.NodeDisplacements is { } displacements &&
                (displacements.Length != direction.Path.Length ||
                 displacements.Any(static item =>
                     item.Length != 3 || !item.All(double.IsFinite))))
            {
                errors.Add("A jump direction has inconsistent node-displacement field geometry.");
            }
        }

        ValidateCollectionsAndRules(payload, particleCount, positionAllowedMasks, errors);

        foreach (var simulation in payload.Simulations)
        {
            if (simulation.Kind is not ("kmc" or "mmc"))
            {
                errors.Add("A simulation kind is not kmc or mmc.");
            }

            if (simulation.JumpCollectionIds.Any(collection =>
                    collection >= payload.Transitions.JumpCollections.Length))
            {
                errors.Add("A simulation has an index or field direction out of range.");
            }
            else
            {
                if (simulation.JumpCollectionIds.Distinct().Count() != simulation.JumpCollectionIds.Length)
                {
                    errors.Add("A simulation contains a duplicate jump_collection_id.");
                }

                if (simulation.JumpCollectionIds.Any(collection =>
                        payload.Transitions.JumpCollections[(int)collection].Kind != simulation.Kind))
                {
                    errors.Add("A simulation references a collection with a different simulation kind.");
                }
            }

            if (simulation.TrackerModels.GlobalTrackerIndices.Any(tracker =>
                    tracker >= payload.Structure.GlobalTrackerCount) ||
                simulation.TrackerModels.StaticTrackerIndices.Any(tracker =>
                    tracker >= payload.Structure.StaticTrackersPerCell))
            {
                errors.Add("A simulation has an index or field direction out of range.");
            }
            else
            {
                if (!IsStrictlyAscending(simulation.TrackerModels.GlobalTrackerIndices) ||
                    !IsStrictlyAscending(simulation.TrackerModels.StaticTrackerIndices))
                {
                    errors.Add("A simulation tracker index list is not strictly ascending.");
                }

                if (simulation.Kind == "mmc" &&
                    (!simulation.TrackerModels.GlobalTrackerIndices.IsDefaultOrEmpty ||
                     !simulation.TrackerModels.StaticTrackerIndices.IsDefaultOrEmpty))
                {
                    errors.Add("An MMC simulation must have empty tracker index lists.");
                }
            }

            ValidateSettings(
                simulation.Kind,
                simulation.DefaultSettings.TemperatureK,
                simulation.DefaultSettings.TargetMcsp,
                simulation.DefaultSettings.PreRunMcsp,
                simulation.DefaultSettings.TimeLimitS,
                simulation.DefaultSettings.MinSuccessRate,
                simulation.DefaultSettings.ElectricFieldVm,
                simulation.DefaultSettings.ElectricFieldDirection,
                simulation.DefaultSettings.NormalizationEnergyEv,
                simulation.DefaultSettings.MaxAttemptFrequencyHz,
                simulation.DefaultSettings.BreakTolerance,
                simulation.DefaultSettings.BreakSampleLengthMcsp,
                simulation.DefaultSettings.BreakSampleIntervalMcsp,
                simulation.DefaultSettings.ResultSampleMcsp,
                authoredFlags: simulation.DefaultSettings.Flags,
                errors);
        }
    }

    /// <summary>Validates a job payload against the model payload it references.</summary>
    public static void ValidateJob(JobPayload payload, ModelPayload model, List<string> errors)
    {
        if (payload.Kind is not ("kmc" or "mmc"))
        {
            errors.Add("The job kind is not kmc or mmc.");
        }

        if (payload.SimulationIndex >= (uint)model.Simulations.Length)
        {
            errors.Add("The job simulation_index is out of range.");
        }
        else
        {
            var simulation = model.Simulations[(int)payload.SimulationIndex];
            if (simulation.Kind != payload.Kind)
            {
                errors.Add("The job kind does not match the referenced simulation kind.");
            }
        }

        ValidateSettings(
            payload.Kind,
            payload.TemperatureK,
            payload.TargetMcsp,
            payload.PreRunMcsp,
            payload.TimeLimitS,
            payload.MinSuccessRate,
            payload.ElectricFieldVm,
            payload.ElectricFieldDirection,
            payload.NormalizationEnergyEv,
            payload.MaxAttemptFrequencyHz,
            payload.BreakTolerance,
            payload.BreakSampleLengthMcsp,
            payload.BreakSampleIntervalMcsp,
            payload.ResultSampleMcsp,
            authoredFlags: null,
            errors);

        var positionCount = model.Structure.PositionCount;
        var particleCount = model.Particle.Count;
        for (var index = 0; index < payload.SelectionOptimizers.Length; index++)
        {
            var optimizer = payload.SelectionOptimizers[index];
            if (optimizer.PositionId >= positionCount)
            {
                errors.Add("A job selection optimizer position_id is out of range.");
            }

            if (optimizer.ParticleId >= particleCount)
            {
                errors.Add("A job selection optimizer particle_id is out of range.");
            }

            if (index > 0)
            {
                var previousOptimizer = payload.SelectionOptimizers[index - 1];
                if (previousOptimizer.PositionId > optimizer.PositionId ||
                    (previousOptimizer.PositionId == optimizer.PositionId &&
                     previousOptimizer.ParticleId > optimizer.ParticleId))
                {
                    errors.Add("The job selection optimizers are not sorted by (position_id, particle_id).");
                }
            }
        }

        for (var index = 1; index < payload.Extensions.Length; index++)
        {
            if (string.CompareOrdinal(
                    payload.Extensions[index - 1].Id,
                    payload.Extensions[index].Id) >= 0)
            {
                errors.Add("The job extensions are not sorted strictly ascending by id.");
                break;
            }
        }
    }

    /// <summary>Validates a lattice payload's particle count without a referenced position count.</summary>
    public static void ValidateLattice(
        LatticePayload payload,
        int particleCount,
        List<string> errors) =>
        ValidateLattice(payload, checked((uint)particleCount), payload.PositionCount, errors);

    /// <summary>Validates a lattice payload against its referenced model.</summary>
    public static void ValidateLattice(
        LatticePayload payload,
        uint particleCount,
        uint positionCount,
        List<string> errors)
    {
        if (payload.LatticeSize.IsDefault || payload.LatticeSize.Length != 3)
        {
            errors.Add("The lattice size does not contain exactly three values.");
            return;
        }

        if (payload.LatticeSize.Any(static size => size == 0))
        {
            errors.Add("The lattice size must be positive.");
            return;
        }

        if (payload.PositionCount != positionCount)
        {
            errors.Add("lattice position_count does not match the referenced model position_count.");
        }

        var product = (ulong)payload.LatticeSize[0] * payload.LatticeSize[1] * payload.LatticeSize[2] *
                      payload.PositionCount;
        if (product > int.MaxValue)
        {
            errors.Add("The linearized lattice length exceeds the signed 32-bit index limit.");
            return;
        }

        if (payload.Lattice.Length != (int)product)
        {
            errors.Add("The lattice length does not equal a × b × c × position_count.");
        }

        if (payload.Lattice.Any(particle => particle >= particleCount))
        {
            errors.Add("A lattice particle index is out of range.");
        }
    }

    /// <summary>Validates the solver flag word and its kind-conditional rules.</summary>
    public static void ValidateFlags(JobPayload payload, List<string> errors)
    {
        if ((payload.Flags & ~0xFFu) != 0)
        {
            errors.Add("flags sets reserved bits.");
        }

        var kindBits = payload.Flags & 0xC0u;
        if (BitOperations.PopCount(kindBits) != 1)
        {
            errors.Add("flags does not contain exactly one kind bit.");
        }

        var kmc = (payload.Flags & 0x40u) != 0;
        var mmc = (payload.Flags & 0x80u) != 0;
        if ((payload.Kind == "kmc" && !kmc) || (payload.Kind == "mmc" && !mmc))
        {
            errors.Add("The flags kind bit disagrees with the payload kind.");
        }

        var usePreRun = (payload.Flags & 0x20u) != 0;
        var useDualDof = (payload.Flags & 0x10u) != 0;
        if (kmc && usePreRun != (payload.PreRunMcsp > 0))
        {
            errors.Add("The KMC usePrerun bit disagrees with pre_run_mcsp.");
        }

        if (mmc && (usePreRun || payload.PreRunMcsp != 0 || useDualDof))
        {
            errors.Add("An MMC job has a pre-run or dual-DOF bit set.");
        }
    }

    private static bool ValidateCellVectors(ImmutableArray<ImmutableArray<double>> vectors, List<string> errors)
    {
        if (vectors.IsDefault || vectors.Length != 3 ||
            vectors.Any(static row => row.IsDefault || row.Length != 3 || row.Any(static value => !double.IsFinite(value))))
        {
            errors.Add("cell_vectors_ang must be a finite 3×3 matrix.");
            return false;
        }

        return true;
    }

    private static bool ValidateOccupationCodes(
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

    private static void ValidateDirectionGeometry(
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

    private static void ValidateCollectionsAndRules(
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
                for (var slot = 0; slot < MaxTrackerNodes; slot++)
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
                    pathLength <= MaxTrackerNodes &&
                    (state >> (6 * pathLength)) != 0)
                {
                    errors.Add($"A jump rule {name} uses bits above the collection path length.");
                }
            }

            if (collection.Kind == "mmc" && rule.State1 != 0)
            {
                errors.Add("An MMC jump rule must have state1 equal to zero.");
            }

            if (rule.TrackerOrder.IsDefaultOrEmpty || rule.TrackerOrder.Length > MaxTrackerNodes)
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
                                       mobileTrackerOrder.Length <= MaxTrackerNodes &&
                                       (pathLength <= 0 || mobileTrackerOrder.Length == pathLength) &&
                                       mobileTrackerOrder.All(destination => destination < mobileTrackerOrder.Length) &&
                                       mobileTrackerOrder.Distinct().Count() == mobileTrackerOrder.Length;
                if (!validPermutation)
                {
                    errors.Add("A jump rule mobile_tracker_order is not a path-node permutation.");
                }
            }

            if (pathLength > 0 &&
                pathLength <= MaxTrackerNodes &&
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

    private static ulong[] ComputeUnionMasks(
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

    private static void ValidateRuleStateAdmission(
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

    private static void ValidateSettings(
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

    private static ulong AllowedParticleMask(int particleCount) =>
        particleCount >= maxParticles ? ulong.MaxValue : (1UL << particleCount) - 1;

    private static bool IsStrictlyAscending(ImmutableArray<byte> values)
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

    private static bool IsStrictlyAscending(ImmutableArray<uint> values)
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

    private static bool IsStrictlyAscending(ImmutableArray<ulong> values)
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

    private static void ValidateCodeExpansions(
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
