// SPDX-License-Identifier: MIT

using Mocassin.Rendering.Scenes;

namespace Mocassin.App.ViewModels.Viewer;

/// <summary>
/// Optional host callbacks for syncing local preview selection rows without coupling to a document.
/// </summary>
/// <param name="Selected">Invoked when a tag is picked or selected.</param>
/// <param name="Hovered">Invoked when the hovered tag changes.</param>
internal sealed record ViewerSelectionAdapter(
    Action<SceneTag?>? Selected = null,
    Action<SceneTag?>? Hovered = null);
