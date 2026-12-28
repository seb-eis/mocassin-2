// SPDX-License-Identifier: MIT

namespace Mocassin.Rendering.Picking;

/// <summary>
/// Picking filters and hit tolerance.
/// </summary>
/// <param name="VisibleOnly">Whether nodes marked invisible are skipped.</param>
/// <param name="PickableOnly">Whether nodes opted out of picking are skipped.</param>
/// <param name="NormalizedRadius">An extra tolerance relative to the primitive size; zero uses exact geometry with a line-radius floor.</param>
/// <remarks>
/// Use <c>new PickOptions()</c> for the defaults. <c>default(PickOptions)</c> has all-false flags and is normalized
/// by <see cref="Picker"/> to the default true/true/zero options.
/// </remarks>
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
