// SPDX-License-Identifier: MIT

#pragma warning disable CS1591

namespace Mocassin.Rendering.Backend.Vulkan;

/// <summary>
/// Native Vulkan probe details used by the factory and diagnostics.
/// </summary>
internal sealed record VulkanProbeResult(
    bool IsAvailable,
    string ReasonCode,
    string? Detail,
    uint InstanceVersion,
    string DeviceName,
    string Vendor,
    string DriverVersion,
    bool SupportsInstancing,
    int MaxTextureSize,
    string? AdapterName);
