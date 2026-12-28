using System.Globalization;
// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Geometry;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Energy;
using Mocassin.Core.Model.Structure;
using Mocassin.Symmetry.Energy;
using Mocassin.Symmetry.Structure;
using Mocassin.App.ViewModels.Viewer.Scene;
using Mocassin.Rendering.Scenes;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Energy.Clusters;

/// <summary>
/// Preview, permutation, and candidate-model half of the cluster detail.
/// </summary>
internal sealed partial class ClusterDetailViewModel
{
    private void SchedulePreview()
    {
        if (loading || disposed)
        {
            return;
        }

        if (previewScheduler is null)
        {
            RefreshPreviewNow();
        }
        else
        {
            previewScheduler.Schedule(
                () =>
                {
                    if (!TryGetCenterSite(out var center) || !TryBuildOffsets(out var offsets))
                    {
                        return null;
                    }

                    var candidate = BuildCandidateProject(project, offsets, center.Id);
                    var preview = geometryService.TryPreviewOffsets(
                        candidate.Model,
                        center.Id,
                        offsets,
                        out var geometryDiagnostics);
                    var cost = previewService.TryCreatePreview(candidate.Model, 1, 1, 1, out var costDiagnostics);
                    return new ClusterPreviewSnapshot(preview, center, geometryDiagnostics, cost, costDiagnostics);
                },
                snapshot => ApplySnapshot(snapshot));
        }
    }

    private void ApplySnapshot(ClusterPreviewSnapshot? snapshot)
    {
        if (snapshot is null || disposed)
        {
            ResetPreview("Preview unavailable: the centre or offset fields are incomplete.");
            return;
        }

        UpdateRows(snapshot.Preview, snapshot.Center);
        RebuildEmbeddedPreview(project, snapshot.Preview);
        var clusterCost = snapshot.Cost?.ClusterCosts.IsDefault == false
            ? snapshot.Cost.ClusterCosts.FirstOrDefault(item => item.ClusterId.Value == ObjectId)
            : null;
        HasPermutationPreview = clusterCost is not null;
        RawPermutationCount = clusterCost?.RawPermutationCount ?? 0;
        UniquePermutationCount = clusterCost?.UniquePermutationCount ?? 0;
        EstimatedBytes = clusterCost?.EstimatedBytes ?? 0;
        var diagnostics = snapshot.GeometryDiagnostics
            .Concat(snapshot.CostDiagnostics)
            .Distinct()
            .ToImmutableArray();
        DiagnosticsText = diagnostics.IsDefaultOrEmpty
            ? string.Empty
            : string.Join("\n", diagnostics.Select(static diagnostic => $"{diagnostic.Code}: {diagnostic.Message}"));
        hasDiagnostics = !diagnostics.IsDefaultOrEmpty;
        OnPropertyChanged(nameof(HasDiagnostics));
        PreviewStatus = snapshot.Cost is null ? "Preview unavailable." : "Permutation preview ready.";
        PermutationWarning = clusterCost is null
            ? null
            : clusterCost.RawPermutationCount > EnergyLimits.ClusterPermutationsWarning
                ? "Too large; reduce offsets, shrink the occupation sets, or shorten the environment."
                : null;
        OnPropertyChanged(nameof(CanApply));
        ApplyCommand.NotifyCanExecuteChanged();
    }

    private void UpdateRows(ClusterGeometryPreview? preview, CellSite center)
    {
        if (preview is null)
        {
            foreach (var row in OffsetRows)
            {
                row.ClearPreview("Preview unavailable.");
            }

            return;
        }

        var names = SiteNames();
        for (var i = 0; i < OffsetRows.Count && i < preview.Points.Length; i++)
        {
            var point = preview.Points[i];
            OffsetRows[i].ApplyPreview(
                point,
                point.SiteId is { } siteId ? names.GetValueOrDefault(siteId.Value, siteId.Value.ToString("D")) : null);
        }
    }

    private void ResetPreview(string message)
    {
        EmbeddedViewer.LoadNow(null);
        PreviewSummary = new ClusterPreviewSummary(message, false);
        OnPropertyChanged(nameof(PreviewSummary));
        OnPropertyChanged(nameof(PreviewSummaryText));
        HasPermutationPreview = false;
        PreviewStatus = message;
        RawPermutationCount = 0;
        UniquePermutationCount = 0;
        EstimatedBytes = 0;
        foreach (var row in OffsetRows)
        {
            row.ClearPreview(message);
        }
    }

    private void RebuildEmbeddedPreview(ProjectModel snapshot, ClusterGeometryPreview? preview)
    {
        if (preview is null)
        {
            EmbeddedViewer.LoadNow(null);
            PreviewSummary = ClusterPreviewSummary.Empty;
            OnPropertyChanged(nameof(PreviewSummary));
            OnPropertyChanged(nameof(PreviewSummaryText));
            return;
        }

        var structurePreview = new StructurePreviewService().TryCreatePreview(snapshot.Structure, 1, 1, 1, out _);
        if (structurePreview is null)
        {
            EmbeddedViewer.LoadNow(null);
            return;
        }

        var source = new ClusterSceneSource(
            snapshot,
            structurePreview,
            preview,
            ObjectId,
            SelectedOffsetRow?.Index);
        var presentation = ViewerScenePresentation.Embedded with
        {
            ShowCell = true,
            ShowAtoms = true,
            ShowTransitions = false,
            ShowPairs = false,
            ShowClusters = true,
            Quality = 0,
            StyleOverrides = Mocassin.App.ViewModels.Viewer.Settings.ViewerStyleResolver.FromProject(snapshot),
            Background = Mocassin.App.ViewModels.Viewer.Settings.ViewerStyleResolver.ResolveBackground(snapshot.ViewSettings.Background),
        };
        SceneTag selectedTag = SelectedOffsetRow is { } row
            ? new SceneTag("cluster", ObjectId, string.Empty, string.Create(CultureInfo.InvariantCulture, $"offset:{row.Index}"))
            : new SceneTag("cluster", ObjectId, string.Empty, "centre");
        EmbeddedViewer.LoadNow(new ViewerSceneRequest(source, presentation, selectedTag));
        var summary = EmbeddedViewer.Result?.SummaryText ?? "No cluster geometry to preview.";
        PreviewSummary = new ClusterPreviewSummary(summary, preview.Points.Length > 0);
        OnPropertyChanged(nameof(PreviewSummary));
        OnPropertyChanged(nameof(PreviewSummaryText));
    }

    private void OnPreviewTagSelected(SceneTag? tag)
    {
        if (tag is null || !string.Equals(tag.Domain, "cluster", StringComparison.Ordinal))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(tag.Detail) || string.Equals(tag.Detail, "centre", StringComparison.Ordinal))
        {
            return;
        }

        if (tag.Detail.StartsWith("offset:", StringComparison.Ordinal) &&
            int.TryParse(tag.Detail["offset:".Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var index))
        {
            var row = OffsetRows.FirstOrDefault(candidate => candidate.Index == index);
            if (row is not null)
            {
                SelectedOffsetRow = row;
            }
        }
    }

    private void RefreshTemplateUsage()
    {
        var templates = project.Parameterizations.IsDefault ? [] : project.Parameterizations;
        var matching = templates
            .Where(template => (template.GroupSets.IsDefault ? [] : template.GroupSets)
                .Any(group => group.ClusterId.Value == ObjectId))
            .Select(static template => template.Name)
            .ToArray();
        HasTemplateUsage = matching.Length > 0;
        TemplateUsageText = matching.Length == 0
            ? "Not used by a parameterization template."
            : $"Used by {matching.Length} parameterization template(s): {string.Join(", ", matching)}.";
    }

    private bool TryGetCenterSite(out CellSite site)
    {
        site = default!;
        if (centerSite is not { } option || project.Structure.Sites.IsDefault)
        {
            return false;
        }

        var found = project.Structure.Sites.FirstOrDefault(candidate => candidate.Id == option.Value);
        if (found is null)
        {
            return false;
        }

        site = found;
        return true;
    }

    private bool TryBuildOffsets(out ImmutableArray<Fractional3> offsets)
    {
        var builder = ImmutableArray.CreateBuilder<Fractional3>(OffsetRows.Count);
        foreach (var row in OffsetRows)
        {
            if (!row.TryGetOffset(out var offset, out _))
            {
                offsets = [];
                return false;
            }

            builder.Add(offset);
        }

        offsets = builder.ToImmutable();
        return true;
    }

    private ProjectModel BuildCandidateProject(ProjectModel snapshot, ImmutableArray<Fractional3> offsets, CellSiteId centerId)
    {
        var cluster = new Cluster(ClusterId.Create(ObjectId), Name, centerId, offsets);
        var clusters = snapshot.Model.Clusters.IsDefault ? [] : snapshot.Model.Clusters;
        if (clusters.Any(candidate => candidate.Id.Value == ObjectId))
        {
            return snapshot with
            {
                Model = snapshot.Model with
                {
                    Clusters = clusters.Select(candidate => candidate.Id.Value == ObjectId ? cluster : candidate).ToImmutableArray(),
                },
            };
        }

        return snapshot with
        {
            Model = snapshot.Model with { Clusters = [.. clusters, cluster] },
        };
    }

    private Dictionary<Guid, string> SiteNames() =>
        project.Structure.Sites.IsDefault
            ? new Dictionary<Guid, string>()
            : project.Structure.Sites.ToDictionary(static site => site.Id.Value, static site => site.Name);

    private static UnstableEnvironment? FindEnvironment(ProjectModel project, CellSiteId siteId) =>
        project.Model.UnstableEnvironments.IsDefault
            ? null
            : project.Model.UnstableEnvironments.FirstOrDefault(environment => environment.SiteId == siteId);

}
