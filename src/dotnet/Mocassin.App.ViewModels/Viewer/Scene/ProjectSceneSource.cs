// SPDX-License-Identifier: MIT

using Mocassin.Packages.Visualization;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Viewer.Scene;

/// <summary>
/// Full-viewer source built from a project snapshot and selected occupancy/overlay.
/// </summary>
/// <param name="Project">The immutable project snapshot.</param>
/// <param name="Occupancy">The requested occupancy source.</param>
/// <param name="ParameterizationTemplateId">The selected parameterization template, if any.</param>
/// <param name="Overlay">The energy-overlay presentation options.</param>
internal sealed record ProjectSceneSource(
    ProjectModel Project,
    ViewerOccupancyRequest Occupancy,
    Guid? ParameterizationTemplateId,
    ViewerEnergyOverlayOptions Overlay) : ViewerSceneSource;
