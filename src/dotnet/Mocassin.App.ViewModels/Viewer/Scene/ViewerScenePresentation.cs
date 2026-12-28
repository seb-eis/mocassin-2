// SPDX-License-Identifier: MIT

using Mocassin.Core.Model;
using Mocassin.Rendering.Scenes;

namespace Mocassin.App.ViewModels.Viewer.Scene;

/// <summary>
/// Presentation flags and style options paired with a typed scene source.
/// </summary>
/// <param name="Mode">Embedded or full presentation.</param>
/// <param name="ShowCell">Whether the cell frame is shown.</param>
/// <param name="ShowAtoms">Whether atoms are shown.</param>
/// <param name="ShowTransitions">Whether transitions are shown.</param>
/// <param name="ShowPairs">Whether pair interactions are shown.</param>
/// <param name="ShowClusters">Whether clusters are shown.</param>
/// <param name="ShowLabels">Whether site labels are shown.</param>
/// <param name="ShowIndices">Whether position indices are shown.</param>
/// <param name="ShowAxes">Whether the axes triad guide is shown.</param>
/// <param name="ShowScaleBar">Whether the scale bar is shown.</param>
/// <param name="TransitionPathMode">The transition path expansion mode.</param>
/// <param name="SelectedPathIndices">Optional selected path indices.</param>
/// <param name="ShowPairEquivalents">Whether pair equivalent images are shown.</param>
/// <param name="ShowClusterEquivalents">Whether cluster equivalent centres are shown.</param>
/// <param name="Overlay">The energy overlay configuration.</param>
/// <param name="StyleOverrides">Optional effective style overrides.</param>
/// <param name="RenderBox">Optional render-box override; otherwise the project view settings are used.</param>
/// <param name="ColorBlindSafePalette">Whether species colors use the colorblind-safe palette.</param>
/// <param name="LightingPreset">The lighting preset.</param>
/// <param name="Quality">The mesh subdivision/quality preset.</param>
/// <param name="FocusBounds">Optional explicit focus bounds.</param>
/// <param name="Background">Optional resolved viewer background color.</param>
/// <param name="ShowViewCube">Whether the full-viewer view-cube guide is shown.</param>
/// <param name="AtomScale">Atom radius scale factor (0.25..4).</param>
/// <param name="BondRadius">Bond/cylinder radius scale factor (0.25..4).</param>
/// <param name="ArrowThickness">Arrow thickness scale factor (0.25..4).</param>
/// <param name="MsaaSampleCount">Requested MSAA sample count (backend capability decides whether supported).</param>
/// <param name="ShowRenderStats">Whether live render statistics should be displayed by the host.</param>
internal sealed record ViewerScenePresentation(
    ViewerSceneMode Mode = ViewerSceneMode.Full,
    bool ShowCell = true,
    bool ShowAtoms = true,
    bool ShowTransitions = true,
    bool ShowPairs = true,
    bool ShowClusters = true,
    bool ShowLabels = false,
    bool ShowIndices = false,
    bool ShowAxes = false,
    bool ShowScaleBar = false,
    TransitionPathMode TransitionPathMode = TransitionPathMode.None,
    IReadOnlyList<int>? SelectedPathIndices = null,
    bool ShowPairEquivalents = false,
    bool ShowClusterEquivalents = false,
    ViewerEnergyOverlayOptions? Overlay = null,
    ViewerStyleOverrides? StyleOverrides = null,
    RenderBoxSettings? RenderBox = null,
    bool ColorBlindSafePalette = false,
    LightingPreset LightingPreset = LightingPreset.Standard,
    int Quality = 1,
    Bounds3? FocusBounds = null,
    RenderColor? Background = null,
    bool ShowViewCube = true,
    double AtomScale = 1.0,
    double BondRadius = 1.0,
    double ArrowThickness = 1.0,
    int MsaaSampleCount = 1,
    bool ShowRenderStats = false)
{
    /// <summary>
    /// Gets the compact embedded preview defaults.
    /// </summary>
    public static ViewerScenePresentation Embedded { get; } = new(Mode: ViewerSceneMode.EmbeddedPreview, Quality: 0);
}
