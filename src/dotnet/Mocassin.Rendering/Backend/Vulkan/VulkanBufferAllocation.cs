// SPDX-License-Identifier: MIT

using System.Runtime.InteropServices;
using Silk.NET.Vulkan;
using VkBuffer = Silk.NET.Vulkan.Buffer;

namespace Mocassin.Rendering.Backend.Vulkan;

/// <summary>
/// A host-visible Vulkan buffer with its bound memory, used for uniforms and frame staging.
/// </summary>
/// <remarks>
/// Creation allocates and binds memory immediately and disposes the buffer and memory on any failure. Writes and
/// reads copy directly through a persistent host mapping that is unmapped on disposal. Callers must run GPU
/// operations on the owning pool's render thread and coordinate host access with that thread. Disposal is
/// idempotent.
/// </remarks>
internal sealed unsafe class VulkanBufferAllocation : IDisposable
{
    private readonly VulkanDevicePool pool;
    private void* mappedPointer;
    private bool disposed;

    /// <summary>
    /// Creates a buffer, allocates memory matching <paramref name="memoryProperties"/>, and binds it.
    /// </summary>
    /// <param name="pool">The owning device pool that supplies the Vulkan API and logical device.</param>
    /// <param name="size">The buffer size in bytes; must be positive.</param>
    /// <param name="usage">The Vulkan buffer usage flags.</param>
    /// <param name="memoryProperties">The required memory property flags.</param>
    /// <param name="preferredMemoryProperties">Optional preferred memory flags, such as host-cached readback memory.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="size"/> is zero.</exception>
    /// <exception cref="InvalidOperationException">Buffer creation, allocation, or binding failed.</exception>
    public VulkanBufferAllocation(
        VulkanDevicePool pool,
        ulong size,
        BufferUsageFlags usage,
        MemoryPropertyFlags memoryProperties,
        MemoryPropertyFlags preferredMemoryProperties = default)
    {
        this.pool = pool;
        if (size == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(size), "A Vulkan buffer size must be positive.");
        }

        Size = size;
        var vk = pool.Vk;
        var device = pool.Device;
        var createInfo = new BufferCreateInfo
        {
            SType = StructureType.BufferCreateInfo,
            Size = size,
            Usage = usage,
            SharingMode = SharingMode.Exclusive,
        };
        var result = vk.CreateBuffer(device, &createInfo, null, out var buffer);
        if (result != Result.Success)
        {
            throw new InvalidOperationException($"Vulkan buffer creation failed: {result}.");
        }

        Buffer = buffer;
        try
        {
            MemoryRequirements requirements;
            vk.GetBufferMemoryRequirements(device, buffer, &requirements);
            var allocateInfo = new MemoryAllocateInfo
            {
                SType = StructureType.MemoryAllocateInfo,
                AllocationSize = requirements.Size,
                MemoryTypeIndex = pool.FindMemoryType(requirements.MemoryTypeBits, memoryProperties, preferredMemoryProperties),
            };
            result = vk.AllocateMemory(device, &allocateInfo, null, out var memory);
            if (result != Result.Success)
            {
                throw new InvalidOperationException($"Vulkan buffer memory allocation failed: {result}.");
            }

            Memory = memory;
            result = vk.BindBufferMemory(device, buffer, memory, 0);
            if (result != Result.Success)
            {
                throw new InvalidOperationException($"Vulkan buffer memory binding failed: {result}.");
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>
    /// Gets the Vulkan buffer handle.
    /// </summary>
    public VkBuffer Buffer { get; }

    /// <summary>
    /// Gets the bound Vulkan device memory.
    /// </summary>
    public DeviceMemory Memory { get; }

    /// <summary>
    /// Gets the buffer size in bytes.
    /// </summary>
    public ulong Size { get; }

    /// <summary>
    /// Writes a byte range into the buffer at a byte offset.
    /// </summary>
    /// <param name="data">The bytes to copy.</param>
    /// <param name="offset">The destination byte offset; must keep the write within <see cref="Size"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException">The write exceeds the buffer size.</exception>
    /// <exception cref="InvalidOperationException">Mapping failed.</exception>
    public void Write(ReadOnlySpan<byte> data, ulong offset = 0)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(offset + (ulong)data.Length, Size);
        var destination = EnsureMapped();
        data.CopyTo(new Span<byte>((byte*)destination + offset, data.Length));
    }

    /// <summary>
    /// Writes an unmanaged value type span into the buffer at a byte offset.
    /// </summary>
    /// <typeparam name="T">The unmanaged element type.</typeparam>
    /// <param name="data">The typed data to copy.</param>
    /// <param name="offset">The destination byte offset.</param>
    public void Write<T>(ReadOnlySpan<T> data, ulong offset = 0) where T : unmanaged
    {
        Write(MemoryMarshal.AsBytes(data), offset);
    }

    /// <summary>
    /// Reads a byte range from the buffer into a destination span.
    /// </summary>
    /// <param name="destination">The destination span to fill.</param>
    /// <param name="offset">The source byte offset; must keep the read within <see cref="Size"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException">The read exceeds the buffer size.</exception>
    /// <exception cref="InvalidOperationException">Mapping failed.</exception>
    public void Read(Span<byte> destination, ulong offset = 0)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(offset + (ulong)destination.Length, Size);
        var source = (byte*)EnsureMapped() + offset;
        new ReadOnlySpan<byte>(source, destination.Length).CopyTo(destination);
    }

    /// <summary>
    /// Destroys the Vulkan buffer and frees its memory. Repeated calls are no-ops.
    /// </summary>
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        var vk = pool.Vk;
        var device = pool.Device;
        if (mappedPointer != null)
        {
            vk.UnmapMemory(device, Memory);
            mappedPointer = null;
        }

        if (Buffer.Handle != 0)
        {
            vk.DestroyBuffer(device, Buffer, null);
        }

        if (Memory.Handle != 0)
        {
            vk.FreeMemory(device, Memory, null);
        }
    }

    private void* EnsureMapped()
    {
        if (mappedPointer != null)
        {
            return mappedPointer;
        }

        var vk = pool.Vk;
        var device = pool.Device;
        void* pointer;
        var result = vk.MapMemory(device, Memory, 0, Size, 0, &pointer);
        if (result != Result.Success)
        {
            throw new InvalidOperationException($"Vulkan buffer map failed: {result}.");
        }

        mappedPointer = pointer;
        return pointer;
    }
}
