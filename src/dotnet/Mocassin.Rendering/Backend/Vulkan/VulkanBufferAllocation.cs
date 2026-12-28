// SPDX-License-Identifier: MIT

#pragma warning disable CS1591

using System.Runtime.InteropServices;
using Silk.NET.Vulkan;
using VkBuffer = Silk.NET.Vulkan.Buffer;

namespace Mocassin.Rendering.Backend.Vulkan;

/// <summary>
/// A host-visible Vulkan buffer with its bound memory, used for uniforms and frame staging.
/// </summary>
internal sealed unsafe class VulkanBufferAllocation : IDisposable
{
    private readonly VulkanDevicePool pool;
    private bool disposed;

    public VulkanBufferAllocation(
        VulkanDevicePool pool,
        ulong size,
        BufferUsageFlags usage,
        MemoryPropertyFlags memoryProperties)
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
                MemoryTypeIndex = pool.FindMemoryType(requirements.MemoryTypeBits, memoryProperties),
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

    public VkBuffer Buffer { get; }

    public DeviceMemory Memory { get; }

    public ulong Size { get; }

    public void Write(ReadOnlySpan<byte> data, ulong offset = 0)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(offset + (ulong)data.Length, Size);
        var vk = pool.Vk;
        var device = pool.Device;
        void* pointer;
        var result = vk.MapMemory(device, Memory, 0, Size, 0, &pointer);
        if (result != Result.Success)
        {
            throw new InvalidOperationException($"Vulkan buffer map failed: {result}.");
        }

        try
        {
            var destination = (byte*)pointer + offset;
            data.CopyTo(new Span<byte>(destination, data.Length));
        }
        finally
        {
            vk.UnmapMemory(device, Memory);
        }
    }

    public void Write<T>(ReadOnlySpan<T> data, ulong offset = 0) where T : unmanaged
    {
        Write(MemoryMarshal.AsBytes(data), offset);
    }

    public void Read(Span<byte> destination, ulong offset = 0)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(offset + (ulong)destination.Length, Size);
        var vk = pool.Vk;
        var device = pool.Device;
        void* pointer;
        var result = vk.MapMemory(device, Memory, 0, Size, 0, &pointer);
        if (result != Result.Success)
        {
            throw new InvalidOperationException($"Vulkan buffer map failed: {result}.");
        }

        try
        {
            var source = new ReadOnlySpan<byte>((byte*)pointer + offset, destination.Length);
            source.CopyTo(destination);
        }
        finally
        {
            vk.UnmapMemory(device, Memory);
        }
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        var vk = pool.Vk;
        var device = pool.Device;
        if (Buffer.Handle != 0)
        {
            vk.DestroyBuffer(device, Buffer, null);
        }

        if (Memory.Handle != 0)
        {
            vk.FreeMemory(device, Memory, null);
        }
    }
}
