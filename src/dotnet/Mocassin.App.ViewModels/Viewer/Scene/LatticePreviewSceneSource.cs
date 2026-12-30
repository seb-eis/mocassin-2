// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Diagnostics;
using Mocassin.Packages.Visualization;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Viewer.Scene;

/// <summary>
/// Lattice-preview occupancy source used by the Doping preview.
/// </summary>
/// <param name="Project">The immutable project snapshot.</param>
/// <param name="Snapshot">The compiled model snapshot, or null when compilation failed.</param>
/// <param name="Lattice">The resolved preview lattice, the default building-block snapshot on fallback, or null when model compilation failed.</param>
/// <param name="Diagnostics">Diagnostics from the snapshot generation.</param>
/// <param name="UsesDefaultOccupancy">Whether a requested preview occupancy failed and default geometry is shown.</param>
/// <param name="Warnings">Non-gating warnings from the snapshot generation.</param>
internal sealed record LatticePreviewSceneSource(
    ProjectModel Project,
    ViewerModelSnapshot? Snapshot,
    ViewerLatticeSnapshot? Lattice,
    ImmutableArray<Diagnostic> Diagnostics,
    bool UsesDefaultOccupancy = false,
    ImmutableArray<string> Warnings = default) : ViewerSceneSource;
