// SPDX-License-Identifier: MIT

#pragma warning disable CS1591

using System.Runtime.InteropServices;
using Mocassin.Rendering.Scenes;

namespace Mocassin.Rendering.Backend.Vulkan;

/// <summary>
/// Static per-mesh vertex/index/edge-index geometry GPU buffers shared across frames and scenes.
/// </summary>
internal sealed unsafe class VulkanMeshResources : IDisposable
{
    private VulkanMeshResources(
        MeshKey key,
        VulkanBufferAllocation vertexBuffer,
        VulkanBufferAllocation indexBuffer,
        VulkanBufferAllocation? edgeIndexBuffer,
        uint indexCount,
        uint edgeIndexCount,
        bool isLinePrimitive,
        long uploadedBytes)
    {
        Key = key;
        VertexBuffer = vertexBuffer;
        IndexBuffer = indexBuffer;
        EdgeIndexBuffer = edgeIndexBuffer;
        IndexCount = indexCount;
        EdgeIndexCount = edgeIndexCount;
        IsLinePrimitive = isLinePrimitive;
        UploadedBytes = uploadedBytes;
    }

    public MeshKey Key { get; }

    public VulkanBufferAllocation VertexBuffer { get; }

    public VulkanBufferAllocation IndexBuffer { get; }

    public VulkanBufferAllocation? EdgeIndexBuffer { get; }

    public uint IndexCount { get; }

    public uint EdgeIndexCount { get; }

    public bool IsLinePrimitive { get; }

    public long UploadedBytes { get; }

    public static VulkanMeshResources Create(VulkanDevicePool pool, Mesh mesh)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        var vertices = new VulkanVertex[mesh.Vertices.Length];
        for (var index = 0; index < mesh.Vertices.Length; index++)
        {
            var vertex = mesh.Vertices[index];
            vertices[index] = new VulkanVertex { Position = vertex.Position, Normal = vertex.Normal };
        }

        var indices = mesh.Indices.IsDefault ? [] : mesh.Indices.ToArray();
        var isLine = mesh.Kind == MeshKind.LineSegment || indices.Length == 2;
        uint[] edgeIndices = [];
        if (!isLine && indices.Length >= 3)
        {
            var seen = new HashSet<(int A, int B)>();
            var edges = new List<uint>();
            for (var index = 0; index + 2 < indices.Length; index += 3)
            {
                AddEdge(indices[index], indices[index + 1]);
                AddEdge(indices[index + 1], indices[index + 2]);
                AddEdge(indices[index + 2], indices[index]);
            }

            edgeIndices = [.. edges];

            void AddEdge(int a, int b)
            {
                var key = a < b ? (a, b) : (b, a);
                if (seen.Add(key))
                {
                    edges.Add((uint)a);
                    edges.Add((uint)b);
                }
            }
        }

        var vertexSize = Math.Max(1ul, (ulong)vertices.Length * (ulong)Marshal.SizeOf<VulkanVertex>());
        var indexSize = Math.Max(4ul, (ulong)indices.Length * sizeof(uint));
        var vertexBuffer = new VulkanBufferAllocation(
            pool,
            vertexSize,
            Silk.NET.Vulkan.BufferUsageFlags.VertexBufferBit,
            Silk.NET.Vulkan.MemoryPropertyFlags.HostVisibleBit | Silk.NET.Vulkan.MemoryPropertyFlags.HostCoherentBit);
        VulkanBufferAllocation? indexBuffer = null;
        VulkanBufferAllocation? edgeBuffer = null;
        try
        {
            indexBuffer = new VulkanBufferAllocation(
                pool,
                indexSize,
                Silk.NET.Vulkan.BufferUsageFlags.IndexBufferBit,
                Silk.NET.Vulkan.MemoryPropertyFlags.HostVisibleBit | Silk.NET.Vulkan.MemoryPropertyFlags.HostCoherentBit);
            if (!edgeIndices.Length.Equals(0))
            {
                edgeBuffer = new VulkanBufferAllocation(
                    pool,
                    (ulong)edgeIndices.Length * sizeof(uint),
                    Silk.NET.Vulkan.BufferUsageFlags.IndexBufferBit,
                    Silk.NET.Vulkan.MemoryPropertyFlags.HostVisibleBit | Silk.NET.Vulkan.MemoryPropertyFlags.HostCoherentBit);
                edgeBuffer.Write(edgeIndices);
            }

            if (vertices.Length > 0)
            {
                vertexBuffer.Write(vertices);
            }

            if (indices.Length > 0)
            {
                indexBuffer.Write(indices);
            }

            var uploaded = vertexSize + indexSize + (edgeBuffer?.Size ?? 0);
            return new VulkanMeshResources(
                mesh.Key,
                vertexBuffer,
                indexBuffer,
                edgeBuffer,
                (uint)indices.Length,
                (uint)edgeIndices.Length,
                isLine,
                checked((long)uploaded));
        }
        catch
        {
            vertexBuffer.Dispose();
            indexBuffer?.Dispose();
            edgeBuffer?.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        VertexBuffer.Dispose();
        IndexBuffer.Dispose();
        EdgeIndexBuffer?.Dispose();
    }
}
