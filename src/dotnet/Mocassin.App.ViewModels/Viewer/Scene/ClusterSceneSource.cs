// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Model.Energy;
using Mocassin.Symmetry.Energy;
using Mocassin.Symmetry.Structure;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Viewer.Scene;

/// <summary>
/// Cluster preview source using the editor's already-computed geometry preview.
/// </summary>
/// <param name="Project">The immutable snapshot used to compute the preview.</param>
/// <param name="Structure">The supplied structure preview.</param>
/// <param name="Preview">The supplied cluster geometry preview.</param>
/// <param name="ClusterId">The authored or draft cluster id.</param>
/// <param name="SelectedOffsetIndex">The selected offset index, if any.</param>
internal sealed record ClusterSceneSource(
    ProjectModel Project,
    StructurePreview Structure,
    ClusterGeometryPreview Preview,
    Guid? ClusterId,
    int? SelectedOffsetIndex) : ViewerSceneSource;

/// <summary>
/// Radial-shell preview source using the editor's already-computed shell.
/// </summary>
/// <param name="Project">The immutable snapshot used to compute the shell.</param>
/// <param name="Structure">The supplied structure preview.</param>
/// <param name="Shell">The supplied neighbour shell.</param>
/// <param name="CutoffAngstrom">The cutoff in ångström.</param>
/// <param name="EffectiveFilters">The effective environment filters.</param>
/// <param name="EffectiveFilterStagedIndices">The staged-list indices of the effective filters.</param>
/// <param name="SelectedFilterIndex">The selected staged filter index, if any.</param>
internal sealed record EnergyShellSceneSource(
    ProjectModel Project,
    StructurePreview Structure,
    EnergyNeighbourShell Shell,
    double CutoffAngstrom,
    IReadOnlyList<InteractionFilter> EffectiveFilters,
    ImmutableArray<int> EffectiveFilterStagedIndices,
    int? SelectedFilterIndex) : ViewerSceneSource;
