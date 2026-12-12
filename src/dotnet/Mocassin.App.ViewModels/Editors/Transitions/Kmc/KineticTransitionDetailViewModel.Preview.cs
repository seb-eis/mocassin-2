// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Geometry;
using Mocassin.Core.Model.Transitions;
using Mocassin.Symmetry.Geometry;
using Mocassin.Symmetry.Transitions;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Transitions.Kmc;

/// <summary>
/// Preview half of the KMC detail: shared resolver stability, advisory counts, and the 2D projection.
/// </summary>
internal sealed partial class KineticTransitionDetailViewModel
{
    /// <summary>
    /// Recomputes the preview immediately. Tests use this instead of waiting for the debounce.
    /// </summary>
    public void RefreshPreviewNow()
    {
        if (!TryBuildTransition(out var transition))
        {
            ClearPreview("Complete the path to see the resolved preview.");
            return;
        }

        ApplyPreview(ComputePreview(project, transition));
    }

    private void SchedulePreview()
    {
        if (!TryBuildTransition(out var transition))
        {
            ClearPreview("Complete the path to see the resolved preview.");
            return;
        }

        var snapshot = project;
        if (previewScheduler is null)
        {
            ApplyPreview(ComputePreview(snapshot, transition));
            return;
        }

        previewScheduler.Schedule(
            () => ComputePreview(snapshot, transition),
            ApplyPreview);
    }

    private PreviewComputation ComputePreview(ProjectModel snapshot, KineticTransition transition)
    {
        var candidate = BuildCandidateProject(snapshot, transition);
        var path = transition.ReferencePath.IsDefault
            ? ImmutableArray<Fractional3>.Empty
            : transition.ReferencePath;
        var aligned = new ResolvedPathPosition?[path.Length];
        var resolved = ImmutableArray.CreateBuilder<ResolvedPathPosition>();
        var diagnostics = new List<Diagnostic>();
        if (TransitionPathResolver.TryCreate(snapshot.Structure, null, out var resolver, out _) && resolver is not null)
        {
            for (var index = 0; index < path.Length; index++)
            {
                if (resolver.TryResolvePoint(path[index], out var position, out var pointDiagnostics) &&
                    position is not null)
                {
                    aligned[index] = position;
                    resolved.Add(position);
                }
                else
                {
                    diagnostics.AddRange(pointDiagnostics);
                }
            }
        }

        var preview = previewService.TryCreatePreview(transition, candidate, 1, 1, 1, out var previewDiagnostics);
        diagnostics.AddRange(previewDiagnostics);
        if (preview is not null && preview.ResolvedPath.Length == path.Length)
        {
            for (var index = 0; index < preview.ResolvedPath.Length; index++)
            {
                aligned[index] = preview.ResolvedPath[index];
            }

            resolved.Clear();
            resolved.AddRange(preview.ResolvedPath);
        }

        return new PreviewComputation(
            snapshot,
            [.. aligned],
            resolved.ToImmutable(),
            preview,
            diagnostics.Distinct().OrderBy(static diagnostic => diagnostic.Code, StringComparer.Ordinal).ToImmutableArray());
    }

    private void ApplyPreview(PreviewComputation computation)
    {
        if (!ReferenceEquals(computation.Project, project))
        {
            return;
        }

        for (var index = 0; index < Points.Count; index++)
        {
            Points[index].SetResolved(
                index < computation.Aligned.Length ? computation.Aligned[index] : null);
        }

        resolvedPositions = computation.ResolvedPath;
        currentPreview = computation.Preview;
        ExpandedPathCount = computation.Preview?.ExpandedPaths.Length ?? 0;
        ExpectedRuleCount = computation.Preview?.ExpectedRuleCount ?? 0;
        StabilitySummary = KineticTransitionRules.StabilitySummary(resolvedPositions);
        PreviewStatus = computation.Preview is not null
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"Advisory preview: {computation.Preview.ExpandedPaths.Length} expanded path(s); " +
                $"{computation.Preview.ExpectedRuleCount} expected rule(s) before conservation filtering.")
            : computation.Diagnostics.FirstOrDefault(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                is { } error
                ? $"{error.Code}: {error.Message}"
                : "Preview unavailable.";
        RebuildProjection();
        RefreshSummary();
        OnPropertyChanged(nameof(PathLength));
        OnPropertyChanged(nameof(ProjectionPoints));
        OnPropertyChanged(nameof(ExpandedPathCountText));
        OnPropertyChanged(nameof(ExpectedRuleCountText));
    }

    private void ClearPreview(string status)
    {
        foreach (var point in Points)
        {
            point.SetResolved(null);
        }

        resolvedPositions = [];
        currentPreview = null;
        ExpandedPathCount = 0;
        ExpectedRuleCount = 0;
        StabilitySummary = "—";
        PreviewStatus = status;
        RebuildProjection();
        RefreshSummary();
        OnPropertyChanged(nameof(ProjectionPoints));
    }

    private void RefreshSummary() =>
        Summary.Update(
            CurrentChain,
            currentPreview,
            ReversePicker.Selected is not null,
            validationDiagnostics,
            HasPointError || HasPathError || HasNameError || HasChainError || HasReverseError);

    private void RebuildProjection()
    {
        ProjectionPoints.Clear();
        if (!CellGeometry.TryCreate(project.Structure.Cell, out var geometry, out _) ||
            geometry is null ||
            resolvedPositions.IsDefaultOrEmpty)
        {
            OnPropertyChanged(nameof(HasProjection));
            return;
        }

        foreach (var point in KineticPathProjectionBuilder.Build(
                     resolvedPositions,
                     geometry,
                     ReferenceSites(),
                     SelectedPlane))
        {
            ProjectionPoints.Add(point);
        }

        OnPropertyChanged(nameof(HasProjection));
    }

    private sealed record PreviewComputation(
        ProjectModel Project,
        ImmutableArray<ResolvedPathPosition?> Aligned,
        ImmutableArray<ResolvedPathPosition> ResolvedPath,
        TransitionPreview? Preview,
        ImmutableArray<Diagnostic> Diagnostics);
}
