// SPDX-License-Identifier: MIT

using Mocassin.Rendering.Backend;
using Mocassin.Rendering.Backend.Sessions;
using Mocassin.Rendering.Backend.Vulkan;

namespace Mocassin.Rendering.Tests.TestSupport;

/// <summary>
/// Marks a Vulkan test and reports an explicit skip with the probe reason when no loader/ICD is available.
/// </summary>
public sealed class VulkanFactAttribute : FactAttribute
{
    public VulkanFactAttribute()
    {
        var platform = OperatingSystem.IsWindows() ? RenderSurfacePlatform.Windows : RenderSurfacePlatform.Linux;
        var probe = new VulkanBackendFactory().Probe(new RenderEnvironment(platform));
        if (!probe.IsAvailable)
        {
            Skip = $"Vulkan unavailable: {probe.ReasonCode} {(probe.Detail ?? string.Empty)}".Trim();
        }
    }
}
