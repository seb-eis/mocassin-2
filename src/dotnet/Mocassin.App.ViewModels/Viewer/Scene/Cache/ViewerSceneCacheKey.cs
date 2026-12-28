// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Mocassin.Core.Project;
using Mocassin.Packages.Visualization;
using Mocassin.Rendering.Scenes;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Viewer.Scene.Cache;

/// <summary>
/// Deterministic content-based cache key for immutable viewer scene requests. The key covers source content,
/// occupancy/overlay inputs, presentation flags, render box, styles, and the selected target without runtime
/// object identity hashes.
/// </summary>
internal static class ViewerSceneCacheKey
{
    /// <summary>
    /// Computes the deterministic SHA-256 content key for a scene request.
    /// </summary>
    /// <param name="request">The scene source, presentation, and selection target.</param>
    /// <returns>The prefixed lowercase hexadecimal cache key.</returns>
    public static string Compute(ViewerSceneRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var builder = new StringBuilder(1024);
        AppendSource(builder, request.Source);
        AppendPresentation(builder, request.Presentation);
        builder.Append("|selected:");
        AppendTag(builder, request.SelectedTag);
        return "scene:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }

    private static void AppendSource(StringBuilder builder, ViewerSceneSource source)
    {
        switch (source)
        {
            case ProjectSceneSource project:
                builder.Append("project|doc=").Append(ContentHash(project.Project));
                builder.Append("|template=").Append(project.ParameterizationTemplateId?.ToString("D") ?? "none");
                builder.Append("|occupancy=");
                AppendOccupancy(builder, project.Occupancy);
                builder.Append("|overlay=");
                AppendOverlay(builder, project.Overlay);
                break;
            case StructureSceneSource structure:
                builder.Append("structure|doc=").Append(ContentHash(structure.PreviewProject));
                builder.Append("|struct=").Append(ContentHash(ProjectCanonicalizer.ToCanonicalJson(structure.PreviewProject with { Model = structure.PreviewProject.Model with { Structure = structure.Structure } })));
                builder.Append("|preview=").Append(structure.Preview.PositionList.Length)
                    .Append('/').Append(structure.Preview.CartesianPositions.Length)
                    .Append('/').Append(structure.Preview.Encoder.Positions.Length)
                    .Append('/').Append(structure.Preview.CellCountA)
                    .Append('/').Append(structure.Preview.CellCountB)
                    .Append('/').Append(structure.Preview.CellCountC);
                foreach (var position in structure.Preview.PositionList)
                {
                    builder.Append(';').Append(position.P).Append(':').Append(position.ReferenceSiteIndex)
                        .Append(':').Append(position.Fractional.A.ToString("R", CultureInfo.InvariantCulture))
                        .Append(',').Append(position.Fractional.B.ToString("R", CultureInfo.InvariantCulture))
                        .Append(',').Append(position.Fractional.C.ToString("R", CultureInfo.InvariantCulture));
                }

                foreach (var site in structure.Sites.OrderBy(static item => item.ReferenceSiteIndex))
                {
                    builder.Append("|site=").Append(site.ReferenceSiteIndex).Append(':').Append(site.Id.Value)
                        .Append(':').Append(site.Name).Append(':').Append(site.Fractional.A.ToString("R", CultureInfo.InvariantCulture))
                        .Append(',').Append(site.Fractional.B.ToString("R", CultureInfo.InvariantCulture))
                        .Append(',').Append(site.Fractional.C.ToString("R", CultureInfo.InvariantCulture))
                        .Append(':').Append(site.Stability).Append(':').Append(site.ParticleSetId.Value)
                        .Append(':').Append(string.Join(',', site.PositionPs));
                }

                builder.Append("|selectedSite=").Append(structure.SelectedSiteId?.ToString("D") ?? "none");
                builder.Append("|highlighted=").Append(string.Join(',', structure.HighlightedPositionPs.Order()));
                break;
            case TransitionSceneSource transition:
                builder.Append("transition|doc=").Append(ContentHash(transition.Project));
                builder.Append("|closure=").Append(ContentHash(ProjectCanonicalizer.ToCanonicalJson(transition.Project)) + ":" + transition.Transition.Kind + ":" + transition.Transition.Id);
                builder.Append("|ref=").Append(transition.Transition.Kind).Append(':').Append(transition.Transition.Id);
                builder.Append("|mode=").Append(transition.Mode);
                builder.Append("|selected=").Append(string.Join(',', transition.SelectedPathIndices ?? []));
                builder.Append("|structure=").Append(string.Join(';', transition.Structure.PositionList.Select(static position => position.P + ":" + position.ReferenceSiteIndex + ":" + position.Fractional.A.ToString("R", CultureInfo.InvariantCulture) + "," + position.Fractional.B.ToString("R", CultureInfo.InvariantCulture) + "," + position.Fractional.C.ToString("R", CultureInfo.InvariantCulture))));
                builder.Append("|preview=").Append(transition.Preview.ExpectedRuleCount).Append(':').Append(transition.Preview.CellCountA).Append(':').Append(transition.Preview.CellCountB).Append(':').Append(transition.Preview.CellCountC);
                foreach (var point in transition.Preview.ReferencePath)
                {
                    AppendFractional(builder, point);
                }

                foreach (var point in transition.Preview.ResolvedPath)
                {
                    builder.Append(';').Append(point.SiteId.Value).Append(':').Append(point.P).Append(':')
                        .Append(point.Encoding.A).Append(',').Append(point.Encoding.B).Append(',').Append(point.Encoding.C).Append(',').Append(point.Encoding.P)
                        .Append(':').Append(point.Stability).Append(':');
                    AppendFractional(builder, point.CanonicalPosition);
                }

                builder.Append("|expanded=").Append(transition.Preview.ExpandedPaths.Length);
                foreach (var path in transition.Preview.ExpandedPaths)
                {
                    builder.Append('[');
                    foreach (var item in path)
                    {
                        AppendFractional(builder, item);
                    }

                    builder.Append(']');
                }

                break;
            case ClusterSceneSource cluster:
                builder.Append("cluster-source|doc=").Append(ContentHash(cluster.Project));
                builder.Append("|id=").Append(cluster.ClusterId?.ToString("D") ?? "none");
                builder.Append("|selected=").Append(cluster.SelectedOffsetIndex?.ToString(CultureInfo.InvariantCulture) ?? "none");
                builder.Append("|center=").Append(cluster.Preview.CenterSiteId.Value).Append(':').Append(cluster.Preview.CenterP);
                AppendFractional(builder, cluster.Preview.CenterFractional);
                builder.Append('@').Append(cluster.Preview.CenterCartesian.X.ToString("R", CultureInfo.InvariantCulture))
                    .Append(',').Append(cluster.Preview.CenterCartesian.Y.ToString("R", CultureInfo.InvariantCulture))
                    .Append(',').Append(cluster.Preview.CenterCartesian.Z.ToString("R", CultureInfo.InvariantCulture));
                foreach (var point in cluster.Preview.Points)
                {
                    builder.Append("|point=").Append(point.OffsetIndex).Append(':').Append(point.P).Append(':').Append(point.Status)
                        .Append(':').Append(point.SiteId?.Value).Append(':').Append(point.DistanceAngstrom?.ToString("R", CultureInfo.InvariantCulture))
                        .Append(':').Append(point.IsFiltered).Append(':').Append(point.IsDuplicate).Append(':').Append(point.IsCentreEquivalent)
                        .Append(':').Append(point.Cartesian?.X.ToString("R", CultureInfo.InvariantCulture)).Append(',').Append(point.Cartesian?.Y.ToString("R", CultureInfo.InvariantCulture)).Append(',').Append(point.Cartesian?.Z.ToString("R", CultureInfo.InvariantCulture));
                    AppendFractional(builder, point.Offset);
                }

                break;
            case EnergyShellSceneSource shell:
                builder.Append("shell-source|doc=").Append(ContentHash(shell.Project));
                builder.Append("|centerSite=").Append(shell.Shell.CenterSiteId.Value);
                builder.Append("|centers=").Append(string.Join(',', shell.Shell.CenterPs));
                builder.Append("|cutoff=").Append(shell.CutoffAngstrom.ToString("R", CultureInfo.InvariantCulture));
                builder.Append("|selected=").Append(shell.SelectedFilterIndex?.ToString(CultureInfo.InvariantCulture) ?? "none");
                builder.Append("|effectiveIndices=").Append(string.Join(',', shell.EffectiveFilterStagedIndices.IsDefault ? [] : shell.EffectiveFilterStagedIndices));
                foreach (var filter in shell.EffectiveFilters)
                {
                    builder.Append("|filter=").Append(filter.Start.Value.ToString("R", CultureInfo.InvariantCulture)).Append(':')
                        .Append(filter.End.Value.ToString("R", CultureInfo.InvariantCulture)).Append(':')
                        .Append(filter.SiteAId.Value).Append(':').Append(filter.SiteBId.Value);
                }

                builder.Append("|structure=").Append(shell.Structure.PositionList.Length).Append('/').Append(shell.Structure.CartesianPositions.Length);
                foreach (var position in shell.Structure.PositionList)
                {
                    builder.Append(';').Append(position.P).Append(':').Append(position.ReferenceSiteIndex);
                    AppendFractional(builder, position.Fractional);
                }

                foreach (var point in shell.Shell.Points)
                {
                    builder.Append("|point=").Append(point.CenterP).Append(':').Append(point.SiteId.Value).Append(':').Append(point.PartnerP)
                        .Append(':').Append(point.DistanceAngstrom.ToString("R", CultureInfo.InvariantCulture))
                        .Append(':').Append(string.Join(',', point.FilterIndices))
                        .Append(':').Append(point.Offset.A).Append(',').Append(point.Offset.B).Append(',').Append(point.Offset.C).Append(',').Append(point.Offset.P)
                        .Append(':').Append(point.Cartesian.X.ToString("R", CultureInfo.InvariantCulture)).Append(',').Append(point.Cartesian.Y.ToString("R", CultureInfo.InvariantCulture)).Append(',').Append(point.Cartesian.Z.ToString("R", CultureInfo.InvariantCulture));
                }

                break;
            case LatticePreviewSceneSource lattice:
                builder.Append("lattice-preview|doc=").Append(ContentHash(lattice.Project));
                builder.Append("|snapshot=").Append(lattice.Snapshot?.ModelHash ?? "none").Append(':').Append(lattice.Snapshot?.ModelSignature ?? "none")
                    .Append(':').Append(lattice.Snapshot?.Particles.Length ?? 0).Append(':').Append(lattice.Snapshot?.Sites.Length ?? 0);
                builder.Append("|lattice=");
                if (lattice.Lattice is { } snapshot)
                {
                    builder.Append(snapshot.Kind).Append(':').Append(snapshot.SizeA).Append(':').Append(snapshot.SizeB).Append(':').Append(snapshot.SizeC)
                        .Append(':').Append(snapshot.PositionCount).Append(':').Append(snapshot.SourceIdentity).Append(':')
                        .Append(Convert.ToHexStringLower(SHA256.HashData(snapshot.Particles.IsDefault ? [] : snapshot.Particles.AsSpan())));
                }
                else
                {
                    builder.Append("none");
                }

                builder.Append("|default=").Append(lattice.UsesDefaultOccupancy);
                builder.Append("|diagnostics=").Append(string.Join(';', lattice.Diagnostics.Select(static item => item.Code + ":" + item.Severity + ":" + item.Message)));
                builder.Append("|warnings=").Append(string.Join(';', lattice.Warnings.IsDefault ? [] : lattice.Warnings));
                break;
            default:
                builder.Append("unknown|").Append(source.GetType().FullName);
                break;
        }
    }

    private static void AppendPresentation(StringBuilder builder, ViewerScenePresentation presentation)
    {
        builder.Append("|presentation=")
            .Append(presentation.Mode).Append(':')
            .Append(presentation.ShowCell).Append(':')
            .Append(presentation.ShowAtoms).Append(':')
            .Append(presentation.ShowTransitions).Append(':')
            .Append(presentation.ShowPairs).Append(':')
            .Append(presentation.ShowClusters).Append(':')
            .Append(presentation.ShowLabels).Append(':')
            .Append(presentation.ShowIndices).Append(':')
            .Append(presentation.ShowAxes).Append(':')
            .Append(presentation.ShowScaleBar).Append(':')
            .Append(presentation.TransitionPathMode).Append(':')
            .Append(string.Join(',', presentation.SelectedPathIndices ?? [])).Append(':')
            .Append(presentation.ShowPairEquivalents).Append(':')
            .Append(presentation.ShowClusterEquivalents).Append(':')
            .Append(presentation.ColorBlindSafePalette).Append(':')
            .Append(presentation.LightingPreset).Append(':')
            .Append(presentation.Quality).Append(':')
            .Append(presentation.ShowViewCube).Append(':')
            .Append(presentation.AtomScale.ToString("R", CultureInfo.InvariantCulture)).Append(':')
            .Append(presentation.BondRadius.ToString("R", CultureInfo.InvariantCulture)).Append(':')
            .Append(presentation.ArrowThickness.ToString("R", CultureInfo.InvariantCulture)).Append(':');
        AppendOverlay(builder, presentation.Overlay);
        builder.Append("|renderBox=");
        if (presentation.RenderBox is { } box)
        {
            builder.Append(box.Visible).Append(':').Append(JoinInvariant(box.Min)).Append(':').Append(JoinInvariant(box.Max));
        }
        else
        {
            builder.Append("project");
        }

        builder.Append("|focus=");
        if (presentation.FocusBounds is { } focus)
        {
            builder.Append(JoinVector3(focus.Min)).Append(':').Append(JoinVector3(focus.Max));
        }
        else
        {
            builder.Append("none");
        }

        builder.Append("|background=");
        if (presentation.Background is { } background)
        {
            builder.Append(background.R).Append(',').Append(background.G).Append(',').Append(background.B).Append(',').Append(background.A);
        }
        else
        {
            builder.Append("none");
        }

        builder.Append("|styles=");
        if (presentation.StyleOverrides is { } styles)
        {
            foreach (var pair in styles.ByCategory.OrderBy(static item => item.Key, StringComparer.Ordinal))
            {
                builder.Append("cat:").Append(pair.Key);
                AppendStyle(builder, pair.Value);
            }

            foreach (var pair in styles.ByObjectId.OrderBy(static item => item.Key))
            {
                builder.Append("obj:").Append(pair.Key.ToString("D"));
                AppendStyle(builder, pair.Value);
            }
        }
    }

    private static void AppendStyle(StringBuilder builder, ViewerObjectStyle style)
    {
        builder.Append('=').Append(style.Visible).Append(',').Append(style.Color?.R).Append(',').Append(style.Color?.G)
            .Append(',').Append(style.Color?.B).Append(',').Append(style.Color?.A)
            .Append(',').Append(style.Roughness?.ToString("R", CultureInfo.InvariantCulture))
            .Append(',').Append(style.Metallic?.ToString("R", CultureInfo.InvariantCulture))
            .Append(',').Append(style.Opacity?.ToString("R", CultureInfo.InvariantCulture))
            .Append(',').Append(style.Wireframe).Append(',').Append(style.Scale?.ToString("R", CultureInfo.InvariantCulture))
            .Append(',').Append(style.Quality).Append(';');
    }

    private static void AppendOccupancy(StringBuilder builder, ViewerOccupancyRequest occupancy)
    {
        switch (occupancy)
        {
            case ViewerOccupancyRequest.Default:
                builder.Append("Default");
                break;
            case ViewerOccupancyRequest.JobLattice job:
                builder.Append("Job:").Append(job.JobTemplateId.Value).Append(':').Append(job.CollectionIndex).Append(':').Append(job.ConfigIndex).Append(':').Append(job.JobIndex);
                break;
            case ViewerOccupancyRequest.PreviewLattice preview:
                builder.Append("Preview:").Append(preview.Request.A).Append(':').Append(preview.Request.B).Append(':').Append(preview.Request.C);
                foreach (var doping in preview.Dopings.IsDefault ? [] : preview.Dopings)
                {
                    builder.Append(':').Append(doping.DopingId.Value).Append('@').Append(doping.Fraction.ToString("R", CultureInfo.InvariantCulture));
                }

                break;
            default:
                builder.Append(occupancy.GetType().Name);
                break;
        }
    }

    private static void AppendOverlay(StringBuilder builder, ViewerEnergyOverlayOptions? overlay)
    {
        if (overlay is null)
        {
            builder.Append("none");
            return;
        }

        builder.Append(overlay.Enabled).Append(':').Append(overlay.TemplateId?.ToString("D") ?? "none")
            .Append(':').Append(overlay.TemplateName ?? "none")
            .Append(':').Append(overlay.MinimumEnergyEv.ToString("R", CultureInfo.InvariantCulture))
            .Append(':').Append(overlay.MaximumEnergyEv.ToString("R", CultureInfo.InvariantCulture));
    }

    private static void AppendTag(StringBuilder builder, SceneTag? tag)
    {
        if (tag is null)
        {
            builder.Append("none");
            return;
        }

        builder.Append(tag.Domain).Append('|').Append(tag.ObjectId?.ToString("D") ?? "none")
            .Append('|').Append(tag.StableId ?? "none").Append('|').Append(tag.Detail ?? "none");
        if (tag.Location is { } location)
        {
            builder.Append('|').Append(location.CellA).Append(',').Append(location.CellB).Append(',').Append(location.CellC)
                .Append(',').Append(location.PositionP).Append(',').Append(location.LinearIndex).Append(',').Append(location.InstanceIndex);
        }
    }

    private static string ContentHash(ProjectModel project) =>
        Convert.ToHexStringLower(SHA256.HashData(ProjectCanonicalizer.ToCanonicalUtf8(project)));

    private static string ContentHash(string canonical) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));

    private static void AppendFractional(StringBuilder builder, Mocassin.Core.Geometry.Fractional3 point) =>
        builder.Append('(').Append(point.A.ToString("R", CultureInfo.InvariantCulture)).Append(',')
            .Append(point.B.ToString("R", CultureInfo.InvariantCulture)).Append(',')
            .Append(point.C.ToString("R", CultureInfo.InvariantCulture)).Append(')');

    private static string JoinVector3(System.Numerics.Vector3 value) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{value.X.ToString("R", CultureInfo.InvariantCulture)},{value.Y.ToString("R", CultureInfo.InvariantCulture)},{value.Z.ToString("R", CultureInfo.InvariantCulture)}");

    private static string JoinInvariant(IReadOnlyList<double> values) =>
        string.Join(',', values.Select(static value => value.ToString("R", CultureInfo.InvariantCulture)));
}
