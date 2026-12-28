// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using Mocassin.App.ViewModels.Viewer.Scene.Cache;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Geometry;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Structure;
using Mocassin.Packages.Visualization;
using Mocassin.Rendering.Scenes;
using Mocassin.Symmetry.Energy;
using Mocassin.Symmetry.Geometry;
using Mocassin.Symmetry.Structure;
using Mocassin.Symmetry.Transitions;
using ProjectModel = Mocassin.Core.Project.Project;
using RenderScene = Mocassin.Rendering.Scenes.Scene;

namespace Mocassin.App.ViewModels.Viewer.Scene;

/// <summary>
/// Pure deterministic builder from typed editor/viewer sources into the backend-independent scene graph.
/// </summary>
/// <remarks>
/// Builds never mutate the project or preview inputs and perform no rendering. They apply render-box clipping in
/// fractional cell coordinates, expand occupancy/transition placements deterministically, cap periodic transition
/// placements with warnings, and return immutable scenes plus stable diagnostics, warnings, counts, cache keys,
/// and accessible summaries. Cancellation is observed between major stages.
/// </remarks>
internal partial class ViewerSceneBuilder
{
    private readonly ViewerModelService modelService;
    private readonly IStructurePreviewService structurePreviewService;
    private readonly ITransitionPreviewService transitionPreviewService;
    private readonly IEnergyGeometryPreviewService energyGeometryPreviewService;

    /// <summary>
    /// Initializes the scene builder.
    /// </summary>
    public ViewerSceneBuilder(
        ViewerModelService? modelService = null,
        IStructurePreviewService? structurePreviewService = null,
        ITransitionPreviewService? transitionPreviewService = null,
        IEnergyGeometryPreviewService? energyGeometryPreviewService = null)
    {
        this.modelService = modelService ?? new ViewerModelService();
        this.structurePreviewService = structurePreviewService ?? new StructurePreviewService();
        this.transitionPreviewService = transitionPreviewService ?? new TransitionPreviewService();
        this.energyGeometryPreviewService = energyGeometryPreviewService ?? new EnergyGeometryPreviewService();
    }

    /// <summary>
    /// Builds a scene synchronously.
    /// </summary>
    /// <param name="request">The typed source, presentation options, and optional selection target.</param>
    /// <param name="cancellationToken">The cancellation token observed between build stages.</param>
    /// <returns>
    /// The immutable scene result. Invalid project geometry, a missing project snapshot, or missing structure
    /// preview returns an empty result with diagnostics/warnings instead of throwing.
    /// </returns>
    public virtual ViewerSceneResult Build(ViewerSceneRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Source);
        ArgumentNullException.ThrowIfNull(request.Presentation);
        cancellationToken.ThrowIfCancellationRequested();

        var diagnostics = new List<Diagnostic>();
        var warnings = new List<string>();
        var source = request.Source;
        var presentation = request.Presentation;
        var project = ProjectOf(source);
        if (project is null)
        {
            return ViewerSceneResult.Empty("The scene source has no project snapshot.");
        }

        if (!TryGetCellGeometry(project, diagnostics, out var geometry) || geometry is null)
        {
            return ViewerSceneResult.Empty("The cell geometry is invalid.", [.. diagnostics]);
        }

        cancellationToken.ThrowIfCancellationRequested();
        ViewerModelSnapshot? snapshot = null;
        ViewerLatticeSnapshot? lattice = null;
        ViewerEnergySnapshot? energy = null;
        var usesDefault = false;
        var sourceKey = SourceKey(request);
        switch (source)
        {
            case ProjectSceneSource projectSource:
                {
                    var result = modelService.Create(
                        new ViewerModelRequest(
                            projectSource.Project,
                            projectSource.ParameterizationTemplateId,
                            projectSource.Occupancy),
                        cancellationToken);
                    diagnostics.AddRange(result.Diagnostics);
                    warnings.AddRange(result.Warnings);
                    snapshot = result.Snapshot;
                    lattice = result.Lattice;
                    energy = result.Energy;
                    usesDefault = result.UsesDefaultOccupancy;
                    break;
                }
            case LatticePreviewSceneSource latticeSource:
                snapshot = latticeSource.Snapshot;
                lattice = latticeSource.Lattice;
                diagnostics.AddRange(latticeSource.Diagnostics);
                if (!latticeSource.Warnings.IsDefaultOrEmpty)
                {
                    warnings.AddRange(latticeSource.Warnings);
                }

                usesDefault = latticeSource.UsesDefaultOccupancy ||
                    (latticeSource.Lattice is null && !string.IsNullOrWhiteSpace(latticeSource.Snapshot?.ModelHash));
                break;
        }

        var descriptor = BuildStructureContext(project, source, geometry, snapshot, diagnostics, cancellationToken);
        if (descriptor.Preview is null)
        {
            return ViewerSceneResult.Empty(
                "No structure preview is available.",
                [.. diagnostics],
                warnings);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var nodes = new List<SceneNode>();
        var labels = new List<SceneLabel>();
        var bounds = Bounds3.Empty;
        var box = CreateRenderBox(project, presentation, geometry);
        var styleOverrides = presentation.StyleOverrides ?? ViewerStyleOverrides.Empty;
        var (atoms, sites) = BuildAtomsAndCell(
            project,
            source,
            descriptor,
            snapshot,
            lattice,
            energy,
            geometry,
            box,
            presentation,
            nodes,
            labels,
            ref bounds,
            diagnostics,
            warnings);
        cancellationToken.ThrowIfCancellationRequested();

        var transitions = AddSourceEffects(
            project,
            source,
            descriptor,
            snapshot,
            lattice,
            energy,
            geometry,
            box,
            presentation,
            nodes,
            labels,
            ref bounds,
            diagnostics,
            warnings,
            cancellationToken);
        var pairCount = nodes.Count(node => node.Category == "Pair");
        var clusterCount = nodes.Count(node => node.Category == "Cluster");
        var labelCount = labels.Count;
        var visibleCategories = nodes.Select(static node => node.Category)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(static category => category, StringComparer.Ordinal)
            .ToImmutableArray();
        var guides = new SceneGuides(
            presentation.ShowAxes,
            presentation.ShowViewCube && presentation.Mode == ViewerSceneMode.Full,
            presentation.ShowScaleBar,
            box.IsVisible,
            presentation.ShowLabels,
            presentation.ShowIndices);
        var estimatedBytes = EstimateBytes(nodes);
        var scene = new RenderScene
        {
            Nodes = [.. nodes],
            Box = box,
            Lighting = CreateLighting(presentation.LightingPreset),
            Guides = guides,
            Labels = [.. labels],
            VisibleCategories = visibleCategories,
            EstimatedGpuBytes = estimatedBytes,
        };
        if (styleOverrides.ByCategory.Count > 0 || styleOverrides.ByObjectId.Count > 0)
        {
            scene = scene.WithStyleOverrides(styleOverrides);
        }

        var statistics = new ViewerSceneStatistics(
            scene.Nodes.Length,
            atoms,
            sites,
            transitions,
            pairCount,
            clusterCount,
            labelCount,
            estimatedBytes);
        var summary = string.Create(
            CultureInfo.InvariantCulture,
            $"{atoms} atom(s), {sites} site(s), {transitions} transition segment(s), {pairCount} pair node(s), {clusterCount} cluster node(s)")
            + (presentation.ShowLabels ? "; labels on" : string.Empty)
            + (usesDefault ? "; default occupancy fallback" : string.Empty)
            + ".";
        return new ViewerSceneResult(
            scene,
            statistics,
            diagnostics.Distinct().OrderBy(static diagnostic => diagnostic.Code, StringComparer.Ordinal).ToImmutableArray(),
            warnings.Distinct(StringComparer.Ordinal).ToImmutableArray(),
            summary,
            lattice,
            energy,
            usesDefault,
            sourceKey,
            snapshot?.ModelHash,
            snapshot?.ModelSignature);
    }

    /// <summary>
    /// Builds a scene without blocking the caller's synchronization context.
    /// </summary>
    /// <param name="request">The typed source, presentation options, and optional selection target.</param>
    /// <param name="cancellationToken">The cancellation token observed before and during the build.</param>
    /// <returns>A task that completes with the immutable scene result.</returns>
    public virtual Task<ViewerSceneResult> BuildAsync(ViewerSceneRequest request, CancellationToken cancellationToken = default) =>
        Task.Run(() => Build(request, cancellationToken), cancellationToken);

    private static ProjectModel? ProjectOf(ViewerSceneSource source) => source switch
    {
        StructureSceneSource structure => structure.PreviewProject,
        ProjectSceneSource project => project.Project,
        TransitionSceneSource transition => transition.Project,
        ClusterSceneSource cluster => cluster.Project,
        EnergyShellSceneSource shell => shell.Project,
        LatticePreviewSceneSource lattice => lattice.Project,
        _ => null,
    };

    private static string SourceKey(ViewerSceneRequest request) => ViewerSceneCacheKey.Compute(request);

    private static bool TryGetCellGeometry(
        ProjectModel project,
        List<Diagnostic> diagnostics,
        out CellGeometry? geometry)
    {
        if (CellGeometry.TryCreate(project.Structure.Cell, out geometry, out var cellDiagnostics) &&
            geometry is not null)
        {
            diagnostics.AddRange(cellDiagnostics);
            return true;
        }

        diagnostics.AddRange(cellDiagnostics);
        return false;
    }

    private StructureContext BuildStructureContext(
        ProjectModel project,
        ViewerSceneSource source,
        CellGeometry geometry,
        ViewerModelSnapshot? snapshot,
        List<Diagnostic> diagnostics,
        CancellationToken cancellationToken)
    {
        if (source is StructureSceneSource structureSource)
        {
            var sites = structureSource.Sites
                .Select(static item => new SiteDescriptor(
                    item.ReferenceSiteIndex,
                    item.Id,
                    item.Name,
                    item.Stability,
                    item.ParticleSetId))
                .OrderBy(static item => item.Index)
                .ToImmutableArray();
            return new StructureContext(null, structureSource.Preview, sites, geometry);
        }

        var preview = structurePreviewService.TryCreatePreview(
            project.Structure,
            1,
            1,
            1,
            out var previewDiagnostics);
        if (preview is null)
        {
            diagnostics.AddRange(previewDiagnostics);
            return new StructureContext(null, null, [], geometry);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var siteList = snapshot is null
            ? project.Structure.Sites
                .Select((site, index) => new SiteDescriptor(
                    index,
                    site.Id,
                    site.Name,
                    site.Stability,
                    site.ParticleSetId))
                .ToImmutableArray()
            : snapshot.Sites
                .Select(site => new SiteDescriptor(
                    site.Index,
                    site.Id,
                    site.Name,
                    site.Stability,
                    site.ParticleSetId))
                .ToImmutableArray();
        return new StructureContext(snapshot, preview, siteList, geometry);
    }

    private static RenderBox CreateRenderBox(
        ProjectModel project,
        ViewerScenePresentation presentation,
        CellGeometry geometry)
    {
        var settings = presentation.RenderBox ?? project.ViewSettings.RenderBox;
        var min = settings.Min.IsDefaultOrEmpty ? new[] { -1d, -1d, -1d } : settings.Min.ToArray();
        var max = settings.Max.IsDefaultOrEmpty ? new[] { 1d, 1d, 1d } : settings.Max.ToArray();
        if (min.Length < 3)
        {
            Array.Resize(ref min, 3);
        }

        if (max.Length < 3)
        {
            Array.Resize(ref max, 3);
        }

        return new RenderBox(
            new Vector3((float)min[0], (float)min[1], (float)min[2]),
            new Vector3((float)max[0], (float)max[1], (float)max[2]),
            settings.Visible,
            ToMatrix(geometry));
    }

    private static Matrix4x4 ToMatrix(CellGeometry geometry)
    {
        var a = geometry.A;
        var b = geometry.B;
        var c = geometry.C;
        return new Matrix4x4(
            (float)a.X, (float)a.Y, (float)a.Z, 0f,
            (float)b.X, (float)b.Y, (float)b.Z, 0f,
            (float)c.X, (float)c.Y, (float)c.Z, 0f,
            0f, 0f, 0f, 1f);
    }

    private static Vector3 ToVector3(Cartesian3 point) => new((float)point.X, (float)point.Y, (float)point.Z);

    private static Vector3 ToVector3(Fractional3 fractional, CellGeometry geometry) =>
        ToVector3(geometry.ToCartesian(fractional));

    private static Lighting CreateLighting(LightingPreset preset) => preset switch
    {
        LightingPreset.HighContrast => new Lighting(
            [
                new DirectionalLight(Vector3.Normalize(new Vector3(-1, -2, -1)), new RenderColor(255, 255, 255), 1.35f),
                new DirectionalLight(Vector3.Normalize(new Vector3(1, 1, 1)), new RenderColor(230, 236, 255), 0.45f),
            ],
            [new PointLight(new Vector3(4, 6, 5), new RenderColor(255, 255, 255), 0.35f, 30f)],
            new RenderColor(36, 36, 36),
            preset),
        LightingPreset.Studio => new Lighting(
            [
                new DirectionalLight(Vector3.Normalize(new Vector3(-2, -1, -2)), new RenderColor(255, 250, 240), 0.9f),
                new DirectionalLight(Vector3.Normalize(new Vector3(2, 1, 1)), new RenderColor(210, 225, 255), 0.6f),
            ],
            [new PointLight(new Vector3(-3, 4, 6), new RenderColor(255, 255, 255), 0.6f, 30f)],
            new RenderColor(52, 52, 52),
            preset),
        _ => Lighting.Default,
    };

    private static long EstimateBytes(List<SceneNode> nodes)
    {
        long bytes = 0;
        foreach (var node in nodes)
        {
            bytes += 256;
            bytes += node.Mesh.Vertices.Length * 32L;
            bytes += node.Mesh.Indices.Length * 4L;
            bytes += (node.Instances?.Instances.Length ?? 1) * 64L;
        }

        return bytes;
    }

    /// <summary>
    /// Normalized site metadata used to resolve preview positions, tags, and colors.
    /// </summary>
    /// <param name="Index">The reference-site index used by the structure preview encoder.</param>
    /// <param name="Id">The stable site identifier.</param>
    /// <param name="Name">The display name.</param>
    /// <param name="Stability">The stable or unstable site role.</param>
    /// <param name="ParticleSetId">The allowed particle set.</param>
    private sealed record SiteDescriptor(
        int Index,
        CellSiteId Id,
        string Name,
        SiteStability Stability,
        ParticleSetId ParticleSetId);

    /// <summary>
    /// Resolved structure preview, model snapshot, site descriptors, and cell geometry for one build.
    /// </summary>
    /// <param name="Snapshot">The compiled model snapshot, when available.</param>
    /// <param name="Preview">The structure preview used for position expansion, or null when invalid.</param>
    /// <param name="Sites">The site descriptors in reference-index order.</param>
    /// <param name="Geometry">The validated cell geometry in ångström.</param>
    private sealed record StructureContext(
        ViewerModelSnapshot? Snapshot,
        StructurePreview? Preview,
        ImmutableArray<SiteDescriptor> Sites,
        CellGeometry Geometry);
}
