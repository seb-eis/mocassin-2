// SPDX-License-Identifier: MIT

using System.Text.Json;

namespace Mocassin.App.ViewModels.Viewer.Settings;

/// <summary>
/// Tolerant reader for the additive app-local <c>viewer</c> settings block.
/// </summary>
internal static class ViewerSettingsJsonReader
{
    /// <summary>
    /// Reads the optional viewer block from the settings root.
    /// </summary>
    /// <param name="root">The root JSON object of the app-local settings document.</param>
    /// <param name="warnings">The warning list receiving one entry per rejected field.</param>
    /// <returns>The parsed viewer settings, falling back per field to documented defaults.</returns>
    public static ViewerSettings Read(JsonElement root, List<string> warnings)
    {
        if (!root.TryGetProperty("viewer", out var element))
        {
            return ViewerSettings.Default;
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            warnings.Add("viewer was not an object; the defaults were used.");
            return ViewerSettings.Default;
        }

        var defaults = ViewerSettings.Default;
        return new ViewerSettings
        {
            Quality = ReadEnum(element, "quality", defaults.Quality, warnings),
            EmbeddedPreviewQuality = ReadEnum(element, "embeddedPreviewQuality", defaults.EmbeddedPreviewQuality, warnings),
            Msaa = ReadBool(element, "msaa", defaults.Msaa, warnings),
            Fxaa = ReadBool(element, "fxaa", defaults.Fxaa, warnings),
            Ssao = ReadBool(element, "ssao", defaults.Ssao, warnings),
            ShowRenderStats = ReadBool(element, "renderStats", defaults.ShowRenderStats, warnings),
            ShowAxes = ReadBool(element, "axes", defaults.ShowAxes, warnings),
            ShowViewCube = ReadBool(element, "viewCube", defaults.ShowViewCube, warnings),
            ShowLabels = ReadBool(element, "labels", defaults.ShowLabels, warnings),
            AtomScale = ReadRange(element, "atomScale", defaults.AtomScale, 0.25, 4.0, warnings),
            BondRadius = ReadRange(element, "bondRadius", defaults.BondRadius, 0.25, 4.0, warnings),
            ArrowThickness = ReadRange(element, "arrowThickness", defaults.ArrowThickness, 0.25, 4.0, warnings),
            LightingPreset = ReadEnum(element, "lighting", defaults.LightingPreset, warnings),
            ColorBlindSafePalette = ReadBool(element, "colorBlindSafePalette", defaults.ColorBlindSafePalette, warnings),
            DefaultBackground = ReadString(element, "background", defaults.DefaultBackground, warnings),
            Preset = ReadString(element, "preset", defaults.Preset, warnings),
            ShowTransitions = ReadBool(element, "transitions", defaults.ShowTransitions, warnings),
            ShowPairs = ReadBool(element, "pairs", defaults.ShowPairs, warnings),
            ShowClusters = ReadBool(element, "clusters", defaults.ShowClusters, warnings),
        };
    }

    private static bool ReadBool(JsonElement parent, string name, bool fallback, List<string> warnings)
    {
        if (!parent.TryGetProperty(name, out var element))
        {
            return fallback;
        }

        if (element.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            return element.GetBoolean();
        }

        warnings.Add($"viewer.{name} was not a boolean; the default was used.");
        return fallback;
    }

    private static double ReadRange(
        JsonElement parent,
        string name,
        double fallback,
        double minimum,
        double maximum,
        List<string> warnings)
    {
        if (!parent.TryGetProperty(name, out var element))
        {
            return fallback;
        }

        if (element.ValueKind == JsonValueKind.Number &&
            element.TryGetDouble(out var value) &&
            double.IsFinite(value) &&
            value >= minimum &&
            value <= maximum)
        {
            return value;
        }

        warnings.Add($"viewer.{name} was outside {minimum}–{maximum}; the default was used.");
        return fallback;
    }

    private static string ReadString(JsonElement parent, string name, string fallback, List<string> warnings)
    {
        if (!parent.TryGetProperty(name, out var element))
        {
            return fallback;
        }

        if (element.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(element.GetString()))
        {
            return element.GetString()!;
        }

        warnings.Add($"viewer.{name} was invalid; the default was used.");
        return fallback;
    }

    private static TEnum ReadEnum<TEnum>(JsonElement parent, string name, TEnum fallback, List<string> warnings)
        where TEnum : struct, Enum
    {
        if (!parent.TryGetProperty(name, out var element))
        {
            return fallback;
        }

        if (element.ValueKind == JsonValueKind.String &&
            Enum.TryParse<TEnum>(element.GetString(), ignoreCase: true, out var parsed) &&
            Enum.IsDefined(parsed))
        {
            return parsed;
        }

        warnings.Add($"viewer.{name} was invalid; the default was used.");
        return fallback;
    }
}
