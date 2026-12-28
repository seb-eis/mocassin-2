// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Geometry;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Structure;
using Mocassin.Packages.Visualization;
using Mocassin.Rendering.Scenes;
using Mocassin.Symmetry.Geometry;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Viewer.Scene;

/// <summary>
/// Atom, cell-frame, occupancy, energy-coloring, and label construction for <see cref="ViewerSceneBuilder"/>.
/// </summary>
internal partial class ViewerSceneBuilder
{
    private static (int Atoms, int Sites) BuildAtomsAndCell(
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
        List<string> warnings)
    {
        var cellSizeA = Math.Max(1, lattice?.SizeA ?? 1);
        var cellSizeB = Math.Max(1, lattice?.SizeB ?? 1);
        var cellSizeC = Math.Max(1, lattice?.SizeC ?? 1);
        var positionCount = Math.Max(1, descriptor.Preview?.PositionList.Length ?? 0);
        if (presentation.ShowCell)
        {
            AddCellFrame(geometry, cellSizeA, cellSizeB, cellSizeC, nodes, ref bounds);
        }

        if (!presentation.ShowAtoms || descriptor.Preview is null)
        {
            return (0, 0);
        }

        var defaultParticles = BuildDefaultParticleLookup(project);
        var compiledParticles = snapshot?.Particles
            .Where(static particle => particle.Index >= 0)
            .OrderBy(static particle => particle.Index)
            .ToDictionary(static particle => particle.Index) ?? new Dictionary<int, ViewerParticleSnapshot>();
        var siteLookup = descriptor.Sites.ToDictionary(static site => site.Index);
        var speciesOrdinal = BuildSpeciesOrdinal(compiledParticles, siteLookup, defaultParticles);
        var overlayEnabled = presentation.Overlay?.Enabled == true && energy is not null;
        var particleCount = snapshot?.Particles.Length ?? 0;
        var selectedSiteId = source is StructureSceneSource structure ? structure.SelectedSiteId : null;
        var highlightedPs = source is StructureSceneSource highlighted
            ? highlighted.HighlightedPositionPs
            : new HashSet<int>();
        var atomGroups = new Dictionary<string, AtomGroup>(StringComparer.Ordinal);
        var atomCount = 0;
        var siteIds = new HashSet<Guid>();
        var preview = descriptor.Preview;
        for (var cellA = 0; cellA < cellSizeA; cellA++)
        {
            for (var cellB = 0; cellB < cellSizeB; cellB++)
            {
                for (var cellC = 0; cellC < cellSizeC; cellC++)
                {
                    var cellOffset = new Vector3(
                        (float)(cellA * geometry.A.X + cellB * geometry.B.X + cellC * geometry.C.X),
                        (float)(cellA * geometry.A.Y + cellB * geometry.B.Y + cellC * geometry.C.Y),
                        (float)(cellA * geometry.A.Z + cellB * geometry.B.Z + cellC * geometry.C.Z));
                    for (var p = 0; p < preview.PositionList.Length; p++)
                    {
                        var expanded = preview.PositionList[p];
                        var fractional = new Fractional3(
                            expanded.Fractional.A + cellA,
                            expanded.Fractional.B + cellB,
                            expanded.Fractional.C + cellC);
                        if (!box.ContainsFractional(new Vector3((float)fractional.A, (float)fractional.B, (float)fractional.C)))
                        {
                            continue;
                        }

                        var site = siteLookup.TryGetValue(expanded.ReferenceSiteIndex, out var found)
                            ? found
                            : new SiteDescriptor(expanded.ReferenceSiteIndex, new CellSiteId(Guid.Empty), "Site", SiteStability.Stable, ParticleSetId.Empty);
                        var isUnstable = site.Stability == SiteStability.Unstable;
                        var particleIndex = ResolveParticleIndex(p, cellA, cellB, cellC, positionCount, lattice, isUnstable);
                        compiledParticles.TryGetValue(particleIndex, out var particle);
                        var particleKey = particle?.Id.Value.ToString("D")
                            ?? (isUnstable ? "unstable" : site.Id.Value.ToString("D"));
                        var color = isUnstable
                            ? unstableColor
                            : SpeciesColor(
                                particle is null ? site.Id.Value.ToString("D") : particleKey,
                                speciesOrdinal.GetValueOrDefault(particleKey, speciesOrdinal.Count),
                                presentation.ColorBlindSafePalette);
                        if (overlayEnabled &&
                            particleCount > 0 &&
                            particleIndex >= 0 &&
                            particleIndex < particleCount)
                        {
                            var energyIndex = (expanded.P * particleCount) + particleIndex;
                            if (energyIndex >= 0 && energyIndex < energy!.SiteEnergies.Length &&
                                double.IsFinite(energy.SiteEnergies[energyIndex]))
                            {
                                color = EnergyColor(
                                    energy.SiteEnergies[energyIndex],
                                    energy.MinimumEnergyEv,
                                    energy.MaximumEnergyEv);
                            }
                        }

                        var isSelected = selectedSiteId is { } selected && selected == site.Id.Value;
                        var isHighlighted = highlightedPs.Contains(expanded.P);
                        if (isSelected || isHighlighted)
                        {
                            color = highlightColor;
                        }

                        var radius = (isUnstable ? 0.26f : 0.45f) * (float)Math.Clamp(presentation.AtomScale, 0.25, 4.0);
                        var opacity = isUnstable ? 0.55f : 1f;
                        var key = string.Create(
                            CultureInfo.InvariantCulture,
                            $"{site.Index}:{particleKey}:{isUnstable}:{isSelected}:{isHighlighted}:{opacity:0.###}:{color.R},{color.G},{color.B},{color.A}");
                        if (!atomGroups.TryGetValue(key, out var group))
                        {
                            group = new AtomGroup(
                                key,
                                isUnstable,
                                isSelected || isHighlighted,
                                radius,
                                opacity,
                                color,
                                []);
                            atomGroups.Add(key, group);
                        }

                        var world = preview.CartesianPositions[p];
                        var translation = new Vector3((float)world.X, (float)world.Y, (float)world.Z) + cellOffset;
                        var linearIndex = (((cellA * cellSizeB) + cellB) * cellSizeC + cellC) * positionCount + expanded.P;
                        var tagDetail = source is StructureSceneSource
                            ? "candidate"
                            : string.Create(
                                CultureInfo.InvariantCulture,
                                $"occupancy:{lattice?.Kind.ToString() ?? "Default"}");
                        var tag = new SceneTag(
                            "cellSite",
                            site.Id.Value == Guid.Empty ? null : site.Id.Value,
                            particleKey,
                            tagDetail,
                            new SceneLocation(cellA, cellB, cellC, expanded.P, linearIndex, group.Instances.Count));
                        group.Instances.Add(new InstanceTransform(
                            translation,
                            Quaternion.Identity,
                            new Vector3(isSelected || isHighlighted ? radius * 1.35f : radius),
                            color,
                            tag));
                        atomCount++;
                        if (site.Id.Value != Guid.Empty)
                        {
                            siteIds.Add(site.Id.Value);
                        }

                        bounds = bounds.Include(translation - new Vector3(radius));
                        bounds = bounds.Include(translation + new Vector3(radius));
                    }
                }
            }
        }

        foreach (var group in atomGroups.Values.OrderBy(static item => item.Key, StringComparer.Ordinal))
        {
            var mesh = MeshFactory.Create(group.IsUnstable ? MeshKind.ImpostorSphere : MeshKind.UnitSphere, presentation.Quality);
            var material = new Material(
                group.Color,
                Roughness: 0.65f,
                Opacity: group.Opacity,
                Preset: group.IsUnstable ? MaterialPreset.Unstable : group.IsHighlighted ? MaterialPreset.Highlight : MaterialPreset.Standard);
            var category = "Atom";
            nodes.Add(new SceneNode
            {
                NodeId = "atom:" + group.Key,
                Kind = SceneNodeKind.Atom,
                Mesh = mesh,
                Material = material,
                Tag = group.Instances[0].Tag,
                Instances = new InstanceBuffer(mesh.Key, [.. group.Instances]),
                Category = category,
                Bounds = new Bounds3(-Vector3.One, Vector3.One),
                IsPickable = true,
            });
        }

        AddLabels(descriptor, project, presentation, labels, nodes, bounds, geometry);
        if (source is LatticePreviewSceneSource { Snapshot: null })
        {
            warnings.Add("Compiled snapshot unavailable; geometry uses the structure preview.");
        }

        return (atomCount, siteIds.Count == 0 ? descriptor.Sites.Length : siteIds.Count);
    }

    private static void AddCellFrame(
        CellGeometry geometry,
        int sizeA,
        int sizeB,
        int sizeC,
        List<SceneNode> nodes,
        ref Bounds3 bounds)
    {
        var corners = new Vector3[8];
        for (var index = 0; index < 8; index++)
        {
            var a = (index & 1) == 0 ? 0 : sizeA;
            var b = (index & 2) == 0 ? 0 : sizeB;
            var c = (index & 4) == 0 ? 0 : sizeC;
            var fractional = new Fractional3(a, b, c);
            corners[index] = Cartesian(geometry, fractional);
        }

        var edges = new (int A, int B)[]
        {
            (0, 1), (0, 2), (0, 4), (1, 3), (1, 5), (2, 3),
            (2, 6), (3, 7), (4, 5), (4, 6), (5, 7), (6, 7),
        };
        var mesh = MeshFactory.Create(MeshKind.LineSegment);
        var material = new Material(new RenderColor(170, 180, 196), Opacity: 0.85f, Preset: MaterialPreset.Wireframe);
        var ordinal = 0;
        foreach (var (a, b) in edges)
        {
            var start = corners[a];
            var end = corners[b];
            nodes.Add(new SceneNode
            {
                NodeId = string.Create(CultureInfo.InvariantCulture, $"cell:edge:{ordinal++}"),
                Kind = SceneNodeKind.Cell,
                Transform = SegmentTransform(start, end, 0.025f),
                Mesh = mesh,
                Material = material,
                Category = "Cell",
                IsPickable = false,
                Bounds = new Bounds3(Vector3.Min(start, end), Vector3.Max(start, end)),
            });
            bounds = bounds.Include(start);
            bounds = bounds.Include(end);
        }
    }

    private static Dictionary<int, ParticleId> BuildDefaultParticleLookup(ProjectModel project)
    {
        var map = new Dictionary<int, ParticleId>();
        var entries = project.DefaultBuildingBlock;
        var sites = project.Structure.Sites.IsDefault ? [] : project.Structure.Sites;
        for (var index = 0; index < sites.Length; index++)
        {
            var site = sites[index];
            var entry = entries.FirstOrDefault(candidate => candidate.SiteId == site.Id);
            if (entry is not null)
            {
                map[index] = entry.ParticleId;
            }
        }

        return map;
    }

    private static Dictionary<string, int> BuildSpeciesOrdinal(
        Dictionary<int, ViewerParticleSnapshot> particles,
        Dictionary<int, SiteDescriptor> sites,
        Dictionary<int, ParticleId> defaults)
    {
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        var ordered = particles.Values
            .OrderBy(static particle => particle.Index)
            .Select(static particle => particle.Id.Value.ToString("D"))
            .Concat(defaults.Values.Select(static id => id.Value.ToString("D")))
            .Concat(sites.Values.Select(static site => site.Id.Value.ToString("D")));
        foreach (var key in ordered)
        {
            if (!result.ContainsKey(key))
            {
                result[key] = result.Count;
            }
        }

        return result;
    }

    private static int ResolveParticleIndex(
        int positionIndex,
        int cellA,
        int cellB,
        int cellC,
        int positionCount,
        ViewerLatticeSnapshot? lattice,
        bool unstable)
    {
        if (lattice is not null &&
            lattice.PositionCount > 0 &&
            lattice.Particles.Length >= lattice.PositionCount)
        {
            var linear = (((cellA * lattice.SizeB) + cellB) * lattice.SizeC + cellC) * lattice.PositionCount + positionIndex;
            if (linear >= 0 && linear < lattice.Particles.Length)
            {
                return lattice.Particles[linear];
            }
        }

        return unstable ? 0 : positionIndex;
    }

    private static void AddLabels(
        StructureContext descriptor,
        ProjectModel project,
        ViewerScenePresentation presentation,
        List<SceneLabel> labels,
        List<SceneNode> nodes,
        Bounds3 bounds,
        CellGeometry geometry)
    {
        if (!presentation.ShowLabels && !presentation.ShowIndices)
        {
            return;
        }

        if (descriptor.Preview is null)
        {
            return;
        }

        var sites = descriptor.Sites;
        foreach (var site in sites)
        {
            var position = descriptor.Preview.PositionList.FirstOrDefault(item => item.ReferenceSiteIndex == site.Index);
            if (position is null)
            {
                continue;
            }

            var anchor = Cartesian(geometry, position.Fractional);
            var text = presentation.ShowIndices
                ? string.Create(CultureInfo.InvariantCulture, $"{site.Name} [{position.P}]")
                : site.Name;
            var tag = new SceneTag(
                "cellSite",
                site.Id.Value == Guid.Empty ? null : site.Id.Value,
                site.Id.Value.ToString("D"),
                "label");
            var label = new SceneLabel(text, new Transform(Matrix4x4.CreateTranslation(anchor)), tag, site.Index);
            labels.Add(label);
            nodes.Add(new SceneNode
            {
                NodeId = string.Create(CultureInfo.InvariantCulture, $"label:site:{site.Index}"),
                Kind = SceneNodeKind.Label,
                Transform = label.Anchor,
                Mesh = MeshFactory.Create(MeshKind.LineSegment),
                Material = new Material(new RenderColor(230, 230, 230)),
                Tag = tag,
                IsVisible = false,
                IsPickable = false,
                Category = "Label",
                Bounds = bounds.IsEmpty ? new Bounds3(-Vector3.One, Vector3.One) : bounds,
            });
        }

        if (presentation.ShowIndices && presentation.Mode == ViewerSceneMode.Full)
        {
            foreach (var expanded in descriptor.Preview.PositionList.Take(256))
            {
                var anchor = Cartesian(geometry, expanded.Fractional);
                var tag = new SceneTag("cellSite", null, expanded.P.ToString(CultureInfo.InvariantCulture), $"index:{expanded.P}");
                labels.Add(new SceneLabel(
                    expanded.P.ToString(CultureInfo.InvariantCulture),
                    new Transform(Matrix4x4.CreateTranslation(anchor)),
                    tag,
                    10));
            }
        }
    }

    /// <summary>
    /// Accumulates atom instances that share one mesh, color, radius, opacity, and highlight state.
    /// </summary>
    private sealed class AtomGroup(
        string key,
        bool isUnstable,
        bool isHighlighted,
        float radius,
        float opacity,
        RenderColor color,
        List<InstanceTransform> instances)
    {
        /// <summary>Gets the grouping key derived from species/site identity and highlight state.</summary>
        public string Key { get; } = key;

        /// <summary>Gets a value indicating whether the group represents unstable sites.</summary>
        public bool IsUnstable { get; } = isUnstable;

        /// <summary>Gets a value indicating whether the group's instances are highlighted.</summary>
        public bool IsHighlighted { get; } = isHighlighted;

        /// <summary>Gets the world-space sphere radius for the group in scene units.</summary>
        public float Radius { get; } = radius;

        /// <summary>Gets the material opacity for the group in 0..1.</summary>
        public float Opacity { get; } = opacity;

        /// <summary>Gets the shared rendered color for the group.</summary>
        public RenderColor Color { get; } = color;

        /// <summary>Gets the mutable per-instance transform list populated while iterating the lattice.</summary>
        public List<InstanceTransform> Instances { get; } = instances;
    }
}
