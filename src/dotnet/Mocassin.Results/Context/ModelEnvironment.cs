// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Contracts.Packages;

namespace Mocassin.Results.Context;

/// <summary>
/// One validated interaction environment of a package model.
/// </summary>
public sealed class ModelEnvironment
{
    internal ModelEnvironment(
        ulong selectionParticleMask,
        ImmutableArray<PairLinkPayload> pairs,
        ImmutableArray<ClusterLinkPayload> clusters,
        ImmutableArray<byte> updateParticleIds)
    {
        SelectionParticleMask = selectionParticleMask;
        Pairs = pairs;
        Clusters = clusters;
        UpdateParticleIds = updateParticleIds;
    }

    /// <summary>Gets the selectable compiled particle mask.</summary>
    public ulong SelectionParticleMask { get; }

    /// <summary>Gets the periodic pair links.</summary>
    public ImmutableArray<PairLinkPayload> Pairs { get; }

    /// <summary>Gets the cluster links.</summary>
    public ImmutableArray<ClusterLinkPayload> Clusters { get; }

    /// <summary>Gets the compiled particle indices updated through this environment.</summary>
    public ImmutableArray<byte> UpdateParticleIds { get; }
}
