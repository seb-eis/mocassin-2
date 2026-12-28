// SPDX-License-Identifier: MIT

using System.Text.Json.Serialization;
using Mocassin.Rendering.Scenes;

namespace Mocassin.App.ViewModels.Viewer.Settings;

/// <summary>
/// The additive app-local <c>viewer</c> settings block. It never stores project styles or camera state.
/// </summary>
internal sealed record ViewerSettings
{
    /// <summary>Gets the full-viewer quality preset.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<ViewerQualityPreset>))]
    public ViewerQualityPreset Quality { get; init; } = ViewerQualityPreset.Medium;

    /// <summary>Gets the embedded-preview quality preset.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<ViewerQualityPreset>))]
    public ViewerQualityPreset EmbeddedPreviewQuality { get; init; } = ViewerQualityPreset.Low;

    /// <summary>Gets a compatibility-parsed MSAA flag; MSAA is deferred and not applied.</summary>
    public bool Msaa { get; init; }

    /// <summary>Gets a compatibility-parsed FXAA flag; FXAA is deferred and not applied.</summary>
    public bool Fxaa { get; init; } = true;

    /// <summary>Gets a compatibility-parsed SSAO flag; SSAO is deferred and not applied.</summary>
    public bool Ssao { get; init; }

    /// <summary>Gets a value indicating whether render statistics are shown.</summary>
    [JsonPropertyName("renderStats")]
    public bool ShowRenderStats { get; init; }

    /// <summary>Gets a value indicating whether the axes triad is shown.</summary>
    [JsonPropertyName("axes")]
    public bool ShowAxes { get; init; } = true;

    /// <summary>Gets a value indicating whether the view cube is shown.</summary>
    [JsonPropertyName("viewCube")]
    public bool ShowViewCube { get; init; } = true;

    /// <summary>Gets a value indicating whether site labels are shown.</summary>
    [JsonPropertyName("labels")]
    public bool ShowLabels { get; init; }

    /// <summary>Gets the atom radius scale.</summary>
    public double AtomScale { get; init; } = 1.0;

    /// <summary>Gets the bond radius scale.</summary>
    public double BondRadius { get; init; } = 1.0;

    /// <summary>Gets the arrow thickness scale.</summary>
    public double ArrowThickness { get; init; } = 1.0;

    /// <summary>Gets the lighting preset.</summary>
    [JsonPropertyName("lighting")]
    [JsonConverter(typeof(JsonStringEnumConverter<LightingPreset>))]
    public LightingPreset LightingPreset { get; init; } = LightingPreset.Standard;

    /// <summary>Gets a value indicating whether the colorblind-safe species palette is active.</summary>
    public bool ColorBlindSafePalette { get; init; }

    /// <summary>Gets the default background key: theme, dark, light, transparent, or a color.</summary>
    [JsonPropertyName("background")]
    public string DefaultBackground { get; init; } = "theme";

    /// <summary>Gets the last selected preset name.</summary>
    public string Preset { get; init; } = "Structure";

    /// <summary>Gets a value indicating whether transitions are shown in the full viewer.</summary>
    [JsonPropertyName("transitions")]
    public bool ShowTransitions { get; init; } = true;

    /// <summary>Gets a value indicating whether pair interactions are shown.</summary>
    [JsonPropertyName("pairs")]
    public bool ShowPairs { get; init; } = true;

    /// <summary>Gets a value indicating whether clusters are shown.</summary>
    [JsonPropertyName("clusters")]
    public bool ShowClusters { get; init; } = true;

    /// <summary>Gets the documented defaults.</summary>
    public static ViewerSettings Default { get; } = new();

    /// <summary>
    /// Applies one named deterministic presentation preset.
    /// </summary>
    /// <param name="name">Structure, Transitions, Interactions, or Publication.</param>
    /// <returns>The preset-applied settings.</returns>
    public ViewerSettings ApplyPreset(string name)
    {
        var preset = string.IsNullOrWhiteSpace(name) ? Preset : name.Trim();
        return preset.ToLowerInvariant() switch
        {
            "transitions" => this with
            {
                Preset = "Transitions",
                ShowTransitions = true,
                ShowLabels = true,
                ShowClusters = false,
                Quality = ViewerQualityPreset.Medium,
                LightingPreset = LightingPreset.HighContrast,
            },
            "interactions" => this with
            {
                Preset = "Interactions",
                ShowPairs = true,
                ShowClusters = true,
                ShowTransitions = false,
                ShowLabels = true,
                Quality = ViewerQualityPreset.High,
                LightingPreset = LightingPreset.Studio,
            },
            "publication" => this with
            {
                Preset = "Publication",
                ShowLabels = true,
                ShowAxes = false,
                ShowViewCube = false,
                ShowRenderStats = false,
                Quality = ViewerQualityPreset.High,
                Msaa = true,
                Fxaa = true,
                DefaultBackground = "transparent",
                LightingPreset = LightingPreset.Studio,
            },
            _ => this with
            {
                Preset = "Structure",
                ShowTransitions = true,
                ShowPairs = false,
                ShowClusters = false,
                ShowLabels = false,
                ShowAxes = true,
                ShowViewCube = true,
                Quality = ViewerQualityPreset.Medium,
                LightingPreset = LightingPreset.Standard,
            },
        };
    }
}
