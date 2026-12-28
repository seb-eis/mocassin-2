// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Viewer.Scene;
using Mocassin.Core.Model;
using Mocassin.Rendering.Scenes;
using ProjectModel = Mocassin.Core.Project.Project;

// The renderer scene namespace is singular; alias the project-facing namespace to avoid ambiguity.
namespace Mocassin.App.ViewModels.Viewer.Settings;

/// <summary>
/// Converts project and app-local style state into backend-neutral render style overrides.
/// </summary>
internal static class ViewerStyleResolver
{
    /// <summary>
    /// Resolves effective per-object style overrides from project view settings.
    /// </summary>
    /// <param name="project">The immutable project snapshot supplying authored object styles.</param>
    /// <param name="presentation">Reserved presentation context for style resolution.</param>
    /// <returns>Object-id keyed render overrides with no category entries.</returns>
    public static ViewerStyleOverrides FromProject(
        ProjectModel project,
        ViewerScenePresentation? presentation = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        var byObject = new Dictionary<Guid, ViewerObjectStyle>();
        foreach (var style in project.ViewSettings.ObjectStyles.IsDefault ? [] : project.ViewSettings.ObjectStyles)
        {
            byObject[style.ObjectId] = Convert(style);
        }

        return new ViewerStyleOverrides(
            new Dictionary<string, ViewerObjectStyle>(StringComparer.Ordinal),
            byObject);
    }

    /// <summary>
    /// Converts one persisted object style to a render override.
    /// </summary>
    /// <param name="style">The authored project object style.</param>
    /// <returns>
    /// A render override with clamped roughness/opacity/scale values; material presets fill roughness or metallic
    /// values when explicit fields are absent.
    /// </returns>
    public static ViewerObjectStyle Convert(ObjectStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        var material = style.Material?.Trim().ToLowerInvariant();
        return new ViewerObjectStyle(
            style.Visible,
            string.IsNullOrWhiteSpace(style.Color) ? null : ParseColor(style.Color),
            style.Roughness is { } roughness
                ? (float)Math.Clamp(roughness, 0.0, 1.0)
                : material switch
                {
                    "glossy" => 0.15f,
                    "matte" => 0.95f,
                    _ => null,
                },
            material == "metallic" ? 0.85f : null,
            style.Opacity is { } opacity ? (float)Math.Clamp(opacity, 0.0, 1.0) : null,
            style.Wireframe,
            (float)Math.Clamp(style.Scale, 0.1, 10.0),
            null);
    }

    /// <summary>
    /// Maps a named background key to a renderer color. Null means the theme default.
    /// </summary>
    /// <param name="key">The background key or hex color: theme, dark, light, transparent, or #RRGGBB/#RRGGBBAA.</param>
    /// <param name="highContrast">Whether an unparsable key resolves to opaque black instead of the theme default.</param>
    /// <returns>The resolved color, or <see langword="null"/> for the theme default.</returns>
    public static RenderColor? ResolveBackground(string? key, bool highContrast = false)
    {
        if (string.IsNullOrWhiteSpace(key) || string.Equals(key, "theme", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return key.Trim().ToLowerInvariant() switch
        {
            "dark" => new RenderColor(24, 27, 34),
            "light" => new RenderColor(246, 247, 250),
            "transparent" => new RenderColor(0, 0, 0, 0),
            _ => ParseColor(key) ?? (highContrast ? new RenderColor(0, 0, 0) : null),
        };
    }

    /// <summary>
    /// Parses a hex color key.
    /// </summary>
    /// <param name="color">An optional #RRGGBB or #RRGGBBAA color key.</param>
    /// <returns>The parsed color, or <see langword="null"/> when the input is blank or malformed.</returns>
    public static RenderColor? ParseColor(string? color)
    {
        if (string.IsNullOrWhiteSpace(color))
        {
            return null;
        }

        var text = color.Trim();
        if (text.StartsWith('#'))
        {
            text = text[1..];
        }

        if (text.Length is not (6 or 8) ||
            !uint.TryParse(text, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var value))
        {
            return null;
        }

        return text.Length == 8
            ? new RenderColor((byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value)
            : new RenderColor((byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }
}
