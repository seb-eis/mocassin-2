// SPDX-License-Identifier: MIT

using System.Runtime.InteropServices;
using Mocassin.Rendering.Scenes;

namespace Mocassin.Rendering.Backend.Vulkan;

/// <summary>
/// Static per-mesh vertex/index/edge-index geometry GPU buffers shared across frames and scenes.
/// </summary>
/// <remarks>
/// Meshes are cached by <see cref="MeshKey"/> in the offscreen renderer and owned by it. Edge indices are derived
/// once for triangle meshes so wireframe pipeline draws can reuse the same geometry buffers. Creation cleans up
/// partial allocations on failure, and disposal releases every buffer.
/// </remarks>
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

    /// <summary>
    /// Gets the mesh cache key identifying the kind and subdivision level.
    /// </summary>
    public MeshKey Key { get; }

    /// <summary>
    /// Gets the host-visible vertex buffer containing positions and normals.
    /// </summary>
    public VulkanBufferAllocation VertexBuffer { get; }

    /// <summary>
    /// Gets the host-visible index buffer.
    /// </summary>
    public VulkanBufferAllocation IndexBuffer { get; }

    /// <summary>
    /// Gets the derived unique-edge index buffer for wireframe rendering, or <see langword="null"/> for line
    /// primitives or meshes without triangles.
    /// </summary>
    public VulkanBufferAllocation? EdgeIndexBuffer { get; }

    /// <summary>
    /// Gets the number of triangle/line indices in <see cref="IndexBuffer"/>.
    /// </summary>
    public uint IndexCount { get; }

    /// <summary>
    /// Gets the number of wireframe edge indices in <see cref="EdgeIndexBuffer"/>.
    /// </summary>
    public uint EdgeIndexCount { get; }

    /// <summary>
    /// Gets a value indicating whether the mesh is drawn with the line-list pipeline without triangle conversion.
    /// </summary>
    public bool IsLinePrimitive { get; }

    /// <summary>
    /// Gets the total bytes allocated for this mesh's GPU buffers.
    /// </summary>
    public long UploadedBytes { get; }

    /// <summary>
    /// Uploads one immutable scene mesh into host-visible Vulkan vertex, index, and optional edge-index buffers.
    /// </summary>
    /// <param name="pool">The device pool that owns the logical device and render thread.</param>
    /// <param name="mesh">The immutable scene mesh to upload.</param>
    /// <returns>The uploaded mesh resources owned by the caller.</returns>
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

    /// <summary>
    /// Releases the vertex, index, and optional edge-index GPU buffers.
    /// </summary>
    public void Dispose()
    {
        VertexBuffer.Dispose();
        IndexBuffer.Dispose();
        EdgeIndexBuffer?.Dispose();
    }
}
