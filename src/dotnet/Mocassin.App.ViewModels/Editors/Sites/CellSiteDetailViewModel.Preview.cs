// SPDX-License-Identifier: MIT
using System.Collections.Immutable;
using Mocassin.App.ViewModels.Viewer.Scene;
using Mocassin.Core.Model.Structure;
using Mocassin.Rendering.Scenes;
using Mocassin.Symmetry.Structure;

namespace Mocassin.App.ViewModels.Editors.Sites;

/// <summary>
/// P1 preview construction for <see cref="CellSiteDetailViewModel"/>: orbit rows, whole-structure rows, and the
/// deterministic 2D projection. The rows carry positions and canonical indices only; no operation label (M-1).
/// </summary>
internal sealed partial class CellSiteDetailViewModel
{
    private StructurePreview? TryCreatePreview(StructureModel structure) =>
        previewService.TryCreatePreview(structure, 1, 1, 1, out _);

    private int SiteIndex()
    {
        var sites = project.Structure.Sites;
        if (IsNew)
        {
            return sites.IsDefault ? 0 : sites.Length;
        }

        for (var index = 0; index < sites.Length; index++)
        {
            if (sites[index].Id.Value == ObjectId)
            {
                return index;
            }
        }

        return -1;
    }

    private void RebuildOrbitRows()
    {
        OrbitRows.Clear();
        var preview = candidatePreview ?? (IsNew ? null : currentPreview);
        var index = SiteIndex();
        if (preview is null || index < 0 || index >= preview.Orbits.Length)
        {
            OrbitSize = 0;
            Multiplicity = 0;
            CartesianText = "—";
            return;
        }

        var orbit = preview.Orbits[index];
        OrbitSize = orbit.Positions.Length;
        Multiplicity = orbit.Multiplicity;
        for (var member = 0; member < orbit.Positions.Length; member++)
        {
            var p = orbit.PositionIndices[member];
            OrbitRows.Add(new SiteOrbitRowViewModel(
                p,
                preview.PositionList[p].OrbitMemberIndex,
                FormatFractional(orbit.Positions[member]),
                FormatCartesian(preview.CartesianPositions[p])));
        }

        var representative = orbit.PositionIndices.Length > 0 ? orbit.PositionIndices[0] : -1;
        CartesianText = representative >= 0
            ? FormatCartesian(preview.CartesianPositions[representative])
            : "—";
    }

    private void RebuildWholeStructureRows()
    {
        WholeStructureRows.Clear();
        var preview = candidatePreview ?? currentPreview;
        if (preview is null)
        {
            return;
        }

        var sites = previewSites.IsDefault ? ImmutableArray<CellSite>.Empty : previewSites;
        foreach (var position in preview.PositionList)
        {
            var siteName = position.ReferenceSiteIndex >= 0 && position.ReferenceSiteIndex < sites.Length
                ? sites[position.ReferenceSiteIndex].Name
                : string.Empty;
            var stability = position.ReferenceSiteIndex >= 0 && position.ReferenceSiteIndex < sites.Length
                ? sites[position.ReferenceSiteIndex].Stability
                : SiteStability.Stable;
            WholeStructureRows.Add(new SiteWholeStructureRowViewModel(
                position.P,
                FormatFractional(position.Fractional),
                FormatCartesian(preview.CartesianPositions[position.P]),
                siteName,
                stability));
        }
    }

    private void RebuildEmbeddedPreview()
    {
        var candidate = candidatePreview;
        var preview = candidate ?? currentPreview;
        if (preview is null || preview.PositionList.IsDefaultOrEmpty)
        {
            EmbeddedViewer.LoadNow(null);
            OnPropertyChanged(nameof(ProjectionHelpText));
            return;
        }

        var useCandidate = candidate is not null;
        var sites = useCandidate
            ? (previewSites.IsDefault ? ImmutableArray<CellSite>.Empty : previewSites)
            : project.Structure.Sites;
        var structure = useCandidate
            ? project.Structure with { Sites = sites }
            : project.Structure;
        var previewProject = useCandidate
            ? project with { Model = project.Model with { Structure = structure } }
            : project;
        var descriptors = ImmutableArray.CreateBuilder<StructureSceneSite>();
        for (var index = 0; index < sites.Length; index++)
        {
            var site = sites[index];
            var positions = index < preview.Orbits.Length
                ? preview.Orbits[index].PositionIndices
                : ImmutableArray<int>.Empty;
            descriptors.Add(new StructureSceneSite(
                site.Id,
                site.Name,
                index,
                site.Fractional,
                site.Stability,
                site.ParticleSetId,
                positions));
        }

        var selectedIndex = IsNew
            ? sites.Length - 1
            : sites.Select((site, index) => (site, index))
                .FirstOrDefault(item => item.site.Id.Value == ObjectId).index;
        Guid? selectedId = selectedIndex >= 0 && selectedIndex < sites.Length
            ? sites[selectedIndex].Id.Value
            : null;
        var highlighted = selectedIndex >= 0 && selectedIndex < preview.Orbits.Length
            ? preview.Orbits[selectedIndex].PositionIndices.ToHashSet()
            : [];
        var source = new StructureSceneSource(
            previewProject,
            structure,
            preview,
            descriptors.ToImmutable(),
            selectedId,
            highlighted);
        SceneTag? selectedTag = selectedId is { } id
            ? new SceneTag("cellSite", id, id.ToString("D"), "candidate")
            : null;
        var presentation = ViewerScenePresentation.Embedded with
        {
            ShowTransitions = false,
            ShowPairs = false,
            ShowClusters = false,
            ShowLabels = false,
            ShowIndices = false,
            ShowAxes = false,
            ShowScaleBar = false,
            Quality = 0,
            StyleOverrides = Mocassin.App.ViewModels.Viewer.Settings.ViewerStyleResolver.FromProject(previewProject),
            Background = Mocassin.App.ViewModels.Viewer.Settings.ViewerStyleResolver.ResolveBackground(previewProject.ViewSettings.Background),
        };
        EmbeddedViewer.LoadNow(new ViewerSceneRequest(source, presentation, selectedTag));
        OnPropertyChanged(nameof(ProjectionHelpText));
        OnPropertyChanged(nameof(EmbeddedViewer));
    }

    private void OnPreviewTagSelected(SceneTag? tag)
    {
        if (tag is null || !string.Equals(tag.Domain, "cellSite", StringComparison.Ordinal))
        {
            return;
        }

        var p = tag.Location?.PositionP;
        if (p is not { } position)
        {
            return;
        }

        SelectedOrbitRow = OrbitRows.FirstOrDefault(row => row.P == position);
        SelectedWholeStructureRow = WholeStructureRows.FirstOrDefault(row => row.P == position);
    }
}
