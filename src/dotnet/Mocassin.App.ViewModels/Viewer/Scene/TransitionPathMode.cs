// SPDX-License-Identifier: MIT

namespace Mocassin.App.ViewModels.Viewer.Scene;

/// <summary>
/// Transition path expansion mode.
/// </summary>
internal enum TransitionPathMode
{
    /// <summary>Reference path only.</summary>
    None,

    /// <summary>Symmetry-equivalent unit-cell paths.</summary>
    Local,

    /// <summary>All periodic translations.</summary>
    Full,

    /// <summary>All periodic translations clipped to the render box.</summary>
    FullWithClip,
}
