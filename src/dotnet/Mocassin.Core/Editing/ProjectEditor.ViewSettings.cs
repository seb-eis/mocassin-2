// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Mocassin.Core.Model;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.Core.Editing;

/// <summary>
/// Typed view-settings mutations over the immutable project.
/// </summary>
public sealed partial class ProjectEditor
{
    /// <summary>
    /// Sets the persisted camera state.
    /// </summary>
    /// <param name="project">The current project.</param>
    /// <param name="camera">The camera settings.</param>
    /// <returns>The edit result.</returns>
    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Typed ProjectEditor operation contract.")]
    public ProjectEditResult SetViewCamera(ProjectModel project, CameraSettings camera)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(camera);
        return Apply(project, "Set view camera", current => current with
        {
            ViewSettings = new ViewSettings(
                camera,
                current.ViewSettings.RenderBox,
                current.ViewSettings.Background,
                current.ViewSettings.ObjectStyles),
        });
    }

    /// <summary>
    /// Sets the persisted render box.
    /// </summary>
    /// <param name="project">The current project.</param>
    /// <param name="renderBox">The render-box settings.</param>
    /// <returns>The edit result.</returns>
    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Typed ProjectEditor operation contract.")]
    public ProjectEditResult SetRenderBox(ProjectModel project, RenderBoxSettings renderBox)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(renderBox);
        return Apply(project, "Set render box", current => current with
        {
            ViewSettings = new ViewSettings(
                current.ViewSettings.Camera,
                renderBox,
                current.ViewSettings.Background,
                current.ViewSettings.ObjectStyles),
        });
    }

    /// <summary>
    /// Sets the optional background key.
    /// </summary>
    /// <param name="project">The current project.</param>
    /// <param name="background">The background key, or null for the theme default.</param>
    /// <returns>The edit result.</returns>
    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Typed ProjectEditor operation contract.")]
    public ProjectEditResult SetViewBackground(ProjectModel project, string? background)
    {
        ArgumentNullException.ThrowIfNull(project);
        return Apply(project, "Set view background", current => current with
        {
            ViewSettings = new ViewSettings(
                current.ViewSettings.Camera,
                current.ViewSettings.RenderBox,
                background,
                current.ViewSettings.ObjectStyles),
        });
    }

    /// <summary>
    /// Adds or replaces one per-object style by stable object identifier.
    /// </summary>
    /// <param name="project">The current project.</param>
    /// <param name="style">The object style.</param>
    /// <returns>The edit result.</returns>
    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Typed ProjectEditor operation contract.")]
    public ProjectEditResult SetObjectStyle(ProjectModel project, ObjectStyle style)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(style);
        return Apply(project, "Set object style", current =>
        {
            var styles = current.ViewSettings.ObjectStyles.IsDefault
                ? ImmutableArray<ObjectStyle>.Empty
                : current.ViewSettings.ObjectStyles;
            var index = -1;
            for (var candidate = 0; candidate < styles.Length; candidate++)
            {
                if (styles[candidate].ObjectId == style.ObjectId)
                {
                    index = candidate;
                    break;
                }
            }

            var next = index >= 0
                ? styles.SetItem(index, style)
                : styles.Add(style);
            return current with
            {
                ViewSettings = new ViewSettings(
                    current.ViewSettings.Camera,
                    current.ViewSettings.RenderBox,
                    current.ViewSettings.Background,
                    next),
            };
        });
    }

    /// <summary>
    /// Removes one per-object style by stable object identifier.
    /// </summary>
    /// <param name="project">The current project.</param>
    /// <param name="objectId">The object identifier.</param>
    /// <returns>The edit result.</returns>
    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Typed ProjectEditor operation contract.")]
    public ProjectEditResult RemoveObjectStyle(ProjectModel project, Guid objectId)
    {
        ArgumentNullException.ThrowIfNull(project);
        return Apply(project, "Remove object style", current =>
        {
            var styles = current.ViewSettings.ObjectStyles.IsDefault
                ? ImmutableArray<ObjectStyle>.Empty
                : current.ViewSettings.ObjectStyles;
            var next = styles.RemoveAll(item => item.ObjectId == objectId);
            return next.Length == styles.Length
                ? current
                : current with
                {
                    ViewSettings = new ViewSettings(
                        current.ViewSettings.Camera,
                        current.ViewSettings.RenderBox,
                        current.ViewSettings.Background,
                        next),
                };
        });
    }

    /// <summary>
    /// Clears every per-object style.
    /// </summary>
    /// <param name="project">The current project.</param>
    /// <returns>The edit result.</returns>
    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Typed ProjectEditor operation contract.")]
    public ProjectEditResult ResetObjectStyles(ProjectModel project)
    {
        ArgumentNullException.ThrowIfNull(project);
        return Apply(project, "Reset object styles", current => current with
        {
            ViewSettings = new ViewSettings(
                current.ViewSettings.Camera,
                current.ViewSettings.RenderBox,
                current.ViewSettings.Background,
                []),
        });
    }
}
