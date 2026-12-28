// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Numerics;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Geometry;
using Mocassin.Core.Model.Transitions;
using Mocassin.Rendering.Scenes;
using Mocassin.Symmetry.Geometry;
using Mocassin.Symmetry.Transitions;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Viewer.Scene;

/// <summary>
/// Transition-path expansion, periodic placement, and arrow/cylinder construction for <see cref="ViewerSceneBuilder"/>.
/// </summary>
internal partial class ViewerSceneBuilder
{
    private int AddTransitions(
        ProjectModel project,
        ViewerSceneSource source,
        StructureContext descriptor,
        CellGeometry geometry,
        RenderBox box,
        ViewerScenePresentation presentation,
        List<SceneNode> nodes,
        ref Bounds3 bounds,
        List<Diagnostic> diagnostics,
        List<string> warnings,
        CancellationToken cancellationToken)
    {
        if (!presentation.ShowTransitions)
        {
            return 0;
        }

        if (source is TransitionSceneSource transitionSource)
        {
            return AddTransitionPreview(project, transitionSource.Transition, transitionSource.Preview, transitionSource.Mode, transitionSource.SelectedPathIndices, geometry, box, presentation, nodes, ref bounds, warnings);
        }

        if (source is not ProjectSceneSource)
        {
            return 0;
        }

        var count = 0;
        foreach (var transition in project.KineticTransitions)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var preview = transitionPreviewService.TryCreatePreview(transition, project, 1, 1, 1, out var transitionDiagnostics);
            diagnostics.AddRange(transitionDiagnostics);
            if (preview is not null)
            {
                count += AddTransitionPreview(project, TransitionRef.From(transition.Id), preview, presentation.TransitionPathMode, presentation.SelectedPathIndices, geometry, box, presentation, nodes, ref bounds, warnings);
            }
        }

        foreach (var transition in project.MetropolisTransitions)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var preview = transitionPreviewService.TryCreatePreview(transition, project, 1, 1, 1, out var transitionDiagnostics);
            diagnostics.AddRange(transitionDiagnostics);
            if (preview is not null)
            {
                count += AddTransitionPreview(project, TransitionRef.From(transition.Id), preview, presentation.TransitionPathMode, presentation.SelectedPathIndices, geometry, box, presentation, nodes, ref bounds, warnings);
            }
        }

        return count;
    }

    private static int AddTransitionPreview(
        ProjectModel project,
        TransitionRef transition,
        TransitionPreview preview,
        TransitionPathMode mode,
        IReadOnlyList<int>? selectedPathIndices,
        CellGeometry geometry,
        RenderBox box,
        ViewerScenePresentation presentation,
        List<SceneNode> nodes,
        ref Bounds3 bounds,
        List<string> warnings)
    {
        var basePaths = new List<(IReadOnlyList<Fractional3> Points, int Index)>();
        if (mode == TransitionPathMode.None)
        {
            if (preview.ResolvedPath.Length > 0)
            {
                basePaths.Add((preview.ResolvedPath.Select(static item => item.CanonicalPosition).ToArray(), 0));
            }
            else if (preview.ReferencePath.Length > 0)
            {
                basePaths.Add((preview.ReferencePath, 0));
            }
        }
        else
        {
            var index = 0;
            foreach (var path in preview.ExpandedPaths)
            {
                if (!path.IsDefaultOrEmpty)
                {
                    basePaths.Add((path, index));
                }

                index++;
            }

            if (basePaths.Count == 0 && preview.ResolvedPath.Length > 0)
            {
                basePaths.Add((preview.ResolvedPath.Select(static item => item.CanonicalPosition).ToArray(), 0));
            }
        }

        var placements = mode is TransitionPathMode.Full or TransitionPathMode.FullWithClip
            ? TranslationPlacements(box, warnings, "Full transition placements")
            : new[] { (A: 0, B: 0, C: 0) };
        var chain = project.Chains.FirstOrDefault(candidate => candidate.Id.Value == FindChainId(project, transition));
        var selected = selectedPathIndices?.ToHashSet() ?? [];
        var domain = transition.Kind == TransitionKind.Kinetic ? "kineticTransition" : "metropolisTransition";
        var segmentCount = 0;
        foreach (var (basePath, pathIndex) in basePaths)
        {
            if (basePath.Count < 2)
            {
                continue;
            }

            var isSelected = selected.Contains(pathIndex);
            foreach (var (cellA, cellB, cellC) in placements)
            {
                for (var segment = 0; segment < basePath.Count - 1; segment++)
                {
                    var a = basePath[segment];
                    var b = basePath[segment + 1];
                    var startFractional = new Vector3(
                        (float)(a.A + cellA),
                        (float)(a.B + cellB),
                        (float)(a.C + cellC));
                    var endFractional = new Vector3(
                        (float)(b.A + cellA),
                        (float)(b.B + cellB),
                        (float)(b.C + cellC));
                    if (mode == TransitionPathMode.FullWithClip &&
                        !ClipSegmentToBox(startFractional, endFractional, box, out startFractional, out endFractional))
                    {
                        continue;
                    }

                    var start = Cartesian(geometry, new Fractional3(startFractional.X, startFractional.Y, startFractional.Z));
                    var end = Cartesian(geometry, new Fractional3(endFractional.X, endFractional.Y, endFractional.Z));
                    var delta = end - start;
                    var length = delta.Length();
                    if (length < 0.05f)
                    {
                        continue;
                    }

                    var direction = delta / length;
                    var trim = Math.Min(0.38f, length * 0.25f);
                    var trimmedStart = start + (direction * trim);
                    var trimmedEnd = end - (direction * trim);
                    var linker = chain is not null && segment < chain.Linkers.Length
                        ? chain.Linkers[segment]
                        : TransitionLinker.Dynamic;
                    var kind = linker == TransitionLinker.Dynamic ? SceneNodeKind.Arrow : SceneNodeKind.Bond;
                    var mesh = MeshFactory.Create(linker == TransitionLinker.Dynamic ? MeshKind.UnitArrow : MeshKind.UnitCylinder, presentation.Quality);
                    var color = isSelected
                        ? highlightColor
                        : linker == TransitionLinker.Dynamic ? new RenderColor(242, 153, 74) : new RenderColor(92, 182, 214);
                    var cellSuffix = cellA == 0 && cellB == 0 && cellC == 0
                        ? string.Empty
                        : string.Create(CultureInfo.InvariantCulture, $";cell:{cellA},{cellB},{cellC}");
                    var tag = new SceneTag(
                        domain,
                        transition.Id,
                        $"path:{pathIndex}",
                        string.Create(CultureInfo.InvariantCulture, $"segment:{segment};linker:{linker};selected:{isSelected}{cellSuffix}"));
                    nodes.Add(new SceneNode
                    {
                        NodeId = string.Create(
                            CultureInfo.InvariantCulture,
                            $"{domain}:{transition.Id}:path:{pathIndex}:cell:{cellA},{cellB},{cellC}:segment:{segment}"),
                        Kind = kind,
                        Transform = SegmentTransform(
                            trimmedStart,
                            trimmedEnd,
                            0.12f * (float)Math.Clamp(
                                linker == TransitionLinker.Dynamic ? presentation.ArrowThickness : presentation.BondRadius,
                                0.25,
                                4.0)),
                        Mesh = mesh,
                        Material = new Material(color, Roughness: 0.55f),
                        Tag = tag,
                        Category = "Transition",
                        Bounds = new Bounds3(Vector3.Min(trimmedStart, trimmedEnd), Vector3.Max(trimmedStart, trimmedEnd)),
                        IsPickable = true,
                    });
                    bounds = bounds.Include(trimmedStart);
                    bounds = bounds.Include(trimmedEnd);
                    segmentCount++;
                }
            }
        }

        return segmentCount;
    }

    private static (int A, int B, int C)[] TranslationPlacements(
        RenderBox box,
        List<string>? warnings = null,
        string context = "Periodic placements")
    {
        var rawMinA = (int)MathF.Floor(box.FractionalMin.X);
        var rawMaxA = (int)MathF.Ceiling(box.FractionalMax.X) - 1;
        var rawMinB = (int)MathF.Floor(box.FractionalMin.Y);
        var rawMaxB = (int)MathF.Ceiling(box.FractionalMax.Y) - 1;
        var rawMinC = (int)MathF.Floor(box.FractionalMin.Z);
        var rawMaxC = (int)MathF.Ceiling(box.FractionalMax.Z) - 1;
        var capped = rawMinA < -2 || rawMaxA > 2 || rawMinB < -2 || rawMaxB > 2 || rawMinC < -2 || rawMaxC > 2;
        if (capped && warnings is not null)
        {
            warnings.Add($"{context} were capped to the supported [-2,2] cell range.");
        }

        var minA = Math.Clamp(rawMinA, -2, 2);
        var maxA = Math.Clamp(rawMaxA, minA, 2);
        var minB = Math.Clamp(rawMinB, -2, 2);
        var maxB = Math.Clamp(rawMaxB, minB, 2);
        var minC = Math.Clamp(rawMinC, -2, 2);
        var maxC = Math.Clamp(rawMaxC, minC, 2);
        var placements = new List<(int A, int B, int C)>();
        for (var a = minA; a <= maxA; a++)
        {
            for (var b = minB; b <= maxB; b++)
            {
                for (var c = minC; c <= maxC; c++)
                {
                    placements.Add((a, b, c));
                }
            }
        }

        if (placements.Count == 0)
        {
            placements.Add((0, 0, 0));
        }

        return [.. placements];
    }

    private static bool ClipSegmentToBox(Vector3 start, Vector3 end, RenderBox box, out Vector3 clippedStart, out Vector3 clippedEnd)
    {
        var delta = end - start;
        var t0 = 0f;
        var t1 = 1f;
        if (!ClipAxis(start.X, delta.X, box.FractionalMin.X, box.FractionalMax.X, ref t0, ref t1) ||
            !ClipAxis(start.Y, delta.Y, box.FractionalMin.Y, box.FractionalMax.Y, ref t0, ref t1) ||
            !ClipAxis(start.Z, delta.Z, box.FractionalMin.Z, box.FractionalMax.Z, ref t0, ref t1) ||
            t0 > t1)
        {
            clippedStart = default;
            clippedEnd = default;
            return false;
        }

        clippedStart = start + (delta * t0);
        clippedEnd = start + (delta * t1);
        return true;
    }

    private static bool ClipAxis(float origin, float delta, float minimum, float maximum, ref float t0, ref float t1)
    {
        if (MathF.Abs(delta) < 1e-7f)
        {
            return origin >= minimum && origin <= maximum;
        }

        var a = (minimum - origin) / delta;
        var b = (maximum - origin) / delta;
        if (a > b)
        {
            (a, b) = (b, a);
        }

        t0 = MathF.Max(t0, a);
        t1 = MathF.Min(t1, b);
        return t0 <= t1;
    }

    private static Guid FindChainId(ProjectModel project, TransitionRef transition)
    {
        if (transition.Kind == TransitionKind.Kinetic)
        {
            var kinetic = project.KineticTransitions.FirstOrDefault(item => item.Id.Value == transition.Id);
            return kinetic?.ChainId.Value ?? Guid.Empty;
        }

        var metropolis = project.MetropolisTransitions.FirstOrDefault(item => item.Id.Value == transition.Id);
        return metropolis?.ChainId.Value ?? Guid.Empty;
    }
}
