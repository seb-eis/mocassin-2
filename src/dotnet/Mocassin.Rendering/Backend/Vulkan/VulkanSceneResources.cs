// SPDX-License-Identifier: MIT

using System.Numerics;
using Mocassin.Rendering.Scenes;
using Silk.NET.Vulkan;

namespace Mocassin.Rendering.Backend.Vulkan;

/// <summary>
/// Per-scene persistent GPU resources: one instance buffer per color batch and a material uniform buffer.
/// The static mesh buffers live in the renderer's mesh cache and are reused across scene changes.
/// </summary>
internal sealed class VulkanSceneResources : IDisposable
{
    private readonly List<VulkanBufferAllocation> ownedBuffers;

    private VulkanSceneResources(
        VulkanBufferAllocation colorBuffer,
        IReadOnlyList<VulkanBatch> batches,
        List<VulkanBufferAllocation> ownedBuffers,
        int totalInstances,
        int nodesCulled,
        long uploadedBytes,
        ulong colorAlignment)
    {
        ColorBuffer = colorBuffer;
        Batches = batches;
        this.ownedBuffers = ownedBuffers;
        TotalInstances = totalInstances;
        NodesCulled = nodesCulled;
        UploadedBytes = uploadedBytes;
        ColorAlignment = colorAlignment;
    }

    /// <summary>
    /// Gets the aligned uniform buffer containing per-batch color, material, and opacity slots.
    /// </summary>
    public VulkanBufferAllocation ColorBuffer { get; }

    /// <summary>
    /// Gets the instanced draw batches in deterministic scene-node order.
    /// </summary>
    public IReadOnlyList<VulkanBatch> Batches { get; }

    /// <summary>
    /// Gets the total number of instances uploaded across all batches.
    /// </summary>
    public int TotalInstances { get; }

    /// <summary>
    /// Gets the number of invisible or label nodes skipped while building the batch list.
    /// </summary>
    public int NodesCulled { get; }

    /// <summary>
    /// Gets the total bytes allocated for this scene's instance and color buffers.
    /// </summary>
    public long UploadedBytes { get; }

    /// <summary>
    /// Gets the minimum uniform-buffer alignment used for color slots.
    /// </summary>
    public ulong ColorAlignment { get; }

    /// <summary>
    /// Builds per-scene GPU resources by grouping instances by color, uploading instance buffers, and packing
    /// material/color uniform slots into one aligned buffer.
    /// </summary>
    /// <param name="pool">The device pool that owns the buffers and render thread.</param>
    /// <param name="scene">The immutable scene to upload.</param>
    /// <param name="getOrCreateMesh">The mesh cache callback returning shared mesh buffers.</param>
    /// <returns>The uploaded scene resources owned by the caller.</returns>
    /// <remarks>
    /// Hidden nodes, label nodes, and zero-opacity batches are skipped. On failure all buffers created so far are
    /// disposed before the exception propagates.
    /// </remarks>
    public static VulkanSceneResources Build(
        VulkanDevicePool pool,
        Scene scene,
        Func<Mesh, VulkanMeshResources> getOrCreateMesh)
    {
        ArgumentNullException.ThrowIfNull(pool);
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(getOrCreateMesh);
        var alignment = pool.MinUniformBufferOffsetAlignment;
        var pending = new List<PendingBatch>();
        var buffers = new List<VulkanBufferAllocation>();
        var culled = 0;
        var totalInstances = 0;
        try
        {
            foreach (var node in scene.Nodes)
            {
                if (!node.IsVisible || node.Kind == SceneNodeKind.Label)
                {
                    culled++;
                    continue;
                }

                var mesh = getOrCreateMesh(node.Mesh);
                var groups = new List<(RenderColor Color, List<Matrix4x4> Matrices)>();
                if (node.Instances is { } instances)
                {
                    foreach (var instance in instances.Instances)
                    {
                        var color = instance.Color ?? node.Material.Color;
                        var groupIndex = groups.FindIndex(group => Equals(group.Color, color));
                        if (groupIndex < 0)
                        {
                            groups.Add((color, []));
                            groupIndex = groups.Count - 1;
                        }

                        var matrix = Matrix4x4.CreateScale(instance.Scale) *
                            Matrix4x4.CreateFromQuaternion(instance.Rotation) *
                            Matrix4x4.CreateTranslation(instance.Translation) *
                            node.Transform.Matrix;
                        groups[groupIndex].Matrices.Add(matrix);
                    }
                }
                else
                {
                    groups.Add((node.Material.Color, [node.Transform.Matrix]));
                }

                foreach (var group in groups)
                {
                    if (group.Matrices.Count == 0)
                    {
                        continue;
                    }

                    var opacity = Math.Clamp(node.Material.Opacity, 0f, 1f) * (group.Color.A / 255f);
                    if (opacity <= 0f)
                    {
                        continue;
                    }

                    var matrices = group.Matrices.ToArray();
                    var buffer = new VulkanBufferAllocation(
                        pool,
                        (ulong)matrices.Length * 64ul,
                        BufferUsageFlags.VertexBufferBit,
                        MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit);
                    buffers.Add(buffer);
                    buffer.Write(matrices);
                    pending.Add(new PendingBatch(
                        mesh,
                        buffer,
                        (uint)matrices.Length,
                        node.Material.Wireframe && mesh.EdgeIndexBuffer is not null,
                        group.Color,
                        node.Material,
                        opacity));
                    totalInstances += matrices.Length;
                }
            }

            var colorWords = Math.Max(8, (int)(alignment / sizeof(float)));
            var colorBytes = new byte[Math.Max(alignment, alignment * (ulong)Math.Max(1, pending.Count))];
            for (var index = 0; index < pending.Count; index++)
            {
                var batch = pending[index];
                var offset = checked((int)((ulong)index * alignment));
                WriteFloat(colorBytes, offset, batch.Color.R / 255f);
                WriteFloat(colorBytes, offset + 4, batch.Color.G / 255f);
                WriteFloat(colorBytes, offset + 8, batch.Color.B / 255f);
                WriteFloat(colorBytes, offset + 12, 1f);
                WriteFloat(colorBytes, offset + 16, Math.Clamp(batch.Material.Roughness, 0f, 1f));
                WriteFloat(colorBytes, offset + 20, Math.Clamp(batch.Material.Metallic, 0f, 1f));
                WriteFloat(colorBytes, offset + 24, batch.Opacity);
                WriteFloat(colorBytes, offset + 28, batch.Material.Unlit ? 1f : 0f);
            }

            var colorBuffer = new VulkanBufferAllocation(
                pool,
                (ulong)colorBytes.Length,
                BufferUsageFlags.UniformBufferBit,
                MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit);
            buffers.Add(colorBuffer);
            colorBuffer.Write(colorBytes);
            var batches = pending.Select((batch, index) => new VulkanBatch(
                batch.Mesh,
                batch.InstanceBuffer,
                batch.InstanceCount,
                batch.UseWireframe,
                ColorSlot: (uint)index)).ToArray();
            var uploaded = buffers.Sum(static buffer => (long)buffer.Size);
            return new VulkanSceneResources(colorBuffer, batches, buffers, totalInstances, culled, uploaded, alignment);
        }
        catch
        {
            foreach (var buffer in buffers)
            {
                buffer.Dispose();
            }

            throw;
        }
    }

    /// <summary>
    /// Releases all instance and color uniform buffers owned by this scene cache.
    /// </summary>
    public void Dispose()
    {
        foreach (var buffer in ownedBuffers)
        {
            buffer.Dispose();
        }

        ownedBuffers.Clear();
    }

    private static void WriteFloat(byte[] buffer, int offset, float value)
    {
        var bytes = BitConverter.GetBytes(value);
        buffer[offset] = bytes[0];
        buffer[offset + 1] = bytes[1];
        buffer[offset + 2] = bytes[2];
        buffer[offset + 3] = bytes[3];
    }

    /// <summary>
    /// Temporary batch description populated while scene buffers and uniform slots are being built.
    /// </summary>
    /// <param name="Mesh">The shared mesh geometry buffers.</param>
    /// <param name="InstanceBuffer">The uploaded per-instance transform buffer.</param>
    /// <param name="InstanceCount">The number of instances in the batch.</param>
    /// <param name="UseWireframe">Whether the batch uses derived wireframe edges.</param>
    /// <param name="Color">The batch base color.</param>
    /// <param name="Material">The node material supplying roughness, metallic, and unlit flags.</param>
    /// <param name="Opacity">The combined material and color alpha in 0..1.</param>
    private sealed record PendingBatch(
        VulkanMeshResources Mesh,
        VulkanBufferAllocation InstanceBuffer,
        uint InstanceCount,
        bool UseWireframe,
        RenderColor Color,
        Material Material,
        float Opacity);
}

/// <summary>
/// One instanced draw batch within a scene cache.
/// </summary>
/// <param name="Mesh">The shared mesh geometry buffers.</param>
/// <param name="InstanceBuffer">The host-visible per-instance transform buffer.</param>
/// <param name="InstanceCount">The number of instances in the batch.</param>
/// <param name="UseWireframe">Whether to draw the mesh's derived edge indices with the line pipeline.</param>
/// <param name="ColorSlot">The aligned dynamic uniform slot index into <see cref="VulkanSceneResources.ColorBuffer"/>.</param>
internal sealed record VulkanBatch(
    VulkanMeshResources Mesh,
    VulkanBufferAllocation InstanceBuffer,
    uint InstanceCount,
    bool UseWireframe,
    uint ColorSlot);
