// SPDX-License-Identifier: MIT

namespace Mocassin.Rendering.Backend.Vulkan;

/// <summary>
/// Native Vulkan probe details used by the factory and diagnostics.
/// </summary>
/// <param name="IsAvailable">Whether a Vulkan 1.1 device with the required features was found.</param>
/// <param name="ReasonCode">The stable availability or failure reason code.</param>
/// <param name="Detail">The human-readable probe explanation.</param>
/// <param name="InstanceVersion">The reported Vulkan loader instance version, or zero when unavailable.</param>
/// <param name="DeviceName">The selected physical-device name, or empty when unavailable.</param>
/// <param name="Vendor">The selected vendor identifier, or empty when unavailable.</param>
/// <param name="DriverVersion">The selected driver version string, or empty when unavailable.</param>
/// <param name="SupportsInstancing">Whether the selected device supports the required instancing path.</param>
/// <param name="MaxTextureSize">The selected device's maximum 2D image dimension, or zero when unavailable.</param>
/// <param name="AdapterName">The optional adapter name alias reported in diagnostics.</param>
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
