// SPDX-License-Identifier: MIT

using CommunityToolkit.Mvvm.ComponentModel;
using Mocassin.App.ViewModels.Viewer.Settings;
using Mocassin.Rendering.Scenes;

namespace Mocassin.App.ViewModels.Settings.Dialog;

/// <summary>
/// App-local viewer presentation settings editing and validation for the settings dialog.
/// </summary>
internal sealed partial class SettingsViewModel
{
    [ObservableProperty]
    private ViewerQualityPreset viewerQuality = ViewerQualityPreset.Medium;

    [ObservableProperty]
    private ViewerQualityPreset viewerEmbeddedQuality = ViewerQualityPreset.Low;

    [ObservableProperty]
    private bool viewerShowRenderStats;

    [ObservableProperty]
    private bool viewerShowViewCube = true;

    [ObservableProperty]
    private bool viewerShowLabels;

    [ObservableProperty]
    private bool viewerShowAxes = true;

    [ObservableProperty]
    private bool viewerColorBlindSafePalette;

    [ObservableProperty]
    private double viewerAtomScale = 1.0;

    [ObservableProperty]
    private double viewerBondRadius = 1.0;

    [ObservableProperty]
    private double viewerArrowThickness = 1.0;

    [ObservableProperty]
    private LightingPreset viewerLighting = LightingPreset.Standard;

    [ObservableProperty]
    private string viewerDefaultBackground = "theme";

    /// <summary>Gets the viewer quality choices.</summary>
    public IReadOnlyList<ViewerQualityPreset> ViewerQualityChoices { get; } =
        [ViewerQualityPreset.Low, ViewerQualityPreset.Medium, ViewerQualityPreset.High];

    /// <summary>Gets the lighting preset choices.</summary>
    public IReadOnlyList<LightingPreset> ViewerLightingChoices { get; } =
        [LightingPreset.Standard, LightingPreset.HighContrast, LightingPreset.Studio];

    private void LoadViewer(ViewerSettings viewer)
    {
        ViewerQuality = viewer.Quality;
        ViewerEmbeddedQuality = viewer.EmbeddedPreviewQuality;
        ViewerShowRenderStats = viewer.ShowRenderStats;
        ViewerShowViewCube = viewer.ShowViewCube;
        ViewerShowLabels = viewer.ShowLabels;
        ViewerShowAxes = viewer.ShowAxes;
        ViewerColorBlindSafePalette = viewer.ColorBlindSafePalette;
        ViewerAtomScale = viewer.AtomScale;
        ViewerBondRadius = viewer.BondRadius;
        ViewerArrowThickness = viewer.ArrowThickness;
        ViewerLighting = viewer.LightingPreset;
        ViewerDefaultBackground = viewer.DefaultBackground;
    }

    private bool TryValidateViewer()
    {
        if (!TryValidateScale(ViewerAtomScale, "Atom scale") ||
            !TryValidateScale(ViewerBondRadius, "Bond radius") ||
            !TryValidateScale(ViewerArrowThickness, "Arrow thickness"))
        {
            return false;
        }

        return true;
    }

    private bool TryValidateScale(double value, string label)
    {
        if (!double.IsFinite(value) || value < 0.25 || value > 4.0)
        {
            ErrorMessage = $"{label} must be between 0.25 and 4.0.";
            return false;
        }

        return true;
    }

    private ViewerSettings ApplyViewerEdits(ViewerSettings current) => current with
    {
        Quality = ViewerQuality,
        EmbeddedPreviewQuality = ViewerEmbeddedQuality,
        ShowRenderStats = ViewerShowRenderStats,
        ShowViewCube = ViewerShowViewCube,
        ShowLabels = ViewerShowLabels,
        ShowAxes = ViewerShowAxes,
        ColorBlindSafePalette = ViewerColorBlindSafePalette,
        AtomScale = ViewerAtomScale,
        BondRadius = ViewerBondRadius,
        ArrowThickness = ViewerArrowThickness,
        LightingPreset = ViewerLighting,
        DefaultBackground = string.IsNullOrWhiteSpace(ViewerDefaultBackground) ? "theme" : ViewerDefaultBackground.Trim(),
    };
}
