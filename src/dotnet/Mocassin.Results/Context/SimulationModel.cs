// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Contracts.Packages;
using Mocassin.Core.Model.Simulations;

namespace Mocassin.Results.Context;

/// <summary>
/// The compiled simulation encoding selected for a job, with its resolved job settings when available.
/// </summary>
public sealed class SimulationModel
{
    internal SimulationModel(SimulationPayload payload, int index, JobPayload? jobSettings)
    {
        Payload = payload;
        Id = payload.Id;
        Kind = payload.Kind == "mmc" ? SimulationKind.Mmc : SimulationKind.Kmc;
        SimulationIndex = index;
        JumpCollectionIds = payload.JumpCollectionIds;
        DefaultSettings = payload.DefaultSettings;
        TrackerModels = payload.TrackerModels;
        GlobalTrackerIndices = payload.TrackerModels.GlobalTrackerIndices;
        StaticTrackerIndices = payload.TrackerModels.StaticTrackerIndices;
        JobSettings = jobSettings;
    }

    internal SimulationPayload Payload { get; }

    /// <summary>Gets the stable simulation id.</summary>
    public string Id { get; }

    /// <summary>Gets the simulation kind.</summary>
    public SimulationKind Kind { get; }

    /// <summary>Gets the simulation index in the model payload.</summary>
    public int SimulationIndex { get; }

    /// <summary>Gets the active compiled collection indices.</summary>
    public ImmutableArray<uint> JumpCollectionIds { get; }

    /// <summary>Gets the active global tracker indices.</summary>
    public ImmutableArray<uint> GlobalTrackerIndices { get; }

    /// <summary>Gets the active static tracker indices.</summary>
    public ImmutableArray<uint> StaticTrackerIndices { get; }

    /// <summary>Gets the compiled default settings.</summary>
    public SimulationSettingsPayload DefaultSettings { get; }

    /// <summary>Gets the compiled tracker model index lists.</summary>
    public TrackerModelPayload TrackerModels { get; }

    /// <summary>Gets the resolved job payload for a job context; null for model-level entries.</summary>
    public JobPayload? JobSettings { get; }
}
