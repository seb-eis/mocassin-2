// SPDX-License-Identifier: MIT

using Mocassin.Rendering.Backend.Sessions;

namespace Mocassin.Rendering.Backend.Vulkan;

/// <summary>
/// Registers the native Vulkan backend for Windows and Linux with software fallback handled by policy.
/// </summary>
/// <remarks>
/// Probing only creates and destroys a temporary Vulkan instance and enumerates physical devices; it never creates
/// a window, swapchain, or persistent logical device. Windows and Linux hosts prefer this factory over the
/// software fallback when a suitable device is available.
/// </remarks>
public sealed class VulkanBackendFactory : IRenderBackendFactory
{
    /// <summary>
    /// Gets the stable backend identifier <c>vulkan</c>.
    /// </summary>
    public string BackendId => "vulkan";

    /// <summary>
    /// Gets the native Vulkan backend kind.
    /// </summary>
    public RenderBackendKind Kind => RenderBackendKind.Vulkan;

    /// <summary>
    /// Gets the high selection priority that prefers Vulkan over the software fallback.
    /// </summary>
    public int Priority => 100;

    /// <summary>
    /// Probes Vulkan loader, instance version, and device capabilities for the supplied environment.
    /// </summary>
    /// <param name="environment">The host platform and optional probe metadata.</param>
    /// <returns>The probe result; macOS and unsupported platforms report unavailable without loading Vulkan.</returns>
    public RenderBackendProbe Probe(RenderEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        if (environment.Platform is not (RenderSurfacePlatform.Windows or RenderSurfacePlatform.Linux))
        {
            return new RenderBackendProbe(
                false,
                "VulkanUnsupportedPlatform",
                "Vulkan is enabled on Windows and Linux; macOS uses the software projection renderer.");
        }

        var result = VulkanNativeProbe.Probe();
        return new RenderBackendProbe(result.IsAvailable, result.ReasonCode, result.Detail);
    }

    /// <summary>
    /// Creates a Vulkan render backend bound to the supplied window-session context.
    /// </summary>
    /// <param name="context">The window id, platform, and lease budget.</param>
    /// <returns>A new Vulkan render backend that acquires the shared device pool.</returns>
    public IRenderBackend Create(IRenderBackendCreateContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return new VulkanRenderBackend(context);
    }
}
