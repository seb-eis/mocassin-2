// SPDX-License-Identifier: MIT

using System.Text.Json;
using Mocassin.App.ViewModels.Viewer.Scene;
using Mocassin.Rendering.Export;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Viewer.Export;

/// <summary>
/// Serializes the deterministic full-viewer scene summary document.
/// </summary>
internal static class ViewerSceneSummaryExporter
{
    private static readonly JsonSerializerOptions options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    /// <summary>
    /// Builds the deterministic viewer scene summary JSON.
    /// </summary>
    /// <param name="project">The immutable project snapshot supplying identity and authored view styles.</param>
    /// <param name="result">The latest scene result, or null when no scene has been built.</param>
    /// <param name="camera">The active render camera.</param>
    /// <param name="selection">The current typed selection.</param>
    /// <param name="rendererMode">The active renderer mode label.</param>
    /// <param name="rendererFallbackReason">The fallback or status reason, when any.</param>
    /// <param name="settings">The app-local viewer settings contributing presentation flags.</param>
    /// <returns>The deterministic camelCase JSON document with no timestamps.</returns>
    public static string ToJson(
        ProjectModel project,
        ViewerSceneResult? result,
        Mocassin.Rendering.Cameras.Camera camera,
        Mocassin.App.ViewModels.Viewer.ViewerSelection selection,
        string rendererMode,
        string? rendererFallbackReason,
        Mocassin.App.ViewModels.Viewer.Settings.ViewerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(camera);
        ArgumentNullException.ThrowIfNull(selection);
        ArgumentNullException.ThrowIfNull(settings);
        var sceneSummary = result?.Scene is { } scene
            ? SceneSummary.From(scene, camera, rendererMode, rendererFallbackReason)
            : null;
        var counts = result?.Statistics ?? new ViewerSceneStatistics(0, 0, 0, 0, 0, 0, 0, 0);
        var document = new SummaryDocument(
            "viewer-scene-summary/1",
            project.Metadata.ProjectId,
            project.Metadata.Name,
            result?.ModelHash,
            result?.ModelSignature,
            result?.Energy is null ? null : result.Energy.TemplateId,
            result?.Energy?.TemplateName,
            result?.Energy?.TemplateSignature,
            result?.Energy?.ParameterizationSignature,
            result?.Energy is not null,
            result?.Lattice?.Kind.ToString(),
            result?.Lattice?.SourceIdentity,
            camera.Position.X,
            camera.Position.Y,
            camera.Position.Z,
            camera.Target.X,
            camera.Target.Y,
            camera.Target.Z,
            camera.Projection.ToString(),
            project.ViewSettings.RenderBox.Min.IsDefaultOrEmpty ? [] : project.ViewSettings.RenderBox.Min.ToArray(),
            project.ViewSettings.RenderBox.Max.IsDefaultOrEmpty ? [] : project.ViewSettings.RenderBox.Max.ToArray(),
            project.ViewSettings.RenderBox.Visible,
            result?.Scene?.VisibleCategories.ToArray() ?? [],
            settings.Quality.ToString(),
            settings.Preset,
            settings.ShowLabels,
            settings.ShowAxes,
            settings.ShowViewCube,
            counts,
            selection.Tags.Select(static tag => new SummaryTag(tag.Domain, tag.ObjectId, tag.StableId, tag.Detail, tag.Location)).ToArray(),
            rendererMode,
            rendererFallbackReason,
            sceneSummary?.Options.Indices,
            sceneSummary?.Options.RenderBox,
            sceneSummary?.Options.ScaleBar,
            project.ViewSettings.ObjectStyles
                .OrderBy(static style => style.ObjectId)
                .Select(static style => new SummaryStyle(
                    style.ObjectId,
                    style.Visible,
                    style.Color,
                    style.Material,
                    style.Scale,
                    style.Wireframe,
                    style.Opacity,
                    style.Roughness,
                    style.AdditionalProperties
                        .OrderBy(static property => property.Key, StringComparer.Ordinal)
                        .ToDictionary(
                            static property => property.Key,
                            static property => property.Value.Kind switch
                            {
                                Mocassin.Core.Model.StyleValueKind.Number => (object)property.Value.NumberValue,
                                Mocassin.Core.Model.StyleValueKind.Boolean => property.Value.BooleanValue,
                                _ => property.Value.StringValue ?? string.Empty,
                            },
                            StringComparer.Ordinal)))
                .ToArray(),
            sceneSummary?.Version);
        return JsonSerializer.Serialize(document, options);
    }

    /// <summary>
    /// Root JSON document for the deterministic viewer scene summary.
    /// </summary>
    private sealed record SummaryDocument(
        string Format,
        Guid ProjectId,
        string ProjectName,
        string? ModelHash,
        string? ModelSignature,
        Guid? TemplateId,
        string? TemplateName,
        string? TemplateSignature,
        string? ParameterizationSignature,
        bool OverlayAvailable,
        string? Occupancy,
        string? OccupancySource,
        float CameraX,
        float CameraY,
        float CameraZ,
        float TargetX,
        float TargetY,
        float TargetZ,
        string Projection,
        double[] RenderBoxMin,
        double[] RenderBoxMax,
        bool RenderBoxVisible,
        string[] VisibleCategories,
        string Quality,
        string Preset,
        bool Labels,
        bool Axes,
        bool ViewCube,
        ViewerSceneStatistics Counts,
        SummaryTag[] Selection,
        string RendererMode,
        string? FallbackReason,
        bool? Indices,
        bool? RenderBox,
        bool? ScaleBar,
        SummaryStyle[] Styles,
        string? SceneSummaryVersion);

    /// <summary>
    /// Serialized selection tag entry.
    /// </summary>
    /// <param name="Domain">The tag domain.</param>
    /// <param name="ObjectId">The optional stable project object identifier.</param>
    /// <param name="StableId">The optional non-GUID stable identifier.</param>
    /// <param name="Detail">The optional display detail.</param>
    /// <param name="Location">The optional cell and position location.</param>
    private sealed record SummaryTag(
        string Domain,
        Guid? ObjectId,
        string? StableId,
        string? Detail,
        Mocassin.Rendering.Scenes.SceneLocation? Location);

    /// <summary>
    /// Serialized authored project object style entry.
    /// </summary>
    /// <param name="ObjectId">The stable project object identifier.</param>
    /// <param name="Visible">The authored visibility flag.</param>
    /// <param name="Color">The optional color key.</param>
    /// <param name="Material">The optional material preset name.</param>
    /// <param name="Scale">The authored scale multiplier.</param>
    /// <param name="Wireframe">The authored wireframe flag.</param>
    /// <param name="Opacity">The optional opacity in 0..1.</param>
    /// <param name="Roughness">The optional roughness in 0..1.</param>
    /// <param name="AdditionalProperties">Ordinal-sorted additional style properties.</param>
    private sealed record SummaryStyle(
        Guid ObjectId,
        bool Visible,
        string? Color,
        string? Material,
        double Scale,
        bool Wireframe,
        double? Opacity,
        double? Roughness,
        Dictionary<string, object> AdditionalProperties);
}
