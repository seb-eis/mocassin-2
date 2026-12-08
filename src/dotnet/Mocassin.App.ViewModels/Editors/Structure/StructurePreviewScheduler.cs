// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Shell;

namespace Mocassin.App.ViewModels.Editors.Structure;

/// <summary>
/// Compatibility name for the structure editor's preview scheduler; the shared debounce implementation lives in
/// <see cref="PreviewScheduler"/>.
/// </summary>
internal sealed class StructurePreviewScheduler : PreviewScheduler
{
    /// <summary>
    /// Initializes a scheduler.
    /// </summary>
    /// <param name="timeProvider">The clock that drives the debounce.</param>
    /// <param name="dispatcher">The UI dispatcher for the apply callback.</param>
    /// <param name="delay">The debounce delay; defaults to 250 ms.</param>
    public StructurePreviewScheduler(
        TimeProvider timeProvider,
        IUiDispatcher dispatcher,
        TimeSpan? delay = null)
        : base(timeProvider, dispatcher, delay)
    {
    }
}
