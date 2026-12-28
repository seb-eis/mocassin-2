// SPDX-License-Identifier: MIT

#pragma warning disable CS1591

using System.Globalization;
using Silk.NET.Vulkan;

namespace Mocassin.Rendering.Backend.Vulkan;

/// <summary>
/// Performs loader/instance/physical-device probing without creating a window or swapchain.
/// </summary>
internal static unsafe class VulkanNativeProbe
{
    private const uint requiredApiVersion = (1u << 22) | (1u << 12);

    public static VulkanProbeResult Probe()
    {
        try
        {
            var vk = Vk.GetApi();
            if (!TryReadInstanceVersion(vk, out var instanceVersion))
            {
                return Unavailable("VulkanLoaderMissing", "The Vulkan loader could not report an instance version.", 0);
            }

            if (instanceVersion < requiredApiVersion)
            {
                return Unavailable(
                    "VulkanVersionUnsupported",
                    string.Create(CultureInfo.InvariantCulture, $"Vulkan 1.1 is required; the loader reports {FormatVersion(instanceVersion)}."),
                    instanceVersion);
            }

            Result createResult;
            Instance instance;
            fixed (byte* applicationName = "MOCASSIN"u8)
            fixed (byte* engineName = "MOCASSIN.Rendering"u8)
            {
                var applicationInfo = new ApplicationInfo
                {
                    SType = StructureType.ApplicationInfo,
                    PApplicationName = applicationName,
                    ApplicationVersion = 1,
                    PEngineName = engineName,
                    EngineVersion = 1,
                    ApiVersion = requiredApiVersion,
                };
                var createInfo = new InstanceCreateInfo
                {
                    SType = StructureType.InstanceCreateInfo,
                    PApplicationInfo = &applicationInfo,
                    EnabledLayerCount = 0,
                };
                createResult = vk.CreateInstance(&createInfo, null, out instance);
            }

            if (createResult != Result.Success)
            {
                vk.Dispose();
                return Unavailable("VulkanInstanceFailed", $"Vulkan instance creation failed: {createResult}.", instanceVersion);
            }

            try
            {
                if (!TryEnumerateDevices(vk, instance, out var devices) || devices.Length == 0)
                {
                    return Unavailable("VulkanDeviceMissing", "No Vulkan physical device was found.", instanceVersion);
                }

                PhysicalDevice? selected = null;
                PhysicalDeviceProperties selectedProperties = default;
                var bestScore = int.MinValue;
                foreach (var device in devices)
                {
                    vk.GetPhysicalDeviceProperties(device, &selectedProperties);
                    var score = ScoreDevice(selectedProperties);
                    if (score > bestScore && HasGraphicsQueue(vk, device))
                    {
                        bestScore = score;
                        selected = device;
                    }
                }

                if (selected is null)
                {
                    return Unavailable("VulkanGraphicsQueueMissing", "No Vulkan physical device has a graphics-capable queue.", instanceVersion);
                }

                if (!HasColorAttachmentFormat(vk, selected.Value) || !HasDepthAttachmentFormat(vk, selected.Value))
                {
                    return Unavailable("VulkanFormatMissing", "The Vulkan device lacks the required color or depth attachment format.", instanceVersion);
                }

                if (!HasRequiredMemoryTypes(vk, selected.Value))
                {
                    return Unavailable("VulkanMemoryTypeMissing", "The Vulkan device lacks device-local and host-visible coherent memory types.", instanceVersion);
                }

                var deviceName = ReadDeviceName(selectedProperties);
                var vendor = string.Create(CultureInfo.InvariantCulture, $"0x{selectedProperties.VendorID:X4}");
                var driver = FormatVersion(selectedProperties.DriverVersion);
                return new VulkanProbeResult(
                    true,
                    "VulkanAvailable",
                    $"Vulkan {FormatVersion(instanceVersion)} on {deviceName}.",
                    instanceVersion,
                    deviceName,
                    vendor,
                    driver,
                    true,
                    checked((int)Math.Max(1u, selectedProperties.Limits.MaxImageDimension2D)),
                    deviceName);
            }
            finally
            {
                vk.DestroyInstance(instance, null);
                vk.Dispose();
            }
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException or TypeInitializationException or InvalidOperationException or IOException)
        {
            return Unavailable("VulkanLoaderMissing", exception.Message, 0);
        }
    }

    private static bool TryReadInstanceVersion(Vk vk, out uint version)
    {
        fixed (uint* pointer = &version)
        {
            var result = vk.EnumerateInstanceVersion(pointer);
            return result == Result.Success || version > 0;
        }
    }

    private static unsafe bool TryEnumerateDevices(Vk vk, Instance instance, out PhysicalDevice[] devices)
    {
        uint count = 0;
        var first = vk.EnumeratePhysicalDevices(instance, ref count, null);
        if (first != Result.Success || count == 0)
        {
            devices = [];
            return false;
        }

        devices = new PhysicalDevice[count];
        fixed (PhysicalDevice* pointer = devices)
        {
            var second = vk.EnumeratePhysicalDevices(instance, ref count, pointer);
            if (second == Result.Success || second == Result.Incomplete)
            {
                return true;
            }
        }

        devices = [];
        return false;
    }

    private static unsafe bool HasGraphicsQueue(Vk vk, PhysicalDevice device)
    {
        uint count = 0;
        vk.GetPhysicalDeviceQueueFamilyProperties(device, ref count, null);
        if (count == 0)
        {
            return false;
        }

        var properties = new QueueFamilyProperties[count];
        fixed (QueueFamilyProperties* pointer = properties)
        {
            vk.GetPhysicalDeviceQueueFamilyProperties(device, ref count, pointer);
        }

        foreach (var family in properties)
        {
            if ((family.QueueFlags & QueueFlags.GraphicsBit) != 0 && family.QueueCount > 0)
            {
                return true;
            }
        }

        return false;
    }


    private static bool HasColorAttachmentFormat(Vk vk, PhysicalDevice device)
    {
        foreach (var format in new[] { Format.B8G8R8A8Unorm, Format.R8G8B8A8Unorm })
        {
            FormatProperties properties;
            vk.GetPhysicalDeviceFormatProperties(device, format, &properties);
            if ((properties.OptimalTilingFeatures & FormatFeatureFlags.ColorAttachmentBit) != 0 &&
                (properties.OptimalTilingFeatures & FormatFeatureFlags.TransferSrcBit) != 0)
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasDepthAttachmentFormat(Vk vk, PhysicalDevice device)
    {
        foreach (var format in new[] { Format.D32Sfloat, Format.D24UnormS8Uint })
        {
            FormatProperties properties;
            vk.GetPhysicalDeviceFormatProperties(device, format, &properties);
            if ((properties.OptimalTilingFeatures & FormatFeatureFlags.DepthStencilAttachmentBit) != 0)
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasRequiredMemoryTypes(Vk vk, PhysicalDevice device)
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

    private static int ScoreDevice(PhysicalDeviceProperties properties) =>
        properties.DeviceType switch
        {
            PhysicalDeviceType.DiscreteGpu => 400,
            PhysicalDeviceType.IntegratedGpu => 300,
            PhysicalDeviceType.VirtualGpu => 200,
            PhysicalDeviceType.Cpu => 100,
            _ => 0,
        };

    private static unsafe string ReadDeviceName(PhysicalDeviceProperties properties)
    {
        var bytes = new ReadOnlySpan<byte>(properties.DeviceName, 256);
        var length = 0;
        while (length < bytes.Length && bytes[length] != 0)
        {
            length++;
        }

        return System.Text.Encoding.UTF8.GetString(bytes[..length]);
    }

    private static string FormatVersion(uint version) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{(version >> 22) & 0x7f}.{(version >> 12) & 0x3ff}.{version & 0xfff}");

    private static VulkanProbeResult Unavailable(string reason, string detail, uint version) =>
        new(false, reason, detail, version, string.Empty, string.Empty, string.Empty, false, 0, null);
}
