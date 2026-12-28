// SPDX-License-Identifier: MIT

using Mocassin.Rendering.Scenes;

namespace Mocassin.App.ViewModels.Viewer.Scene;

/// <summary>
/// A typed scene source paired with presentation options and a selection target.
/// </summary>
/// <param name="Source">The typed source.</param>
/// <param name="Presentation">The presentation options.</param>
/// <param name="SelectedTag">An optional selection target applied after build.</param>
internal sealed record ViewerSceneRequest(
    ViewerSceneSource Source,
    ViewerScenePresentation Presentation,
    SceneTag? SelectedTag = null);
