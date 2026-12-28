// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Contracts.Packages;
using Mocassin.Core.Model.Simulations;
using Mocassin.Results.Diagnostics;
using Mocassin.Results.Evaluation;

namespace Mocassin.Results.Context;

/// <summary>
/// Read-only evaluation view over a decoded <c>.msl</c> model payload.
/// </summary>
public sealed class ParameterizedModel
{
    private ParameterizedModel(
        string signature,
        string modelSignature,
        int particleCount,
        ImmutableArray<double> charges,
        ImmutableArray<string> symbols,
        ImmutableArray<bool> vacancyFlags,
        ImmutableArray<Vector3D> cellVectors,
        int positionCount,
        int siteCount,
        ImmutableArray<ModelPosition> positions,
        ImmutableArray<ModelEnvironment> environments,
        TransitionPayload transitions,
        ImmutableArray<SimulationModel> simulations)
    {
        Signature = signature;
        ModelSignature = modelSignature;
        ParticleCount = particleCount;
        ParticleCharges = charges;
        ParticleSymbols = symbols;
        ParticleVacancyFlags = vacancyFlags;
        CellVectorsAngstrom = cellVectors;
        PositionCount = positionCount;
        SiteCount = siteCount;
        Positions = positions;
        Environments = environments;
        Transitions = transitions;
        Simulations = simulations;
    }

    /// <summary>Gets the parameterization signature (<c>models.signature</c>).</summary>
    public string Signature { get; }

    /// <summary>Gets the compiled-model identity string (<c>model_signature</c>).</summary>
    public string ModelSignature { get; }

    /// <summary>Gets the compiled particle count including void.</summary>
    public int ParticleCount { get; }

    /// <summary>Gets the particle charges in elementary-charge units.</summary>
    public ImmutableArray<double> ParticleCharges { get; }

    /// <summary>Gets the particle symbols.</summary>
    public ImmutableArray<string> ParticleSymbols { get; }

    /// <summary>Gets the particle vacancy flags.</summary>
    public ImmutableArray<bool> ParticleVacancyFlags { get; }

    /// <summary>Gets the cell vectors in ångström.</summary>
    public ImmutableArray<Vector3D> CellVectorsAngstrom { get; }

    /// <summary>Gets the P1 position count per unit cell.</summary>
    public int PositionCount { get; }

    /// <summary>Gets the reference-site count.</summary>
    public int SiteCount { get; }

    /// <summary>Gets the canonical P1 positions.</summary>
    public ImmutableArray<ModelPosition> Positions { get; }

    /// <summary>Gets the validated environments.</summary>
    public ImmutableArray<ModelEnvironment> Environments { get; }

    /// <summary>Gets the compiled transitions payload.</summary>
    public TransitionPayload Transitions { get; }

    /// <summary>Gets the simulation definitions.</summary>
    public ImmutableArray<SimulationModel> Simulations { get; }

    /// <summary>Gets whether every P1 position carries the additive fractional coordinate.</summary>
    public bool HasFractionalPositions =>
        Positions.Length > 0 && Positions.All(static position => position.Fractional is not null);

    /// <summary>Builds a validated model view from a decoded payload.</summary>
    internal static ParameterizedModel Create(string rowSignature, int rowFormatVersion, ModelPayload payload)
    {
        if (rowSignature != payload.Signature)
        {
            throw new ResultsException(
                PackageDiagnosticCodes.SignatureMismatch,
                $"The model row signature '{rowSignature}' disagrees with the payload signature '{payload.Signature}'.");
        }

        if (rowFormatVersion != (int)payload.FormatVersion)
        {
            throw new ResultsException(
                PackageDiagnosticCodes.ColumnMismatch,
                "The model row format_version disagrees with the payload format_version.");
        }

        if (string.IsNullOrWhiteSpace(payload.Signature) || string.IsNullOrWhiteSpace(payload.ModelSignature))
        {
            throw new ResultsException(PackageDiagnosticCodes.OutOfBounds, "The model signatures are empty.");
        }

        var particle = payload.Particle;
        var particleCount = checked((int)particle.Count);
        if (particle.Count == 0 ||
            particle.Charges.Length != particleCount ||
            particle.Symbols.Length != particleCount ||
            particle.IsVacancy.Length != particleCount)
        {
            throw new ResultsException(PackageDiagnosticCodes.OutOfBounds, "The model particle table is inconsistent.");
        }

        if (particle.Charges.Any(static value => !double.IsFinite(value)))
        {
            throw new ResultsException(PackageDiagnosticCodes.OutOfBounds, "The particle charges must be finite.");
        }

        var structure = payload.Structure;
        if (structure.CellVectorsAng is not { Length: 3 } ||
            structure.CellVectorsAng.Any(static row => row is not { Length: 3 } || row.Any(static value => !double.IsFinite(value))))
        {
            throw new ResultsException(PackageDiagnosticCodes.OutOfBounds, "The cell vectors must be a finite 3x3 matrix.");
        }

        var cellVectors = structure.CellVectorsAng
            .Select(static row => new Vector3D(row[0], row[1], row[2]))
            .ToImmutableArray();
        var determinant = Determinant(cellVectors);
        if (!double.IsFinite(determinant) || determinant == 0.0)
        {
            throw new ResultsException(PackageDiagnosticCodes.OutOfBounds, "The cell matrix is singular.");
        }

        var positionCount = checked((int)structure.PositionCount);
        if (structure.PositionCount == 0 ||
            structure.Positions.Length != positionCount ||
            structure.Environments.Length != positionCount)
        {
            throw new ResultsException(PackageDiagnosticCodes.OutOfBounds, "The model position tables are inconsistent.");
        }
        var fractionalCount = structure.Positions.Count(static position => position.Fractional is not null);
        if (fractionalCount != 0 && fractionalCount != positionCount)
        {
            throw new ResultsException(
                PackageDiagnosticCodes.OutOfBounds,
                "Either every position or no position must carry fractional coordinates.");
        }

        var positions = ImmutableArray.CreateBuilder<ModelPosition>(positionCount);
        for (var index = 0; index < positionCount; index++)
        {
            var position = structure.Positions[index];
            if (position.Vector4.Length != 4 || position.Vector4[3] != index ||
                position.Vector4[0] != 0 || position.Vector4[1] != 0 || position.Vector4[2] != 0)
            {
                throw new ResultsException(
                    PackageDiagnosticCodes.OutOfBounds,
                    $"Position {index} must have base encoding [0,0,0,{index}].");
            }

            if (position.SiteIndex >= structure.SiteCount)
            {
                throw new ResultsException(PackageDiagnosticCodes.OutOfBounds, $"Position {index} has an invalid site index.");
            }

            if (position.ParticleIds.Any(particleIndex => particleIndex >= particleCount))
            {
                throw new ResultsException(PackageDiagnosticCodes.OutOfBounds, $"Position {index} has an invalid particle id.");
            }

            Vector3D? fractional = null;
            if (position.Fractional is { } values)
            {
                if (values.Length != 3 || values.Any(static value => !double.IsFinite(value)))
                {
                    throw new ResultsException(
                        PackageDiagnosticCodes.OutOfBounds,
                        $"Position {index} fractional coordinates must be three finite values.");
                }

                fractional = new Vector3D(values[0], values[1], values[2]);
            }

            positions.Add(new ModelPosition(
                position.Vector4,
                checked((int)position.SiteIndex),
                position.Stable,
                position.ParticleIds,
                fractional));
        }

        var environmentCount = structure.PositionCount;
        var environments = ImmutableArray.CreateBuilder<ModelEnvironment>(checked((int)environmentCount));
        foreach (var environment in structure.Environments)
        {
            foreach (var pair in environment.Pairs)
            {
                if (pair.TargetPosition >= structure.PositionCount ||
                    pair.Offset is not { Length: 3 } ||
                    pair.EnergyId >= payload.Energy.PairTables.Length)
                {
                    throw new ResultsException(PackageDiagnosticCodes.OutOfBounds, "An environment pair link is out of range.");
                }
            }

            foreach (var cluster in environment.Clusters)
            {
                if (cluster.ClusterId >= payload.Energy.ClusterTables.Length)
                {
                    throw new ResultsException(PackageDiagnosticCodes.OutOfBounds, "An environment cluster link is out of range.");
                }
            }

            if (environment.UpdateParticleIds.Any(id => id >= particleCount))
            {
                throw new ResultsException(PackageDiagnosticCodes.OutOfBounds, "An environment update particle id is out of range.");
            }

            environments.Add(new ModelEnvironment(
                environment.SelectionParticleMask,
                environment.Pairs,
                environment.Clusters,
                environment.UpdateParticleIds));
        }

        ValidateTransitions(payload, particle.Count, positionCount, structure.StaticTrackersPerCell, structure.GlobalTrackerCount);
        var simulations = ImmutableArray.CreateBuilder<SimulationModel>(payload.Simulations.Length);
        for (var index = 0; index < payload.Simulations.Length; index++)
        {
            var simulation = payload.Simulations[index];
            if (simulation.Kind is not ("kmc" or "mmc"))
            {
                throw new ResultsException(PackageDiagnosticCodes.OutOfBounds, $"Simulation {index} has an invalid kind.");
            }

            if (simulation.JumpCollectionIds.Any(id => id >= payload.Transitions.JumpCollections.Length))
            {
                throw new ResultsException(PackageDiagnosticCodes.OutOfBounds, $"Simulation {index} has an invalid collection id.");
            }

            simulations.Add(new SimulationModel(simulation, index, jobSettings: null));
        }

        return new ParameterizedModel(
            payload.Signature,
            payload.ModelSignature,
            particleCount,
            particle.Charges,
            [.. particle.Symbols],
            particle.IsVacancy,
            cellVectors,
            positionCount,
            checked((int)structure.SiteCount),
            positions.ToImmutable(),
            environments.ToImmutable(),
            payload.Transitions,
            simulations.ToImmutable());
    }

    private static void ValidateTransitions(
        ModelPayload payload,
        uint particleCount,
        int positionCount,
        uint staticTrackersPerCell,
        uint globalTrackerCount)
    {
        var transitions = payload.Transitions;
        if (transitions.JumpCount.Length != positionCount * (int)particleCount ||
            transitions.StaticTrackerMapping.Length != positionCount * (int)particleCount ||
            transitions.GlobalTrackerMapping.Length != transitions.JumpCollections.Length * (int)particleCount)
        {
            throw new ResultsException(PackageDiagnosticCodes.OutOfBounds, "The transition mapping arrays have invalid lengths.");
        }

        if (transitions.JumpDirections.Any(direction =>
                direction.Path.Any(static node => node is not { Length: 4 }) ||
                direction.Movement.Any(static node => node is not { Length: 3 })))
        {
            throw new ResultsException(PackageDiagnosticCodes.OutOfBounds, "A jump direction has a malformed path or movement.");
        }

        if (transitions.JumpMapping.Any(id => id >= transitions.JumpDirections.Length))
        {
            throw new ResultsException(PackageDiagnosticCodes.OutOfBounds, "The jump mapping contains an out-of-range direction.");
        }

        var expectedStatic = checked((uint)(positionCount * ((int)particleCount - 1)));
        if (staticTrackersPerCell != expectedStatic)
        {
            throw new ResultsException(PackageDiagnosticCodes.OutOfBounds, "static_trackers_per_cell disagrees with the model dimensions.");
        }

        if (transitions.StaticTrackerMapping.Any(id => id < -1 || (id >= 0 && id >= staticTrackersPerCell)))
        {
            throw new ResultsException(PackageDiagnosticCodes.OutOfBounds, "The static tracker mapping is out of range.");
        }

        if (transitions.GlobalTrackerMapping.Any(id => id < -1 || (id >= 0 && id >= globalTrackerCount)))
        {
            throw new ResultsException(PackageDiagnosticCodes.OutOfBounds, "The global tracker mapping is out of range.");
        }
    }

    internal SimulationModel GetSimulation(int index, JobPayload jobSettings)
    {
        if (index < 0 || index >= Simulations.Length)
        {
            throw new ResultsException(PackageDiagnosticCodes.OutOfBounds, $"Job simulation_index {index} is out of range.");
        }

        var definition = Simulations[index];
        return new SimulationModel(definition.Payload, index, jobSettings);
    }

    private static double Determinant(ImmutableArray<Vector3D> vectors)
    {
        var a = vectors[0];
        var b = vectors[1];
        var c = vectors[2];
        return a.X * (b.Y * c.Z - b.Z * c.Y) -
               a.Y * (b.X * c.Z - b.Z * c.X) +
               a.Z * (b.X * c.Y - b.Y * c.X);
    }
}
