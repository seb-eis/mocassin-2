// SPDX-License-Identifier: MIT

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
    internal const int MaxParticles = 64;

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

        if (particleCount > MaxParticles)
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

        var cellVectorsValid = PackageValidationRules.ValidateCellVectors(payload.Structure.CellVectorsAng, errors);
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

        var allowedParticleMask = PackageValidationRules.AllowedParticleMask(particleCount);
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

            if (!PackageValidationRules.IsStrictlyAscending(position.ParticleIds) ||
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
                (fractional.Length != 3 ||
                 fractional.Any(static value => !double.IsFinite(value) || value < 0.0 || value >= 1.0)))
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
                if (cluster.BytePosition >= 10 ||
                    cluster.ClusterId >= payload.Energy.ClusterTables.Length)
                {
                    errors.Add($"Environment {index} has a cluster link out of range.");
                }
            }

            if (!PackageValidationRules.IsStrictlyAscending(environment.UpdateParticleIds) ||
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

            if (!PackageValidationRules.IsStrictlyAscending(table.OccupationCodes))
            {
                errors.Add("A cluster table occupation_codes sequence is not strictly ascending.");
            }

            if (!PackageValidationRules.ValidateOccupationCodes(table.OccupationCodes, particleCount, errors))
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

            if (!PackageValidationRules.IsStrictlyAscending(table.ParticleTableMapping))
            {
                errors.Add("A cluster particle_table_mapping is not strictly ascending.");
            }

            if (table.ParticleTableMapping.Any(particle => particle >= particleCount))
            {
                errors.Add("A cluster particle-table mapping is out of range.");
            }

            if (table.CodeExpansions is { } expansions)
            {
                PackageValidationRules.ValidateCodeExpansions(table, expansions, particleCount, errors);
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
                PackageValidationRules.ValidateDirectionGeometry(direction, payload.Structure.CellVectorsAng, errors);
            }

            if (direction.NodeDisplacements is { } displacements &&
                (displacements.Length != direction.Path.Length ||
                 displacements.Any(static item =>
                     item.Length != 3 || !item.All(double.IsFinite))))
            {
                errors.Add("A jump direction has inconsistent node-displacement field geometry.");
            }
        }

        PackageValidationRules.ValidateCollectionsAndRules(payload, particleCount, positionAllowedMasks, errors);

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
                if (!PackageValidationRules.IsStrictlyAscending(simulation.TrackerModels.GlobalTrackerIndices) ||
                    !PackageValidationRules.IsStrictlyAscending(simulation.TrackerModels.StaticTrackerIndices))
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

            PackageValidationRules.ValidateSettings(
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

        PackageValidationRules.ValidateSettings(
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

        ulong product;
        try
        {
            product = checked((ulong)payload.LatticeSize[0] * payload.LatticeSize[1]);
            product = checked(product * payload.LatticeSize[2]);
            product = checked(product * payload.PositionCount);
        }
        catch (OverflowException)
        {
            errors.Add("The linearized lattice length overflows 64-bit arithmetic.");
            return;
        }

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
}
