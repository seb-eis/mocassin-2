// SPDX-License-Identifier: MIT

#pragma warning disable CS1591

using System.Globalization;
using Silk.NET.Vulkan;

namespace Mocassin.Rendering.Backend.Vulkan;

/// <summary>
/// Shared physical-device scoring and required-feature checks used by both the probe and the device pool.
/// </summary>
internal sealed record VulkanDeviceSelection(
    PhysicalDevice Device,
    PhysicalDeviceProperties Properties,
    uint GraphicsQueueFamily,
    Format ColorFormat,
    Format DepthFormat,
    string DeviceName,
    string Vendor,
    string DriverVersion,
    int Score)
{
    public const uint RequiredApiVersion = (1u << 22) | (1u << 12);

    public static unsafe bool TrySelect(
        Vk vk,
        IReadOnlyList<PhysicalDevice> devices,
        out VulkanDeviceSelection? selection,
        out string reasonCode,
        out string detail)
    {
        selection = null;
        reasonCode = "VulkanDeviceMissing";
        detail = "No Vulkan physical device was found.";
        var best = int.MinValue;
        var sawGraphics = false;
        var sawFormat = false;
        var sawMemory = false;
        foreach (var candidate in devices)
        {
            var properties = default(PhysicalDeviceProperties);
            vk.GetPhysicalDeviceProperties(candidate, &properties);
            if (properties.ApiVersion < RequiredApiVersion)
            {
                continue;
            }

            var family = FindGraphicsQueue(vk, candidate);
            if (family == uint.MaxValue)
            {
                continue;
            }

            sawGraphics = true;
            if (!TrySelectColorFormat(vk, candidate, out var color) ||
                !TrySelectDepthFormat(vk, candidate, out var depth))
            {
                continue;
            }

            sawFormat = true;
            if (!HasRequiredMemoryTypes(vk, candidate))
            {
                continue;
            }

            sawMemory = true;
            var score = ComputeScore(properties);
            if (score <= best)
            {
                continue;
            }

            best = score;
            selection = new VulkanDeviceSelection(
                candidate,
                properties,
                family,
                color,
                depth,
                ReadDeviceName(properties),
                string.Create(CultureInfo.InvariantCulture, $"0x{properties.VendorID:X4}"),
                FormatVersion(properties.DriverVersion),
                score);
        }

        if (selection is not null)
        {
            reasonCode = "VulkanAvailable";
            detail = $"Vulkan on {selection.DeviceName}.";
            return true;
        }

        if (!sawGraphics)
        {
            reasonCode = "VulkanGraphicsQueueMissing";
            detail = "No Vulkan physical device has a graphics-capable queue.";
        }
        else if (!sawFormat)
        {
            reasonCode = "VulkanFormatMissing";
            detail = "The Vulkan device lacks the required color or depth attachment format.";
        }
        else if (!sawMemory)
        {
            reasonCode = "VulkanMemoryTypeMissing";
            detail = "The Vulkan device lacks device-local and host-visible coherent memory types.";
        }
        else
        {
            reasonCode = "VulkanVersionUnsupported";
            detail = "No Vulkan physical device supports the required API version 1.1.";
        }

        return false;
    }

    public static int ComputeScore(PhysicalDeviceProperties properties) =>
        properties.DeviceType switch
        {
            PhysicalDeviceType.DiscreteGpu => 400,
            PhysicalDeviceType.IntegratedGpu => 300,
            PhysicalDeviceType.VirtualGpu => 200,
            PhysicalDeviceType.Cpu => 100,
            _ => 0,
        };

    public static unsafe uint FindGraphicsQueue(Vk vk, PhysicalDevice device)
    {
        uint count = 0;
        vk.GetPhysicalDeviceQueueFamilyProperties(device, ref count, null);
        if (count == 0)
        {
            return uint.MaxValue;
        }

        var properties = new QueueFamilyProperties[count];
        fixed (QueueFamilyProperties* pointer = properties)
        {
            vk.GetPhysicalDeviceQueueFamilyProperties(device, ref count, pointer);
        }

        for (var index = 0u; index < properties.Length; index++)
        {
            if ((properties[index].QueueFlags & QueueFlags.GraphicsBit) != 0 && properties[index].QueueCount > 0)
            {
                return index;
            }
        }

        return uint.MaxValue;
    }

    public static unsafe bool TrySelectColorFormat(Vk vk, PhysicalDevice device, out Format format)
    {
        foreach (var candidate in new[] { Format.B8G8R8A8Unorm, Format.R8G8B8A8Unorm })
        {
            FormatProperties properties;
            vk.GetPhysicalDeviceFormatProperties(device, candidate, &properties);
            if ((properties.OptimalTilingFeatures & FormatFeatureFlags.ColorAttachmentBit) != 0 &&
                (properties.OptimalTilingFeatures & FormatFeatureFlags.TransferSrcBit) != 0)
            {
                format = candidate;
                return true;
            }
        }

        format = Format.Undefined;
        return false;
    }

    public static unsafe bool TrySelectDepthFormat(Vk vk, PhysicalDevice device, out Format format)
    {
        foreach (var candidate in new[] { Format.D32Sfloat, Format.D24UnormS8Uint })
        {
            FormatProperties properties;
            vk.GetPhysicalDeviceFormatProperties(device, candidate, &properties);
            if ((properties.OptimalTilingFeatures & FormatFeatureFlags.DepthStencilAttachmentBit) != 0)
            {
                format = candidate;
                return true;
            }
        }

        format = Format.Undefined;
        return false;
    }

    public static unsafe bool HasRequiredMemoryTypes(Vk vk, PhysicalDevice device)
    {
        var properties = default(PhysicalDeviceMemoryProperties);
        vk.GetPhysicalDeviceMemoryProperties(device, &properties);
        var hasDeviceLocal = false;
        var hasHostVisibleCoherent = false;
        var count = Math.Min(properties.MemoryTypeCount, (uint)properties.MemoryTypes.AsSpan().Length);
        for (var index = 0u; index < count; index++)
        {
            var flags = properties.MemoryTypes[(int)index].PropertyFlags;
            hasDeviceLocal |= (flags & MemoryPropertyFlags.DeviceLocalBit) == MemoryPropertyFlags.DeviceLocalBit;
            hasHostVisibleCoherent |= (flags & (MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit)) ==
                (MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit);
        }

        return hasDeviceLocal && hasHostVisibleCoherent;
    }

    public static unsafe string ReadDeviceName(PhysicalDeviceProperties properties)
    {
        var bytes = new ReadOnlySpan<byte>(properties.DeviceName, 256);
        var length = 0;
        while (length < bytes.Length && bytes[length] != 0)
        {
            length++;
        }

        return System.Text.Encoding.UTF8.GetString(bytes[..length]);
    }

    public static string FormatVersion(uint version) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{(version >> 22) & 0x7f}.{(version >> 12) & 0x3ff}.{version & 0xfff}");
}
