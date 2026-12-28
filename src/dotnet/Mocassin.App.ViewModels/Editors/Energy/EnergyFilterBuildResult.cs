// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Model.Energy;

namespace Mocassin.App.ViewModels.Editors.Energy;

/// <summary>
/// Builds the staged and effective filter lists together, preserving the staged indices of effective filters.
/// </summary>
/// <param name="Staged">All valid staged filters, including disabled rows.</param>
/// <param name="Effective">The enabled valid filters.</param>
/// <param name="EffectiveStagedIndices">The staged indices of the effective filters.</param>
internal sealed record EnergyFilterBuildResult(
    ImmutableArray<InteractionFilter> Staged,
    ImmutableArray<InteractionFilter> Effective,
    ImmutableArray<int> EffectiveStagedIndices);
