// SPDX-License-Identifier: MIT

using System.Globalization;
using Silk.NET.Vulkan;

namespace Mocassin.Rendering.Backend.Vulkan;

/// <summary>
/// Performs loader/instance/physical-device probing without creating a window or swapchain.
/// </summary>
/// <remarks>
/// Probing creates a temporary Vulkan 1.1 instance, enumerates physical devices, runs the shared selection rules,
/// and destroys the instance before returning. Loader or initialization failures are converted into an
/// unavailable result rather than throwing into backend selection.
/// </remarks>
internal static unsafe class VulkanNativeProbe
{
    private const uint requiredApiVersion = (1u << 22) | (1u << 12);

    /// <summary>
    /// Probes the local Vulkan loader and selects one usable physical device.
    /// </summary>
    /// <returns>
    /// An available probe result with adapter details, or an unavailable result with a stable reason code and
    /// diagnostic detail.
    /// </returns>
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
                    string.Create(CultureInfo.InvariantCulture, $"Vulkan 1.1 is required; the loader reports {VulkanDeviceSelection.FormatVersion(instanceVersion)}."),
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

                if (!VulkanDeviceSelection.TrySelect(vk, devices, out var choice, out var reason, out var detail) || choice is null)
                {
                    return Unavailable(reason, detail, instanceVersion);
                }

                var selectedProperties = choice.Properties;
                var deviceName = choice.DeviceName;
                var vendor = choice.Vendor;
                var driver = choice.DriverVersion;
                return new VulkanProbeResult(
                    true,
                    "VulkanAvailable",
                    $"Vulkan {VulkanDeviceSelection.FormatVersion(instanceVersion)} on {deviceName}.",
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

    private static VulkanProbeResult Unavailable(string reason, string detail, uint version) =>
        new(false, reason, detail, version, string.Empty, string.Empty, string.Empty, false, 0, null);
}
