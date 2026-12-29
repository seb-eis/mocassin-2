// SPDX-License-Identifier: MIT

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
        uint deviceId,
        PhysicalDeviceType deviceType,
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
        DeviceId = deviceId;
        DeviceType = deviceType;
        MaxTextureSize = maxTextureSize;
        work = new BlockingCollection<Action>();
        renderThread = new Thread(RenderLoop)
        {
            IsBackground = true,
            Name = "Mocassin.Vulkan",
        };
        renderThread.Start();
    }

    /// <summary>
    /// Gets the Venus/Silk.NET Vulkan API instance bound to this pool.
    /// </summary>
    public Vk Vk => vk;

    /// <summary>
    /// Gets the Vulkan instance owned by this pool.
    /// </summary>
    public Instance Instance => instance;

    /// <summary>
    /// Gets the selected physical device.
    /// </summary>
    public PhysicalDevice PhysicalDevice => physicalDevice;

    /// <summary>
    /// Gets the logical Vulkan device owned by this pool.
    /// </summary>
    public Device Device => device;

    /// <summary>
    /// Gets the graphics queue used for rendering and transfer commands.
    /// </summary>
    public Queue Queue => queue;

    /// <summary>
    /// Gets the graphics-capable queue family index selected for the logical device.
    /// </summary>
    public uint GraphicsQueueFamily { get; }

    /// <summary>
    /// Gets the supported color attachment format selected for offscreen targets.
    /// </summary>
    public Format ColorFormat { get; }

    /// <summary>
    /// Gets the supported depth attachment format selected for offscreen targets.
    /// </summary>
    public Format DepthFormat { get; }

    /// <summary>
    /// Gets the uniform buffer offset alignment in bytes, at least 32 bytes.
    /// </summary>
    public ulong MinUniformBufferOffsetAlignment { get; }

    /// <summary>
    /// Gets the selected adapter's display name.
    /// </summary>
    public string DeviceName { get; }

    /// <summary>
    /// Gets the selected adapter's vendor identifier.
    /// </summary>
    public string Vendor { get; }

    /// <summary>
    /// Gets the selected adapter's driver version string.
    /// </summary>
    public string Version { get; }

    /// <summary>
    /// Gets the selected adapter's numeric device identifier.
    /// </summary>
    public uint DeviceId { get; }

    /// <summary>
    /// Gets the selected adapter's physical device type.
    /// </summary>
    public PhysicalDeviceType DeviceType { get; }

    /// <summary>
    /// Gets the selected adapter's maximum 2D image dimension in pixels.
    /// </summary>
    public uint MaxTextureSize { get; }

    /// <summary>
    /// Gets the number of active backend leases currently referencing this pool.
    /// </summary>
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

    /// <summary>
    /// Gets a value indicating whether the pool has been disposed.
    /// </summary>
    public bool IsDisposed => Volatile.Read(ref disposed) != 0;

    /// <summary>
    /// Gets the dedicated render thread that executes all logical-device work.
    /// </summary>
    /// <exception cref="InvalidOperationException">The render thread is not available.</exception>
    public Thread RenderThread => renderThread ?? throw new InvalidOperationException("The pool render thread is not available.");
    private int leaseCount;

    /// <summary>
    /// Creates the Vulkan instance, selects a suitable physical device, creates one logical device and graphics
    /// queue, and starts the dedicated render thread.
    /// </summary>
    /// <returns>The initialized shared device pool.</returns>
    /// <exception cref="InvalidOperationException">No suitable device or logical device could be created.</exception>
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
                    var deviceId = choice.DeviceId;
                    var deviceType = choice.DeviceType;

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
                            deviceId,
                            deviceType,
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

    /// <summary>
    /// Finds a memory type index compatible with a buffer/image memory requirement mask and required properties.
    /// </summary>
    /// <param name="typeFilter">The bitmask of allowed memory type indices.</param>
    /// <param name="properties">The required memory property flags.</param>
    /// <param name="preferred">Optional preferred flags searched before accepting the first required match.</param>
    /// <returns>The matching zero-based memory type index.</returns>
    /// <exception cref="InvalidOperationException">No memory type satisfies the request.</exception>
    public uint FindMemoryType(uint typeFilter, MemoryPropertyFlags properties, MemoryPropertyFlags preferred = default)
    {
        var memoryProperties = default(PhysicalDeviceMemoryProperties);
        vk.GetPhysicalDeviceMemoryProperties(physicalDevice, &memoryProperties);
        var count = Math.Min(memoryProperties.MemoryTypeCount, (uint)memoryProperties.MemoryTypes.AsSpan().Length);
        uint? fallback = null;
        for (var index = 0u; index < count; index++)
        {
            var memoryType = memoryProperties.MemoryTypes[(int)index];
            if ((typeFilter & (1u << (int)index)) == 0 ||
                (memoryType.PropertyFlags & properties) != properties)
            {
                continue;
            }

            if ((memoryType.PropertyFlags & preferred) == preferred)
            {
                return index;
            }

            fallback ??= index;
        }

        if (fallback is { } match)
        {
            return match;
        }

        throw new InvalidOperationException(
            $"No Vulkan memory type satisfies {properties} for type bits 0x{typeFilter:X8}.");
    }

    /// <summary>
    /// Runs an action synchronously on the pool render thread, or inline when already on that thread.
    /// </summary>
    /// <param name="action">The action to execute.</param>
    /// <exception cref="ArgumentNullException"><paramref name="action"/> is <see langword="null"/>.</exception>
    /// <exception cref="ObjectDisposedException">The pool has been disposed.</exception>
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

    /// <summary>
    /// Runs a value-returning function synchronously on the pool render thread.
    /// </summary>
    /// <typeparam name="T">The result type.</typeparam>
    /// <param name="action">The function to execute.</param>
    /// <returns>The function result.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="action"/> is <see langword="null"/>.</exception>
    /// <exception cref="ObjectDisposedException">The pool has been disposed.</exception>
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

    /// <summary>
    /// Increments the active lease count.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The pool has been disposed.</exception>
    public void AcquireLease()
    {
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
            leaseCount++;
        }
    }

    /// <summary>
    /// Decrements the active lease count, ignoring calls after disposal.
    /// </summary>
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

    /// <summary>
    /// Returns a snapshot of the adapter and lease state for diagnostics and tests.
    /// </summary>
    /// <returns>The current device descriptor.</returns>
    public VulkanDeviceDescriptor Describe() => new(DeviceName, Vendor, Version, DeviceId, DeviceType, MaxTextureSize, LeaseCount, IsDisposed);

    /// <summary>
    /// Stops the render thread and destroys the logical device, instance, and API instance, or schedules
    /// destruction on the render thread when called from that thread. Repeated calls are no-ops.
    /// </summary>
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

/// <summary>
/// Immutable diagnostic snapshot of one shared Vulkan device pool and its lease state.
/// </summary>
/// <param name="DeviceName">The selected adapter's display name.</param>
/// <param name="Vendor">The selected adapter's vendor identifier.</param>
/// <param name="Version">The selected adapter's driver version string.</param>
/// <param name="DeviceId">The selected adapter's numeric device identifier.</param>
/// <param name="DeviceType">The selected adapter's physical device type.</param>
/// <param name="MaxTextureSize">The selected adapter's maximum 2D image dimension in pixels.</param>
/// <param name="LeaseCount">The number of active leases referencing the pool.</param>
/// <param name="IsDisposed">Whether the pool has been disposed.</param>
internal sealed record VulkanDeviceDescriptor(
    string DeviceName,
    string Vendor,
    string Version,
    uint DeviceId,
    PhysicalDeviceType DeviceType,
    uint MaxTextureSize,
    int LeaseCount,
    bool IsDisposed);
