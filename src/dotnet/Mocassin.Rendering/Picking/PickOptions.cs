// SPDX-License-Identifier: MIT

#pragma warning disable CS1591 // Public rendering contracts are documented in the design and XML summaries.

namespace Mocassin.Rendering.Picking;

/// <summary>
/// Picking filters.
/// </summary>
public readonly record struct PickOptions(bool VisibleOnly = true, bool PickableOnly = true, float NormalizedRadius = 0f)
{
    /// <summary>
    /// Initializes the default pick options.
    /// </summary>
    public PickOptions()
        : this(true, true, 0f)
    {
    }
}
