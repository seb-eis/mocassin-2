// SPDX-License-Identifier: MIT

using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Mocassin.Rendering.Backend;
using Mocassin.Rendering.Backend.Sessions;
using Mocassin.Rendering.Backend.Software;
using Mocassin.Rendering.Backend.Vulkan;

namespace Mocassin.App.Views.Platform;

/// <summary>
/// App/Views-owned registry that maps one TopLevel to one window render session and scheduler.
/// </summary>
/// <remarks>
/// Contexts are held in a conditional weak table keyed by the top-level window, so closing a window releases its
/// session service and scheduler. The static force/override properties exist for deterministic headless tests and
/// must not be set in production.
/// </remarks>
internal static class AvaloniaRenderWindowRegistry
{
    private static readonly ConditionalWeakTable<TopLevel, WindowRenderContext> contexts = new();

    /// <summary>
    /// Gets or creates the render context for a top-level window.
    /// </summary>
    /// <param name="topLevel">The owning top-level window.</param>
    /// <returns>The per-window session service, selection, and scheduler.</returns>
    public static WindowRenderContext GetOrCreate(TopLevel topLevel)
    {
        ArgumentNullException.ThrowIfNull(topLevel);
        return contexts.GetValue(topLevel, static _ => Create());
    }

    /// <summary>
    /// Gets or sets a test-only override that selects the deterministic software backend on headless tests.
    /// </summary>
    internal static bool ForceSoftwareForTests { get; set; }

    /// <summary>
    /// Gets or sets a test-only platform override used with <see cref="ForceSoftwareForTests"/>.
    /// </summary>
    internal static RenderSurfacePlatform? PlatformOverrideForTests { get; set; }

    /// <summary>Gets or sets a test-only factory list override used by headless host fallback tests.</summary>
    internal static IReadOnlyList<IRenderBackendFactory>? FactoriesOverrideForTests { get; set; }

    /// <summary>
    /// Gets the platform enum for the current host.
    /// </summary>
    public static RenderSurfacePlatform CurrentPlatform =>
        PlatformOverrideForTests ??
        (OperatingSystem.IsMacOS()
            ? RenderSurfacePlatform.MacOS
            : OperatingSystem.IsWindows()
                ? RenderSurfacePlatform.Windows
                : RenderSurfacePlatform.Linux);

    private static WindowRenderContext Create()
    {
        var platform = CurrentPlatform;
        var factories = FactoriesOverrideForTests ?? (ForceSoftwareForTests
            ? new IRenderBackendFactory[] { new Software2DRenderBackendFactory() }
            : new IRenderBackendFactory[] { new VulkanBackendFactory(), new Software2DRenderBackendFactory() });
        var environment = new RenderEnvironment(platform);
        var selection = RenderBackendPolicy.Select(
            new RenderBackendSelectionRequest(platform, factories, environment));
        var sessionService = new RenderWindowSessionService();
        var windowId = new RenderWindowId(Guid.NewGuid());
        return new WindowRenderContext(
            windowId,
            platform,
            factories,
            selection,
            sessionService,
            new ViewerWindowScheduler(factories, platform, environment));
    }
}

/// <summary>
/// Per-top-level backend selection, session service, and scheduler.
/// </summary>
/// <param name="WindowId">The stable render-window identifier.</param>
/// <param name="Platform">The host platform for the window.</param>
/// <param name="Factories">The factories available to the window.</param>
/// <param name="DefaultSelection">The default backend selection used for diagnostics.</param>
/// <param name="SessionService">The service that owns this window's render session.</param>
/// <param name="Scheduler">The visible-host admission and fallback scheduler for this window.</param>
internal sealed record WindowRenderContext(
    RenderWindowId WindowId,
    RenderSurfacePlatform Platform,
    IReadOnlyList<IRenderBackendFactory> Factories,
    RenderBackendSelection DefaultSelection,
    IRenderWindowSessionService SessionService,
    ViewerWindowScheduler Scheduler);
