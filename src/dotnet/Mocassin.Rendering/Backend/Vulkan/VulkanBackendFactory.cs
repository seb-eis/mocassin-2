// SPDX-License-Identifier: MIT

#pragma warning disable CS1591

using Mocassin.Rendering.Backend.Sessions;

namespace Mocassin.Rendering.Backend.Vulkan;

/// <summary>
/// Registers the native Vulkan backend for Windows and Linux with software fallback handled by policy.
/// </summary>
public sealed class VulkanBackendFactory : IRenderBackendFactory
{
    public string BackendId => "vulkan";

    public RenderBackendKind Kind => RenderBackendKind.Vulkan;

    public int Priority => 100;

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

    public IRenderBackend Create(IRenderBackendCreateContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return new VulkanRenderBackend(context);
    }
}
