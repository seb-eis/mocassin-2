// SPDX-License-Identifier: MIT

namespace Mocassin.App.ViewModels.Viewer.Settings;

/// <summary>
/// App-local viewer mesh and effect quality preset.
/// </summary>
internal enum ViewerQualityPreset
{
    /// <summary>Low quality: impostors, no MSAA, compact labels.</summary>
    Low,

    /// <summary>Medium quality: moderate sphere subdivision.</summary>
    Medium,

    /// <summary>High quality: higher subdivision and optional effects.</summary>
    High,
}
