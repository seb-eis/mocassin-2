// SPDX-License-Identifier: MIT

#pragma warning disable CS1591

using System.Collections.Concurrent;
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
    private int disposed;
    private readonly object sync = new();
    private int selfDispose;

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
        MinUniformBufferOffsetAlignment = Math.Max(32ul, minUniformBufferOffsetAlignment);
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

    public int LeaseCount
    {
        get
        {
            lock (sync)
            {
                return leaseCount;
            }
        }
    }

    public bool IsDisposed => Volatile.Read(ref disposed) != 0;

    public Thread RenderThread => renderThread ?? throw new InvalidOperationException("The pool render thread is not available.");
    private int leaseCount;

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

                    if (!VulkanDeviceSelection.TrySelect(vk, devices, out var choice, out var reason, out var detail) || choice is null)
                    {
                        throw new InvalidOperationException($"{reason}: {detail}");
                    }

                    var selected = choice.Device;
                    var selectedProperties = choice.Properties;
                    var selectedFamily = choice.GraphicsQueueFamily;
                    var colorFormat = choice.ColorFormat;
                    var depthFormat = choice.DepthFormat;
                    var deviceName = choice.DeviceName;
                    var vendor = choice.Vendor;
                    var driverVersion = choice.DriverVersion;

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
                            driverVersion,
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
        ObjectDisposedException.ThrowIf(IsDisposed, this);

        if (ReferenceEquals(Thread.CurrentThread, renderThread))
        {
            action();
            return;
        }

        using var completed = new ManualResetEventSlim(false);
        ExceptionDispatchInfo? failure = null;
        if (!Post(() =>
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
        }))
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            throw new ObjectDisposedException(nameof(VulkanDevicePool));
        }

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
    public bool Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (IsDisposed || work is null || work.IsAddingCompleted)
        {
            return false;
        }

        try
        {
            work.Add(action);
            return true;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    public void AcquireLease()
    {
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
            leaseCount++;
        }
    }

    public void ReleaseLease()
    {
        lock (sync)
        {
            if (Volatile.Read(ref disposed) != 0)
            {
                return;
            }

            leaseCount = Math.Max(0, leaseCount - 1);
        }
    }

    public VulkanDeviceDescriptor Describe() => new(DeviceName, Vendor, Version, MaxTextureSize, LeaseCount, IsDisposed);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
        {
            return;
        }

        if (ReferenceEquals(Thread.CurrentThread, renderThread) && work is not null)
        {
            // Called from a render-thread callback (device-loss recovery): keep the device alive while the
            // remaining queued callbacks drain, then destroy native resources on the render thread itself.
            Volatile.Write(ref selfDispose, 1);
            try
            {
                work.Add(DestroyNativeResources);
            }
            catch (Exception exception) when (exception is InvalidOperationException or ObjectDisposedException)
            {
                DestroyNativeResources();
            }

            work.CompleteAdding();
            return;
        }

        try
        {
            if (work is not null)
            {
                work.CompleteAdding();
            }

            if (renderThread is not null)
            {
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

    private void DestroyNativeResources()
    {
        try
        {
            vk.DeviceWaitIdle(device);
            vk.DestroyDevice(device, null);
            vk.DestroyInstance(instance, null);
        }
        catch
        {
            // Device destruction after a lost device is best effort.
        }
    }

    private void RenderLoop()
    {
        try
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
        finally
        {
            if (Volatile.Read(ref selfDispose) != 0)
            {
                work?.Dispose();
                vk.Dispose();
            }
        }
    }





}

internal sealed record VulkanDeviceDescriptor(
    string DeviceName,
    string Vendor,
    string Version,
    uint MaxTextureSize,
    int LeaseCount,
    bool IsDisposed);
