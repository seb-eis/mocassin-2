// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Model.Structure;
using Mocassin.Symmetry.Structure;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Viewer.Scene;

/// <summary>
/// Candidate structure preview source for the Sites editor.
/// </summary>
/// <param name="PreviewProject">The exact project snapshot used to compute <paramref name="Preview"/>.</param>
/// <param name="Structure">The candidate structure.</param>
/// <param name="Preview">The supplied candidate structure preview.</param>
/// <param name="Sites">Candidate site descriptors in reference-index order.</param>
/// <param name="SelectedSiteId">The local selected candidate site, if any.</param>
/// <param name="HighlightedPositionPs">The candidate orbit positions to highlight.</param>
internal sealed record StructureSceneSource(
    ProjectModel PreviewProject,
    StructureModel Structure,
    StructurePreview Preview,
    ImmutableArray<StructureSceneSite> Sites,
    Guid? SelectedSiteId,
    IReadOnlySet<int> HighlightedPositionPs) : ViewerSceneSource;
