// SPDX-License-Identifier: MIT

namespace Mocassin.App.ViewModels.Viewer.Scene;

/// <summary>
/// The presentation density of a viewer instance.
/// </summary>
internal enum ViewerSceneMode
{
    /// <summary>Compact embedded preview without document chrome.</summary>
    EmbeddedPreview,

    /// <summary>Full document viewer with toolbar and settings.</summary>
    Full,
}
