// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Geometry;
using Mocassin.Core.Ids;
using Mocassin.Packages.Visualization;
using Mocassin.Rendering.Scenes;
using Mocassin.Symmetry.Energy;
using Mocassin.Symmetry.Geometry;
using Mocassin.Symmetry.Reduction;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Viewer.Scene;

/// <summary>
/// Transition, pair, cluster, and radial-shell effect construction for <see cref="ViewerSceneBuilder"/>.
/// </summary>
internal partial class ViewerSceneBuilder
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
            warnings,
            cancellationToken);
        if (source is ProjectSceneSource && snapshot is not null)
        {
            if (presentation.ShowPairs)
            {
                AddSnapshotPairs(project, snapshot, lattice, energy, box, presentation, nodes, ref bounds);
            }

            if (presentation.ShowClusters)
            {
                AddSnapshotClusters(project, snapshot, lattice, energy, box, presentation, nodes, ref bounds, warnings);
            }
        }

        switch (source)
        {
            case ClusterSceneSource clusterSource:
                AddClusterPreview(clusterSource, presentation, nodes, ref bounds, warnings);
                break;
            case EnergyShellSceneSource shellSource:
                AddEnergyShell(shellSource, geometry, presentation, nodes, ref bounds, descriptor, warnings);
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
                    tag,
                    0.07f * (float)Math.Clamp(presentation.BondRadius, 0.25, 4.0));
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
                    tag,
                    0.07f * (float)Math.Clamp(presentation.BondRadius, 0.25, 4.0));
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
        ProjectModel project,
        ViewerModelSnapshot snapshot,
        ViewerLatticeSnapshot? lattice,
        ViewerEnergySnapshot? energy,
        RenderBox box,
        ViewerScenePresentation presentation,
        List<SceneNode> nodes,
        ref Bounds3 bounds,
        List<string> warnings)
    {
        var positions = snapshot.Positions.ToDictionary(static position => position.P);
        var lineMesh = MeshFactory.Create(MeshKind.LineSegment, presentation.Quality);
        var markerMesh = MeshFactory.Create(MeshKind.UnitSphere, presentation.Quality);
        var placements = presentation.ShowClusterEquivalents
            ? TranslationPlacements(box, warnings)
            : new[] { (A: 0, B: 0, C: 0) };
        var bondRadius = 0.07f * (float)Math.Clamp(presentation.BondRadius, 0.25, 4.0);
        foreach (var cluster in snapshot.Clusters)
        {
            if (!positions.TryGetValue(cluster.CenterP, out var center))
            {
                continue;
            }

            var energyValue = ClusterEnergyValue(cluster, lattice, energy);
            var energyMetadata = string.Create(
                CultureInfo.InvariantCulture,
                $"energy:{energyValue:0.###};energyId:{cluster.ClusterEnergyId};status:resolved");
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
                    "centre;" + energyMetadata);
                var index = 0;
                foreach (var p in cluster.SitePIndices.Skip(1))
                {
                    if (!positions.TryGetValue(p, out var surrounding))
                    {
                        index++;
                        continue;
                    }

                    var encoding = index + 1 < cluster.GeometryEncodings.Length
                        ? cluster.GeometryEncodings[index + 1]
                        : default;
                    var point = ToVector3(surrounding.Cartesian) + offset +
                        CellOffset(box, encoding.A, encoding.B, encoding.C);
                    var detail = string.Create(
                        CultureInfo.InvariantCulture,
                        $"offset:{index};{energyMetadata};encoding:{encoding.A},{encoding.B},{encoding.C}");
                    var tag = new SceneTag(
                        "cluster",
                        cluster.ClusterId.Value,
                        cluster.ClusterEnergyId,
                        detail);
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
                        tag,
                        bondRadius);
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

    /// <summary>
    /// Resolves the applied energy value in eV for one cluster under the current occupancy lattice and energy snapshot.
    /// </summary>
    /// <param name="cluster">The compiled cluster table and occupation tuples.</param>
    /// <param name="lattice">The occupancy lattice, or null when unavailable.</param>
    /// <param name="energy">The applied energy snapshot, or null when the overlay is unavailable.</param>
    /// <returns>The matched cluster energy in eV, or zero when the table, occupancy, or matching tuple is unavailable.</returns>
    internal static double ClusterEnergyValue(
        ViewerClusterSnapshot cluster,
        ViewerLatticeSnapshot? lattice,
        ViewerEnergySnapshot? energy)
    {
        if (energy is null)
        {
            return 0.0;
        }

        var table = energy.ClusterTables.FirstOrDefault(candidate =>
            string.Equals(candidate.ClusterEnergyId, cluster.ClusterEnergyId, StringComparison.Ordinal));
        if (table is null || table.Values.IsDefaultOrEmpty)
        {
            return 0.0;
        }

        if (lattice is null || lattice.Particles.IsDefaultOrEmpty || cluster.Occupations.IsDefaultOrEmpty)
        {
            return 0.0;
        }

        var encodings = cluster.GeometryEncodings.IsDefaultOrEmpty
            ? cluster.SitePIndices.Select(static p => new Vector4I(0, 0, 0, p)).ToImmutableArray()
            : cluster.GeometryEncodings;
        var tuple = ImmutableArray.CreateBuilder<int>(encodings.Length);
        foreach (var encoding in encodings)
        {
            var particle = ResolveClusterParticle(encoding, lattice);
            if (particle < 0)
            {
                return 0.0;
            }

            tuple.Add(particle);
        }

        ulong code;
        try
        {
            code = ClusterReduction.EncodeOccupation(tuple.MoveToImmutable());
        }
        catch (ArgumentException)
        {
            return 0.0;
        }

        var index = -1;
        for (var candidateIndex = 0; candidateIndex < cluster.Occupations.Length; candidateIndex++)
        {
            var occupation = cluster.Occupations[candidateIndex];
            if (occupation.CanonicalCode == code || occupation.ExpansionCodes.Contains(code))
            {
                index = candidateIndex;
                break;
            }
        }

        if (index < 0 || index >= table.Values.Length)
        {
            return 0.0;
        }

        var value = table.Values[index];
        return double.IsFinite(value) ? value : 0.0;
    }

    private static int ResolveClusterParticle(Vector4I encoding, ViewerLatticeSnapshot lattice)
    {
        if (lattice.PositionCount <= 0 || encoding.P < 0 || encoding.P >= lattice.PositionCount)
        {
            return -1;
        }

        var sizeA = Math.Max(1, lattice.SizeA);
        var sizeB = Math.Max(1, lattice.SizeB);
        var sizeC = Math.Max(1, lattice.SizeC);
        var a = Modulo(encoding.A, sizeA);
        var b = Modulo(encoding.B, sizeB);
        var c = Modulo(encoding.C, sizeC);
        var index = ((((long)a * sizeB) + b) * sizeC + c) * lattice.PositionCount + encoding.P;
        if (index < 0 || index >= lattice.Particles.Length)
        {
            return -1;
        }

        return lattice.Particles[(int)index];
    }

    private static int Modulo(int value, int modulus)
    {
        var remainder = value % modulus;
        return remainder < 0 ? remainder + modulus : remainder;
    }

    private static void AddClusterPreview(
        ClusterSceneSource source,
        ViewerScenePresentation presentation,
        List<SceneNode> nodes,
        ref Bounds3 bounds,
        List<string> warnings)
    {
        var preview = source.Preview;
        var center = new Vector3((float)preview.CenterCartesian.X, (float)preview.CenterCartesian.Y, (float)preview.CenterCartesian.Z);
        var centerTag = new SceneTag(
            "cluster",
            source.ClusterId,
            string.Empty,
            "centre;status:resolved");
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
        var bondRadius = 0.07f * (float)Math.Clamp(presentation.BondRadius, 0.25, 4.0);
        CellGeometry? geometry = CellGeometry.TryCreate(source.Project.Structure.Cell, out var cellGeometry, out _)
            ? cellGeometry
            : null;
        var statusCounts = new Dictionary<ClusterGeometryPointStatus, int>();
        foreach (var point in preview.Points)
        {
            var world = point.Cartesian is { } cartesian
                ? ToVector3(cartesian)
                : geometry is not null
                    ? Cartesian(
                        geometry,
                        new Fractional3(
                            preview.CenterFractional.A + point.Offset.A,
                            preview.CenterFractional.B + point.Offset.B,
                            preview.CenterFractional.C + point.Offset.C))
                    : center;
            var selected = source.SelectedOffsetIndex == point.OffsetIndex;
            var warning = point.Status != ClusterGeometryPointStatus.Resolved;
            if (warning)
            {
                statusCounts[point.Status] = statusCounts.GetValueOrDefault(point.Status) + 1;
            }

            var color = selected
                ? highlightColor
                : warning ? new RenderColor(230, 118, 76) : new RenderColor(158, 122, 230);
            var detail = string.Create(
                CultureInfo.InvariantCulture,
                $"offset:{point.OffsetIndex};status:{point.Status};filtered:{point.IsFiltered || point.Status == ClusterGeometryPointStatus.Filtered};duplicate:{point.IsDuplicate};centreEquivalent:{point.IsCentreEquivalent};distance:{point.DistanceAngstrom?.ToString("0.###", CultureInfo.InvariantCulture) ?? "unknown"}");
            var tag = new SceneTag(
                "cluster",
                source.ClusterId,
                string.Empty,
                detail);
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
                tag,
                bondRadius);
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

        if (statusCounts.Count > 0)
        {
            warnings.Add(
                "Cluster preview status: " +
                string.Join(", ", statusCounts.OrderBy(static item => item.Key).Select(static item => $"{item.Value} {item.Key}")) +
                " offset(s) preserved.");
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
        SceneTag tag,
        float radius = 0.07f)
    {
        nodes.Add(new SceneNode
        {
            NodeId = nodeId,
            Kind = kind,
            Transform = SegmentTransform(start, end, radius),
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
