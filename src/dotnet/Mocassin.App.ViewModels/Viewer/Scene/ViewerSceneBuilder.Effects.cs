// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Numerics;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Geometry;
using Mocassin.Core.Ids;
using Mocassin.Packages.Visualization;
using Mocassin.Rendering.Scenes;
using Mocassin.Symmetry.Energy;
using Mocassin.Symmetry.Geometry;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Viewer.Scene;

internal sealed partial class ViewerSceneBuilder
{
    private int AddSourceEffects(
        ProjectModel project,
        ViewerSceneSource source,
        StructureContext descriptor,
        ViewerModelSnapshot? snapshot,
        ViewerLatticeSnapshot? lattice,
        ViewerEnergySnapshot? energy,
        CellGeometry geometry,
        RenderBox box,
        ViewerScenePresentation presentation,
        List<SceneNode> nodes,
        List<SceneLabel> labels,
        ref Bounds3 bounds,
        List<Diagnostic> diagnostics,
        List<string> warnings,
        CancellationToken cancellationToken)
    {
        var transitions = AddTransitions(
            project,
            source,
            descriptor,
            geometry,
            box,
            presentation,
            nodes,
            ref bounds,
            diagnostics,
            cancellationToken);
        if (source is ProjectSceneSource && snapshot is not null)
        {
            if (presentation.ShowPairs)
            {
                AddSnapshotPairs(project, snapshot, lattice, energy, box, presentation, nodes, ref bounds);
            }

            if (presentation.ShowClusters)
            {
                AddSnapshotClusters(snapshot, lattice, energy, box, presentation, nodes, ref bounds);
            }
        }

        switch (source)
        {
            case ClusterSceneSource clusterSource:
                AddClusterPreview(clusterSource, presentation, nodes, ref bounds);
                break;
            case EnergyShellSceneSource shellSource:
                AddEnergyShell(shellSource, geometry, presentation, nodes, ref bounds, descriptor);
                break;
        }

        return transitions;
    }

    private static void AddSnapshotPairs(
        ProjectModel project,
        ViewerModelSnapshot snapshot,
        ViewerLatticeSnapshot? lattice,
        ViewerEnergySnapshot? energy,
        RenderBox box,
        ViewerScenePresentation presentation,
        List<SceneNode> nodes,
        ref Bounds3 bounds)
    {
        var positions = snapshot.Positions.ToDictionary(static position => position.P);
        var particlesByIndex = snapshot.Particles.ToDictionary(static particle => particle.Index);
        var mesh = MeshFactory.Create(MeshKind.UnitCylinder, presentation.Quality);
        var placements = presentation.ShowPairEquivalents
            ? TranslationPlacements(box)
            : new[] { (A: 0, B: 0, C: 0) };
        foreach (var pair in snapshot.PairGeometries)
        {
            if (!positions.TryGetValue(pair.CenterP, out var center) ||
                !positions.TryGetValue(pair.PartnerP, out var partnerBase))
            {
                continue;
            }

            var centerParticleIndex = ResolveOccupancyParticle(pair.CenterP, lattice);
            var partnerParticleIndex = ResolveOccupancyParticle(pair.PartnerP, lattice);
            var centerColor = PairSpeciesColor(
                pair.CenterSiteId,
                pair.CenterP,
                centerParticleIndex,
                particlesByIndex,
                presentation.ColorBlindSafePalette);
            var partnerColor = PairSpeciesColor(
                pair.PartnerSiteId,
                pair.PartnerP,
                partnerParticleIndex,
                particlesByIndex,
                presentation.ColorBlindSafePalette);
            if (presentation.Overlay?.Enabled == true && energy is not null)
            {
                var neutral = EnergyColor(0, energy.MinimumEnergyEv, energy.MaximumEnergyEv);
                centerColor = neutral;
                partnerColor = neutral;
                var table = energy.PairTables.FirstOrDefault(candidate => candidate.Index == pair.PairTableIndex);
                if (table is not null &&
                    centerParticleIndex >= 0 &&
                    partnerParticleIndex >= 0)
                {
                    var valueIndex = (centerParticleIndex * table.ParticleCount) + partnerParticleIndex;
                    if (valueIndex >= 0 && valueIndex < table.Values.Length &&
                        double.IsFinite(table.Values[valueIndex]))
                    {
                        centerColor = EnergyColor(table.Values[valueIndex], energy.MinimumEnergyEv, energy.MaximumEnergyEv);
                        partnerColor = centerColor;
                    }
                }
            }

            var detail = string.Create(
                CultureInfo.InvariantCulture,
                $"energy:{pair.EnergyId};centerSite:{pair.CenterSiteId.Value:D};partnerSite:{pair.PartnerSiteId.Value:D};centerP:{pair.CenterP};partnerP:{pair.PartnerP};offset:{pair.Offset.A},{pair.Offset.B},{pair.Offset.C};chiral:{pair.IsChiral};partnerGeometry:{pair.ChiralPartnerGeometryId ?? string.Empty}");
            foreach (var (cellA, cellB, cellC) in placements)
            {
                var cellOffset = CellOffset(box, cellA, cellB, cellC);
                var centerCartesian = ToVector3(center.Cartesian) + cellOffset;
                var partnerFractional = new Fractional3(
                    partnerBase.Fractional.A + pair.Offset.A,
                    partnerBase.Fractional.B + pair.Offset.B,
                    partnerBase.Fractional.C + pair.Offset.C);
                var partnerCartesian = Cartesian(GeomFromSnapshot(snapshot, project), partnerFractional) + cellOffset;
                if (presentation.Mode == ViewerSceneMode.Full)
                {
                    var centerFractional = center.Fractional;
                    var partnerCell = new Vector3(
                        (float)(partnerBase.Fractional.A + pair.Offset.A + cellA),
                        (float)(partnerBase.Fractional.B + pair.Offset.B + cellB),
                        (float)(partnerBase.Fractional.C + pair.Offset.C + cellC));
                    var centerCell = new Vector3(
                        (float)(centerFractional.A + cellA),
                        (float)(centerFractional.B + cellB),
                        (float)(centerFractional.C + cellC));
                    if (!box.ContainsFractional(centerCell) && !box.ContainsFractional(partnerCell))
                    {
                        continue;
                    }
                }

                var suffix = cellA == 0 && cellB == 0 && cellC == 0
                    ? string.Empty
                    : string.Create(CultureInfo.InvariantCulture, $":cell:{cellA},{cellB},{cellC}");
                var tag = new SceneTag(
                    "pair",
                    pair.CenterSiteId.Value,
                    pair.GeometryId,
                    detail,
                    new SceneLocation(cellA, cellB, cellC, pair.CenterP, pair.CenterP, 0));
                var mid = (centerCartesian + partnerCartesian) * 0.5f;
                AddSegmentNode(
                    nodes,
                    ref bounds,
                    "Pair",
                    $"pair:{pair.GeometryId}:a{suffix}",
                    SceneNodeKind.Bond,
                    centerCartesian,
                    mid,
                    mesh,
                    new Material(centerColor, Roughness: 0.6f),
                    tag);
                AddSegmentNode(
                    nodes,
                    ref bounds,
                    "Pair",
                    $"pair:{pair.GeometryId}:b{suffix}",
                    SceneNodeKind.Bond,
                    mid,
                    partnerCartesian,
                    mesh,
                    new Material(partnerColor, Roughness: 0.6f),
                    tag);
                if (pair.IsChiral && !string.IsNullOrWhiteSpace(pair.ChiralPartnerGeometryId))
                {
                    var markerTag = new SceneTag(
                        "pair",
                        pair.CenterSiteId.Value,
                        pair.ChiralPartnerGeometryId,
                        $"partnerOf:{pair.GeometryId};energy:{pair.EnergyId}",
                        new SceneLocation(cellA, cellB, cellC, pair.CenterP, pair.CenterP, 0));
                    var markerMesh = MeshFactory.Create(MeshKind.Polygon, presentation.Quality);
                    nodes.Add(new SceneNode
                    {
                        NodeId = $"pair:{pair.GeometryId}:chiral{suffix}",
                        Kind = SceneNodeKind.Polygon,
                        Transform = new Transform(Matrix4x4.CreateTranslation(mid)),
                        Mesh = markerMesh,
                        Material = new Material(new RenderColor(248, 208, 72), Preset: MaterialPreset.Highlight),
                        Tag = markerTag,
                        Category = "Pair",
                        Bounds = new Bounds3(mid - Vector3.One, mid + Vector3.One),
                    });
                    bounds = bounds.Include(mid - new Vector3(0.4f));
                    bounds = bounds.Include(mid + new Vector3(0.4f));
                }
            }
        }
    }

    private static int ResolveOccupancyParticle(int p, ViewerLatticeSnapshot? lattice)
    {
        if (lattice is null || lattice.Particles.IsDefaultOrEmpty || lattice.PositionCount <= 0)
        {
            return -1;
        }

        if (p < 0 || p >= lattice.PositionCount || p >= lattice.Particles.Length)
        {
            return -1;
        }

        return lattice.Particles[p];
    }

    private static RenderColor PairSpeciesColor(
        CellSiteId siteId,
        int p,
        int particleIndex,
        Dictionary<int, ViewerParticleSnapshot> particlesByIndex,
        bool colorBlindSafe)
    {
        if (particleIndex >= 0 && particlesByIndex.TryGetValue(particleIndex, out var particle))
        {
            return SpeciesColor(particle.Id.Value.ToString("D"), particle.Index, colorBlindSafe);
        }

        return SpeciesColor(siteId.Value.ToString("D"), p, colorBlindSafe);
    }

    private static Vector3 CellOffset(RenderBox box, int cellA, int cellB, int cellC) =>
        Vector3.Transform(new Vector3(cellA, cellB, cellC), box.CellBasis);

    private static CellGeometry GeomFromSnapshot(ViewerModelSnapshot snapshot, ProjectModel project)
    {
        CellGeometry.TryCreate(project.Structure.Cell, out var geometry, out _);
        return geometry!;
    }

    private static RenderColor EnergyColor(double value, double minimum, double maximum)
    {
        if (!double.IsFinite(value))
        {
            return new RenderColor(160, 160, 168);
        }

        if (Math.Abs(value) < 1e-12)
        {
            return new RenderColor(150, 156, 168);
        }

        var extent = Math.Max(Math.Max(Math.Abs(minimum), Math.Abs(maximum)), 1e-12);
        var t = (float)Math.Clamp((value / extent + 1d) * 0.5d, 0d, 1d);
        byte red = (byte)(60 + (195 * t));
        byte blue = (byte)(220 - (160 * t));
        byte green = (byte)(110 + (50 * (1f - MathF.Abs((t * 2f) - 1f))));
        return new RenderColor(red, green, blue);
    }

    private static void AddSnapshotClusters(
        ViewerModelSnapshot snapshot,
        ViewerLatticeSnapshot? lattice,
        ViewerEnergySnapshot? energy,
        RenderBox box,
        ViewerScenePresentation presentation,
        List<SceneNode> nodes,
        ref Bounds3 bounds)
    {
        var positions = snapshot.Positions.ToDictionary(static position => position.P);
        var lineMesh = MeshFactory.Create(MeshKind.LineSegment, presentation.Quality);
        var markerMesh = MeshFactory.Create(MeshKind.UnitSphere, presentation.Quality);
        var placements = presentation.ShowClusterEquivalents
            ? TranslationPlacements(box)
            : new[] { (A: 0, B: 0, C: 0) };
        foreach (var cluster in snapshot.Clusters)
        {
            if (!positions.TryGetValue(cluster.CenterP, out var center))
            {
                continue;
            }

            var centerPointBase = ToVector3(center.Cartesian);
            foreach (var (cellA, cellB, cellC) in placements)
            {
                var offset = CellOffset(box, cellA, cellB, cellC);
                var centerPoint = centerPointBase + offset;
                var cellSuffix = cellA == 0 && cellB == 0 && cellC == 0
                    ? string.Empty
                    : string.Create(CultureInfo.InvariantCulture, $":cell:{cellA},{cellB},{cellC}");
                var centerTag = new SceneTag(
                    "cluster",
                    cluster.ClusterId.Value,
                    cluster.ClusterEnergyId,
                    "centre");
                var index = 0;
                foreach (var p in cluster.SitePIndices.Skip(1))
                {
                    if (!positions.TryGetValue(p, out var surrounding))
                    {
                        index++;
                        continue;
                    }

                    var point = ToVector3(surrounding.Cartesian) + offset;
                    var tag = new SceneTag(
                        "cluster",
                        cluster.ClusterId.Value,
                        cluster.ClusterEnergyId,
                        string.Create(CultureInfo.InvariantCulture, $"offset:{index}"));
                    AddSegmentNode(
                        nodes,
                        ref bounds,
                        "Cluster",
                        $"cluster:{cluster.ClusterId}:{cluster.Index}:{index}{cellSuffix}",
                        SceneNodeKind.Polygon,
                        centerPoint,
                        point,
                        lineMesh,
                        new Material(new RenderColor(158, 122, 230), Roughness: 0.6f),
                        tag);
                    nodes.Add(new SceneNode
                    {
                        NodeId = $"cluster:{cluster.ClusterId}:{cluster.Index}:{index}:marker{cellSuffix}",
                        Kind = SceneNodeKind.Atom,
                        Mesh = markerMesh,
                        Material = new Material(
                            new RenderColor(158, 122, 230),
                            Roughness: 0.6f,
                            Preset: presentation.ShowClusterEquivalents ? MaterialPreset.Highlight : MaterialPreset.Standard),
                        Tag = tag,
                        Transform = Transform.FromTranslationRotationScale(
                            point,
                            Quaternion.Identity,
                            new Vector3(0.28f)),
                        Category = "Cluster",
                        Bounds = new Bounds3(-Vector3.One * 0.28f, Vector3.One * 0.28f),
                    });
                    index++;
                }

                nodes.Add(new SceneNode
                {
                    NodeId = $"cluster:{cluster.ClusterId}:{cluster.Index}:center{cellSuffix}",
                    Kind = SceneNodeKind.Atom,
                    Mesh = MeshFactory.Create(MeshKind.UnitSphere, presentation.Quality),
                    Material = new Material(new RenderColor(244, 192, 90)),
                    Tag = centerTag,
                    Transform = new Transform(Matrix4x4.CreateTranslation(centerPoint)),
                    Category = "Cluster",
                    Bounds = new Bounds3(-Vector3.One, Vector3.One),
                });
            }
        }
    }

    private static void AddClusterPreview(
        ClusterSceneSource source,
        ViewerScenePresentation presentation,
        List<SceneNode> nodes,
        ref Bounds3 bounds)
    {
        var preview = source.Preview;
        var center = new Vector3((float)preview.CenterCartesian.X, (float)preview.CenterCartesian.Y, (float)preview.CenterCartesian.Z);
        var centerTag = new SceneTag(
            "cluster",
            source.ClusterId,
            string.Empty,
            "centre");
        nodes.Add(new SceneNode
        {
            NodeId = "cluster:preview:center",
            Kind = SceneNodeKind.Atom,
            Mesh = MeshFactory.Create(MeshKind.UnitSphere, presentation.Quality),
            Material = new Material(new RenderColor(244, 192, 90)),
            Tag = centerTag,
            Transform = new Transform(Matrix4x4.CreateTranslation(center)),
            Category = "Cluster",
            Bounds = new Bounds3(-Vector3.One, Vector3.One),
        });
        bounds = bounds.Include(center - Vector3.One);
        bounds = bounds.Include(center + Vector3.One);
        var mesh = MeshFactory.Create(MeshKind.LineSegment, presentation.Quality);
        foreach (var point in preview.Points)
        {
            if (point.Cartesian is not { } cartesian)
            {
                continue;
            }

            var world = ToVector3(cartesian);
            var selected = source.SelectedOffsetIndex == point.OffsetIndex;
            var warning = point.Status != ClusterGeometryPointStatus.Resolved;
            var color = selected
                ? highlightColor
                : warning ? new RenderColor(230, 118, 76) : new RenderColor(158, 122, 230);
            var tag = new SceneTag(
                "cluster",
                source.ClusterId,
                string.Empty,
                string.Create(CultureInfo.InvariantCulture, $"offset:{point.OffsetIndex}"));
            AddSegmentNode(
                nodes,
                ref bounds,
                "Cluster",
                $"cluster:preview:offset:{point.OffsetIndex}",
                SceneNodeKind.Bond,
                center,
                world,
                mesh,
                new Material(color, Opacity: warning ? 0.78f : 1f),
                tag);
            nodes.Add(new SceneNode
            {
                NodeId = $"cluster:preview:point:{point.OffsetIndex}",
                Kind = SceneNodeKind.Atom,
                Mesh = MeshFactory.Create(MeshKind.UnitSphere, presentation.Quality),
                Material = new Material(color, Opacity: warning ? 0.7f : 1f, Preset: warning ? MaterialPreset.Unstable : MaterialPreset.Standard),
                Tag = tag,
                Transform = new Transform(Matrix4x4.CreateTranslation(world)),
                Category = "Cluster",
                Bounds = new Bounds3(Vector3.One * -0.32f, Vector3.One * 0.32f),
                IsPickable = true,
            });
            bounds = bounds.Include(world - new Vector3(0.35f));
            bounds = bounds.Include(world + new Vector3(0.35f));
        }
    }

    private static void AddEnergyShell(
        EnergyShellSceneSource source,
        CellGeometry geometry,
        ViewerScenePresentation presentation,
        List<SceneNode> nodes,
        ref Bounds3 bounds,
        StructureContext descriptor)
    {
        var shell = source.Shell;
        var siteColor = new RenderColor(96, 178, 224);
        var centerPoints = new List<Vector3>();
        foreach (var centerP in shell.CenterPs)
        {
            var position = source.Structure.PositionList.FirstOrDefault(candidate => candidate.P == centerP);
            if (position is null)
            {
                continue;
            }

            var point = Cartesian(geometry, position.Fractional);
            centerPoints.Add(point);
            var centerTag = new SceneTag(
                "cellSite",
                shell.CenterSiteId.Value,
                shell.CenterSiteId.Value.ToString("D"),
                "shell:centre");
            nodes.Add(new SceneNode
            {
                NodeId = string.Create(CultureInfo.InvariantCulture, $"shell:center:{centerP}"),
                Kind = SceneNodeKind.Atom,
                Mesh = MeshFactory.Create(MeshKind.UnitSphere, presentation.Quality),
                Material = new Material(siteColor, Preset: MaterialPreset.Highlight),
                Tag = centerTag,
                Transform = new Transform(Matrix4x4.CreateTranslation(point)),
                Category = "Overlay",
                Bounds = new Bounds3(-Vector3.One, Vector3.One),
            });
            bounds = bounds.Include(point - new Vector3(0.45f));
            bounds = bounds.Include(point + new Vector3(0.45f));
        }

        foreach (var point in shell.Points)
        {
            if (!point.Cartesian.IsFinite)
            {
                continue;
            }

            var world = new Vector3((float)point.Cartesian.X, (float)point.Cartesian.Y, (float)point.Cartesian.Z);
            var filtered = source.SelectedFilterIndex is { } index && point.FilterIndices.Contains(index);
            var color = filtered ? new RenderColor(232, 120, 76) : new RenderColor(102, 196, 130);
            var tag = new SceneTag(
                "cellSite",
                point.SiteId.Value,
                point.SiteId.Value.ToString("D"),
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"shell:centerP:{point.CenterP};distanceAngstrom:{point.DistanceAngstrom:0.###};filtered:{filtered};filters:{string.Join(',', point.FilterIndices)}"),
                new SceneLocation(point.Offset.A, point.Offset.B, point.Offset.C, point.PartnerP, point.PartnerP, 0));
            nodes.Add(new SceneNode
            {
                NodeId = string.Create(CultureInfo.InvariantCulture, $"shell:point:{point.CenterP}:{point.SiteId.Value}:{point.PartnerP}:{point.Offset}"),
                Kind = SceneNodeKind.Atom,
                Mesh = MeshFactory.Create(MeshKind.UnitSphere, presentation.Quality),
                Material = new Material(color, Opacity: filtered ? 0.55f : 1f, Preset: filtered ? MaterialPreset.Unstable : MaterialPreset.Standard),
                Tag = tag,
                Transform = new Transform(
                    Matrix4x4.CreateTranslation(world) *
                    Matrix4x4.CreateScale(filtered ? 0.22f : 0.3f)),
                Category = "Overlay",
                Bounds = new Bounds3(-Vector3.One, Vector3.One),
            });
            bounds = bounds.Include(world - new Vector3(0.3f));
            bounds = bounds.Include(world + new Vector3(0.3f));
            if (centerPoints.Count > 0)
            {
                var centerIndex = Math.Max(0, Array.IndexOf(shell.CenterPs.ToArray(), point.CenterP));
                var center = centerPoints[Math.Min(centerIndex, centerPoints.Count - 1)];
                var lineMesh = MeshFactory.Create(MeshKind.LineSegment, presentation.Quality);
                AddSegmentNode(
                    nodes,
                    ref bounds,
                    "Overlay",
                    $"shell:link:{point.CenterP}:{point.SiteId.Value}:{point.PartnerP}:{point.Offset}",
                    SceneNodeKind.Bond,
                    center,
                    world,
                    lineMesh,
                    new Material(color, Opacity: filtered ? 0.45f : 0.7f),
                    tag);
            }
        }

        if (centerPoints.Count > 0 && source.CutoffAngstrom > 0)
        {
            var center = centerPoints[0];
            var radius = (float)source.CutoffAngstrom;
            var mesh = MeshFactory.Create(MeshKind.LineSegment, 0);
            for (var index = 0; index < 24; index++)
            {
                var a0 = MathF.Tau * index / 24f;
                var a1 = MathF.Tau * (index + 1) / 24f;
                var p0 = center + new Vector3(MathF.Cos(a0), MathF.Sin(a0), 0f) * radius;
                var p1 = center + new Vector3(MathF.Cos(a1), MathF.Sin(a1), 0f) * radius;
                nodes.Add(new SceneNode
                {
                    NodeId = string.Create(CultureInfo.InvariantCulture, $"shell:cutoff:{index}"),
                    Kind = SceneNodeKind.Polygon,
                    Transform = SegmentTransform(p0, p1, 0.025f),
                    Mesh = mesh,
                    Material = new Material(new RenderColor(190, 190, 200), Opacity: 0.55f, Preset: MaterialPreset.Wireframe),
                    Category = "Overlay",
                    IsPickable = false,
                    Bounds = new Bounds3(Vector3.Min(p0, p1), Vector3.Max(p0, p1)),
                });
            }
        }
    }

    private static void AddSegmentNode(
        List<SceneNode> nodes,
        ref Bounds3 bounds,
        string category,
        string nodeId,
        SceneNodeKind kind,
        Vector3 start,
        Vector3 end,
        Mesh mesh,
        Material material,
        SceneTag tag)
    {
        nodes.Add(new SceneNode
        {
            NodeId = nodeId,
            Kind = kind,
            Transform = SegmentTransform(start, end, 0.07f),
            Mesh = mesh,
            Material = material,
            Tag = tag,
            Category = category,
            Bounds = new Bounds3(Vector3.Min(start, end), Vector3.Max(start, end)),
            IsPickable = true,
        });
        bounds = bounds.Include(start);
        bounds = bounds.Include(end);
    }

}
