// SPDX-License-Identifier: MIT

using Mocassin.Rendering.Backend;
using Mocassin.Rendering.Backend.Sessions;

namespace Mocassin.App.ViewModels.Viewer;

/// <summary>
/// The backend-neutral renderer state exposed by a host to its viewer view model.
/// </summary>
/// <param name="Selection">The selected backend, if acquired.</param>
/// <param name="Status">The backend status.</param>
/// <param name="ReasonCode">The status/fallback reason code.</param>
/// <param name="Message">The diagnostic message.</param>
/// <param name="IsFallback">Whether the software fallback is active on Windows/Linux.</param>
/// <param name="IsPlatformDefault">Whether software is the normal platform mode (macOS/headless).</param>
/// <param name="StatusText">The short status text.</param>
/// <param name="HelpText">The explanatory help text.</param>
internal sealed record ViewerRenderStatus(
    RenderBackendSelection? Selection,
    RenderBackendStatus Status,
    string? ReasonCode,
    string? Message,
    bool IsFallback,
    bool IsPlatformDefault,
    string StatusText,
    string HelpText)
{
    /// <summary>
    /// Gets the capabilities reported by the acquired backend, including the selected adapter and device type.
    /// </summary>
    public RenderBackendCapabilities? Capabilities { get; init; }

    /// <summary>
    /// Gets the initial uninitialized state.
    /// </summary>
    public static ViewerRenderStatus Uninitialized { get; } = new(
        null,
        RenderBackendStatus.Uninitialized,
        null,
        null,
        false,
        false,
        "Renderer not initialized",
        "The renderer is acquired when the viewer becomes visible.");

    /// <summary>
    /// Creates a status from a backend selection.
    /// </summary>
    public static ViewerRenderStatus FromSelection(RenderBackendSelection selection, RenderBackendStatus status) =>
        new(
            selection,
            status,
            selection.ReasonCode,
            null,
            selection.IsFallback,
            selection.IsPlatformDefault,
            selection.StatusText,
            selection.HelpText);
}
