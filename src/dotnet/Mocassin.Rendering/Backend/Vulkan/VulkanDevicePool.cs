// SPDX-License-Identifier: MIT

#pragma warning disable CS1591

using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.ExceptionServices;
using Silk.NET.Vulkan;

namespace Mocassin.Rendering.Backend.Vulkan;

#pragma warning disable CA1031 // Work items capture and propagate their own failures on the render thread.

/// <summary>
/// Per-window shared Vulkan device state. One instance is shared by every lease in a render window session.
/// All device commands run on the pool's dedicated render thread.
/// </summary>
internal sealed unsafe class VulkanDevicePool : IDisposable
{
    private readonly Vk vk;
    private readonly Instance instance;
    private readonly PhysicalDevice physicalDevice;
    private readonly Device device;
    private readonly Queue queue;
    private readonly BlockingCollection<Action>? work;
    private readonly Thread? renderThread;
    private bool disposed;

    private VulkanDevicePool(
        Vk vk,
        Instance instance,
        PhysicalDevice physicalDevice,
        Device device,
        Queue queue,
        uint graphicsQueueFamily,
        Format colorFormat,
        Format depthFormat,
        ulong minUniformBufferOffsetAlignment,
        string deviceName,
        string vendor,
        string version,
        uint maxTextureSize)
    {
        this.vk = vk;
        this.instance = instance;
        this.physicalDevice = physicalDevice;
        this.device = device;
        this.queue = queue;
        GraphicsQueueFamily = graphicsQueueFamily;
        ColorFormat = colorFormat;
        DepthFormat = depthFormat;
        MinUniformBufferOffsetAlignment = Math.Max(16ul, minUniformBufferOffsetAlignment);
        DeviceName = deviceName;
        Vendor = vendor;
        Version = version;
        MaxTextureSize = maxTextureSize;
        work = new BlockingCollection<Action>();
        renderThread = new Thread(RenderLoop)
        {
            IsBackground = true,
            Name = "Mocassin.Vulkan",
        };
        renderThread.Start();
    }

    public Vk Vk => vk;

    public Instance Instance => instance;

    public PhysicalDevice PhysicalDevice => physicalDevice;

    public Device Device => device;

    public Queue Queue => queue;

    public uint GraphicsQueueFamily { get; }

    public Format ColorFormat { get; }

    public Format DepthFormat { get; }

    public ulong MinUniformBufferOffsetAlignment { get; }

    public string DeviceName { get; }

    public string Vendor { get; }

    public string Version { get; }

    public uint MaxTextureSize { get; }

    public int LeaseCount { get; private set; }

    public bool IsDisposed => disposed;

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Loader cleanup must not mask initialization failure.")]
    public static VulkanDevicePool Create()
    {
        var vk = Vk.GetApi();
        try
        {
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
                    ApiVersion = (1u << 22) | (1u << 12),
                };
                var instanceCreateInfo = new InstanceCreateInfo
                {
                    SType = StructureType.InstanceCreateInfo,
                    PApplicationInfo = &applicationInfo,
                    EnabledLayerCount = 0,
                };
                var result = vk.CreateInstance(&instanceCreateInfo, null, out var instance);
                if (result != Result.Success)
                {
                    throw new InvalidOperationException($"Vulkan instance creation failed: {result}.");
                }

                try
                {
                    uint count = 0;
                    result = vk.EnumeratePhysicalDevices(instance, ref count, null);
                    if (result != Result.Success || count == 0)
                    {
                        throw new InvalidOperationException("No Vulkan physical device is available.");
                    }

                    var devices = new PhysicalDevice[count];
                    fixed (PhysicalDevice* pointer = devices)
                    {
                        result = vk.EnumeratePhysicalDevices(instance, ref count, pointer);
                        if (result != Result.Success && result != Result.Incomplete)
                        {
                            throw new InvalidOperationException($"Vulkan physical device enumeration failed: {result}.");
                        }
                    }

                    var selected = default(PhysicalDevice);
                    var selectedProperties = default(PhysicalDeviceProperties);
                    var selectedFamily = uint.MaxValue;
                    var bestScore = int.MinValue;
                    foreach (var candidate in devices)
                    {
                        vk.GetPhysicalDeviceProperties(candidate, &selectedProperties);
                        var family = FindGraphicsQueue(vk, candidate);
                        if (family == uint.MaxValue)
                        {
                            continue;
                        }

                        var score = selectedProperties.DeviceType switch
                        {
                            PhysicalDeviceType.DiscreteGpu => 400,
                            PhysicalDeviceType.IntegratedGpu => 300,
                            PhysicalDeviceType.VirtualGpu => 200,
                            PhysicalDeviceType.Cpu => 100,
                            _ => 0,
                        };
                        if (score > bestScore)
                        {
                            bestScore = score;
                            selected = candidate;
                            selectedFamily = family;
                        }
                    }

                    if (selectedFamily == uint.MaxValue)
                    {
                        throw new InvalidOperationException("No Vulkan graphics queue is available.");
                    }

                    vk.GetPhysicalDeviceProperties(selected, &selectedProperties);
                    if (!TrySelectColorFormat(vk, selected, out var colorFormat))
                    {
                        throw new InvalidOperationException("No Vulkan BGRA/RGBA color attachment format is available.");
                    }

                    if (!TrySelectDepthFormat(vk, selected, out var depthFormat))
                    {
                        throw new InvalidOperationException("No Vulkan depth attachment format is available.");
                    }

                    var priority = 1f;
                    var queueInfo = new DeviceQueueCreateInfo
                    {
                        SType = StructureType.DeviceQueueCreateInfo,
                        QueueFamilyIndex = selectedFamily,
                        QueueCount = 1,
                        PQueuePriorities = &priority,
                    };
                    var deviceInfo = new DeviceCreateInfo
                    {
                        SType = StructureType.DeviceCreateInfo,
                        QueueCreateInfoCount = 1,
                        PQueueCreateInfos = &queueInfo,
                    };
                    result = vk.CreateDevice(selected, &deviceInfo, null, out var device);
                    if (result != Result.Success)
                    {
                        throw new InvalidOperationException($"Vulkan logical device creation failed: {result}.");
                    }

                    try
                    {
                        Queue queue = default;
                        vk.GetDeviceQueue(device, selectedFamily, 0, &queue);
                        var deviceName = ReadDeviceName(selectedProperties);
                        var vendor = string.Create(CultureInfo.InvariantCulture, $"0x{selectedProperties.VendorID:X4}");
                        var version = FormatVersion(selectedProperties.DriverVersion);
                        var alignment = selectedProperties.Limits.MinUniformBufferOffsetAlignment;
                        return new VulkanDevicePool(
                            vk,
                            instance,
                            selected,
                            device,
                            queue,
                            selectedFamily,
                            colorFormat,
                            depthFormat,
                            alignment,
                            deviceName,
                            vendor,
                            version,
                            Math.Max(1u, selectedProperties.Limits.MaxImageDimension2D));
                    }
                    catch
                    {
                        vk.DestroyDevice(device, null);
                        throw;
                    }
                }
                catch
                {
                    vk.DestroyInstance(instance, null);
                    throw;
                }
            }
        }
        catch
        {
            try
            {
                vk.Dispose();
            }
            catch
            {
                // Dispose is best effort on failed initialization.
            }

            throw;
        }
    }

    public uint FindMemoryType(uint typeFilter, MemoryPropertyFlags properties)
    {
        var memoryProperties = default(PhysicalDeviceMemoryProperties);
        vk.GetPhysicalDeviceMemoryProperties(physicalDevice, &memoryProperties);
        var count = Math.Min(memoryProperties.MemoryTypeCount, (uint)memoryProperties.MemoryTypes.AsSpan().Length);
        for (var index = 0u; index < count; index++)
        {
            var memoryType = memoryProperties.MemoryTypes[(int)index];
            if ((typeFilter & (1u << (int)index)) != 0 &&
                (memoryType.PropertyFlags & properties) == properties)
            {
                return index;
            }
        }

        throw new InvalidOperationException(
            $"No Vulkan memory type satisfies {properties} for type bits 0x{typeFilter:X8}.");
    }

    public void RunOnRenderThread(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (disposed)
        {
            return;
        }

        if (ReferenceEquals(Thread.CurrentThread, renderThread))
        {
            action();
            return;
        }

        using var completed = new ManualResetEventSlim(false);
        ExceptionDispatchInfo? failure = null;
        Post(() =>
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                failure = ExceptionDispatchInfo.Capture(exception);
            }
            finally
            {
                completed.Set();
            }
        });
        completed.Wait();
        failure?.Throw();
    }

    public T RunOnRenderThread<T>(Func<T> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        T value = default!;
        RunOnRenderThread((Action)(() =>
        {
            value = action();
        }));
        return value;
    }

    /// <summary>
    /// Queues work to run on the pool render thread in FIFO order.
    /// </summary>
    public void Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (disposed || work is null || work.IsAddingCompleted)
        {
            return;
        }

        try
        {
            work.Add(action);
        }
        catch (InvalidOperationException)
        {
            // The pool was disposed concurrently with the post.
        }
    }

    public void AcquireLease()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        LeaseCount++;
    }

    public void ReleaseLease()
    {
        if (disposed)
        {
            return;
        }

        LeaseCount = Math.Max(0, LeaseCount - 1);
    }

    public VulkanDeviceDescriptor Describe() => new(DeviceName, Vendor, Version, MaxTextureSize, LeaseCount, IsDisposed);

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        try
        {
            if (work is not null && renderThread is not null && !ReferenceEquals(Thread.CurrentThread, renderThread))
            {
                work.CompleteAdding();
                renderThread.Join();
            }

            vk.DeviceWaitIdle(device);
            vk.DestroyDevice(device, null);
            vk.DestroyInstance(instance, null);
        }
        finally
        {
            work?.Dispose();
            vk.Dispose();
        }
    }

    private void RenderLoop()
    {
        foreach (var action in work!.GetConsumingEnumerable())
        {
            try
            {
                action();
            }
            catch
            {
                // Work items contain their own failure/completion propagation.
            }
        }
    }

    private static uint FindGraphicsQueue(Vk vk, PhysicalDevice device)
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

    private static bool TrySelectColorFormat(Vk vk, PhysicalDevice device, out Format format)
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

    private static bool TrySelectDepthFormat(Vk vk, PhysicalDevice device, out Format format)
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

    private static string FormatVersion(uint version) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{(version >> 22) & 0x7f}.{(version >> 12) & 0x3ff}.{version & 0xfff}");

    private static string ReadDeviceName(PhysicalDeviceProperties properties)
    {
        var bytes = new ReadOnlySpan<byte>(properties.DeviceName, 256);
        var length = 0;
        while (length < bytes.Length && bytes[length] != 0)
        {
            length++;
        }

        return System.Text.Encoding.UTF8.GetString(bytes[..length]);
    }
}

internal sealed record VulkanDeviceDescriptor(
    string DeviceName,
    string Vendor,
    string Version,
    uint MaxTextureSize,
    int LeaseCount,
    bool IsDisposed);
