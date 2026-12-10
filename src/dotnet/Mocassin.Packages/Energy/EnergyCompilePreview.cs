// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Diagnostics;

namespace Mocassin.Packages.Energy;

/// <summary>
/// The compiled-model summary returned by the explicit energy compile preview.
/// </summary>
/// <param name="ModelSignature">The successful compiler signature, or <see langword="null"/> on failure.</param>
/// <param name="StablePositionCount">The compiled stable P1 position count.</param>
/// <param name="PairGeometryCount">The compiled directed pair-geometry count.</param>
/// <param name="PairTableCount">The compiled shared pair-table count.</param>
/// <param name="ClusterTableCount">The compiled cluster-table count.</param>
/// <param name="ClusterOccupationCount">The compiled canonical cluster-occupation count.</param>
/// <param name="RuleCount">The compiled transition rule count.</param>
/// <param name="CollectionCount">The compiled transition collection count.</param>
/// <param name="SimulationCount">The compiled simulation count.</param>
/// <param name="Diagnostics">The validation and compiler diagnostics.</param>
public sealed record EnergyCompilePreview(
    string? ModelSignature,
    long StablePositionCount,
    int PairGeometryCount,
    int PairTableCount,
    int ClusterTableCount,
    int ClusterOccupationCount,
    int RuleCount,
    int CollectionCount,
    int SimulationCount,
    ImmutableArray<Diagnostic> Diagnostics);
