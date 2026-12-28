// SPDX-License-Identifier: MIT

#pragma warning disable CS1591

using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Mocassin.Rendering.Backend.Frames;
using Mocassin.Rendering.Cameras;
using Mocassin.Rendering.Scenes;
using Silk.NET.Vulkan;
using RenderScene = Mocassin.Rendering.Scenes.Scene;

namespace Mocassin.Rendering.Backend.Vulkan;

/// <summary>
/// Renders scenes into an offscreen Vulkan color/depth target and reads back immutable BGRA frames.
/// This object is owned by one backend lease and must only be called on its pool's render thread.
/// </summary>
internal sealed unsafe class VulkanOffscreenRenderer : IDisposable
{
    private readonly VulkanDevicePool pool;
    private readonly VulkanPipelineResources pipeline;
    private readonly CommandPool commandPool;
    private readonly CommandBuffer commandBuffer;
    private readonly Fence fence;
    private readonly DescriptorPool descriptorPool;
    private VulkanTargetResources? target;
    private bool disposed;

    public VulkanOffscreenRenderer(VulkanDevicePool pool)
    {
        this.pool = pool;
        var vk = pool.Vk;
        var device = pool.Device;
        pipeline = new VulkanPipelineResources(pool);
        try
        {
            var poolInfo = new CommandPoolCreateInfo
            {
                SType = StructureType.CommandPoolCreateInfo,
                Flags = CommandPoolCreateFlags.ResetCommandBufferBit,
                QueueFamilyIndex = pool.GraphicsQueueFamily,
            };
            Check(vk.CreateCommandPool(device, &poolInfo, null, out commandPool), "create command pool");
            var allocateInfo = new CommandBufferAllocateInfo
            {
                SType = StructureType.CommandBufferAllocateInfo,
                CommandPool = commandPool,
                Level = CommandBufferLevel.Primary,
                CommandBufferCount = 1,
            };
            Check(vk.AllocateCommandBuffers(device, &allocateInfo, out commandBuffer), "allocate command buffer");
            var fenceInfo = new FenceCreateInfo { SType = StructureType.FenceCreateInfo };
            Check(vk.CreateFence(device, &fenceInfo, null, out fence), "create fence");
            descriptorPool = CreateDescriptorPool(vk, device);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public VulkanRenderResult Render(RenderScene scene, Camera camera, RenderFrameOptions options, RenderSurface surface)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(camera);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(surface);
        if (surface.PixelWidth <= 0 || surface.PixelHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(surface), "Render surface dimensions must be positive.");
        }

        EnsureTarget(surface.PixelWidth, surface.PixelHeight);
        return RenderToTarget(scene, camera, options, target!);
    }

    public RenderFrameImage Capture(RenderScene scene, Camera camera, RenderCaptureRequest request)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(camera);
        ArgumentNullException.ThrowIfNull(request);
        if (request.PixelWidth <= 0 || request.PixelHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "Capture dimensions must be positive.");
        }

        if (request.PixelWidth > 8192 || request.PixelHeight > 8192)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "Capture dimensions exceed the 8192 pixel limit.");
        }

        using var captureTarget = new VulkanTargetResources(pool, pipeline, request.PixelWidth, request.PixelHeight);
        var options = new RenderFrameOptions(false, !request.TransparentBackground, request.Background, 1);
        return RenderToTarget(scene, camera, options, captureTarget).Image;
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
        target?.Dispose();
        target = null;
        pipeline.Dispose();
        if (descriptorPool.Handle != 0)
        {
            vk.DestroyDescriptorPool(device, descriptorPool, null);
        }

        if (fence.Handle != 0)
        {
            vk.DestroyFence(device, fence, null);
        }

        if (commandPool.Handle != 0)
        {
            vk.DestroyCommandPool(device, commandPool, null);
        }
    }

    private VulkanRenderResult RenderToTarget(
        RenderScene scene,
        Camera camera,
        RenderFrameOptions options,
        VulkanTargetResources currentTarget)
    {
        var startTimestamp = Stopwatch.GetTimestamp();
        var width = currentTarget.Width;
        var height = currentTarget.Height;
        var vertices = new List<VulkanVertex>();
        var indices = new List<uint>();
        var batches = new List<Batch>();
        var instancesDrawn = 0;
        var nodesCulled = 0;
        BuildBatches(scene, vertices, indices, batches, ref instancesDrawn, ref nodesCulled);

        var vertexArray = vertices.ToArray();
        var indexArray = indices.ToArray();
        var vertexBufferSize = Math.Max(24ul, (ulong)vertexArray.Length * (ulong)Marshal.SizeOf<VulkanVertex>());
        var indexBufferSize = Math.Max(4ul, (ulong)indexArray.Length * sizeof(uint));
        var alignment = pool.MinUniformBufferOffsetAlignment;
        var colorBufferSize = Math.Max(alignment, alignment * (ulong)Math.Max(1, batches.Count));
        const ulong sceneBufferSize = 64;

        var sceneBuffer = new VulkanBufferAllocation(
            pool,
            sceneBufferSize,
            BufferUsageFlags.UniformBufferBit,
            MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit);
        VulkanBufferAllocation? colorBuffer = null;
        VulkanBufferAllocation? vertexBuffer = null;
        VulkanBufferAllocation? indexBuffer = null;
        try
        {
            colorBuffer = new VulkanBufferAllocation(
                pool,
                colorBufferSize,
                BufferUsageFlags.UniformBufferBit,
                MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit);
            vertexBuffer = new VulkanBufferAllocation(
                pool,
                vertexBufferSize,
                BufferUsageFlags.VertexBufferBit,
                MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit);
            indexBuffer = new VulkanBufferAllocation(
                pool,
                indexBufferSize,
                BufferUsageFlags.IndexBufferBit,
                MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit);

            var viewProjection = camera.GetMatrices(width / (float)height).ViewProjection *
                Matrix4x4.CreateScale(1f, -1f, 1f);
            sceneBuffer.Write([viewProjection]);
            var colorBytes = new byte[colorBufferSize];
            for (var index = 0; index < batches.Count; index++)
            {
                var batch = batches[index];
                var alpha = Math.Clamp(batch.Color.A / 255f * Math.Clamp(batch.Opacity, 0f, 1f), 0f, 1f);
                var offset = checked((int)((ulong)index * alignment));
                colorBytes[offset] = (byte)Math.Clamp((int)MathF.Round(batch.Color.B / 255f * alpha * 255f), 0, 255);
                colorBytes[offset + 1] = (byte)Math.Clamp((int)MathF.Round(batch.Color.G / 255f * alpha * 255f), 0, 255);
                colorBytes[offset + 2] = (byte)Math.Clamp((int)MathF.Round(batch.Color.R / 255f * alpha * 255f), 0, 255);
                colorBytes[offset + 3] = (byte)Math.Clamp((int)MathF.Round(alpha * 255f), 0, 255);
            }

            colorBuffer.Write(colorBytes);
            vertexBuffer.Write(vertexArray);
            indexBuffer.Write(indexArray);

            var vk = pool.Vk;
            var device = pool.Device;
            Check(vk.ResetDescriptorPool(device, descriptorPool, 0), "reset descriptor pool");
            var setLayout = pipeline.DescriptorSetLayout;
            var allocateInfo = new DescriptorSetAllocateInfo
            {
                SType = StructureType.DescriptorSetAllocateInfo,
                DescriptorPool = descriptorPool,
                DescriptorSetCount = 1,
                PSetLayouts = &setLayout,
            };
            Check(vk.AllocateDescriptorSets(device, &allocateInfo, out var descriptorSet), "allocate descriptor set");
            var bufferInfos = stackalloc DescriptorBufferInfo[2];
            bufferInfos[0] = new DescriptorBufferInfo { Buffer = sceneBuffer.Buffer, Offset = 0, Range = sceneBufferSize };
            bufferInfos[1] = new DescriptorBufferInfo { Buffer = colorBuffer.Buffer, Offset = 0, Range = 16 };
            var writes = stackalloc WriteDescriptorSet[2];
            writes[0] = new WriteDescriptorSet
            {
                SType = StructureType.WriteDescriptorSet,
                DstSet = descriptorSet,
                DstBinding = 0,
                DstArrayElement = 0,
                DescriptorCount = 1,
                DescriptorType = DescriptorType.UniformBuffer,
                PBufferInfo = &bufferInfos[0],
            };
            writes[1] = new WriteDescriptorSet
            {
                SType = StructureType.WriteDescriptorSet,
                DstSet = descriptorSet,
                DstBinding = 1,
                DstArrayElement = 0,
                DescriptorCount = 1,
                DescriptorType = DescriptorType.UniformBufferDynamic,
                PBufferInfo = &bufferInfos[1],
            };
            vk.UpdateDescriptorSets(device, 2, writes, 0, null);

            Check(vk.ResetCommandBuffer(commandBuffer, 0), "reset command buffer");
            var beginInfo = new CommandBufferBeginInfo
            {
                SType = StructureType.CommandBufferBeginInfo,
                Flags = CommandBufferUsageFlags.OneTimeSubmitBit,
            };
            Check(vk.BeginCommandBuffer(commandBuffer, &beginInfo), "begin command buffer");

            var clearColor = options.ClearBackground
                ? options.Background ?? new RenderColor(24, 27, 34)
                : new RenderColor(0, 0, 0, 0);
            var clearValues = stackalloc ClearValue[2];
            clearValues[0] = new ClearValue
            {
                Color = new ClearColorValue
                {
                    Float32_0 = clearColor.R / 255f,
                    Float32_1 = clearColor.G / 255f,
                    Float32_2 = clearColor.B / 255f,
                    Float32_3 = clearColor.A / 255f,
                },
            };
            clearValues[1] = new ClearValue { DepthStencil = new ClearDepthStencilValue { Depth = 1f, Stencil = 0 } };
            var renderArea = new Rect2D
            {
                Offset = new Offset2D { X = 0, Y = 0 },
                Extent = new Extent2D { Width = (uint)width, Height = (uint)height },
            };
            var renderPassInfo = new RenderPassBeginInfo
            {
                SType = StructureType.RenderPassBeginInfo,
                RenderPass = pipeline.RenderPass,
                Framebuffer = currentTarget.Framebuffer,
                RenderArea = renderArea,
                ClearValueCount = 2,
                PClearValues = clearValues,
            };
            vk.CmdBeginRenderPass(commandBuffer, &renderPassInfo, SubpassContents.Inline);
            var viewport = new Viewport
            {
                X = 0,
                Y = 0,
                Width = width,
                Height = height,
                MinDepth = 0,
                MaxDepth = 1,
            };
            var scissor = new Rect2D
            {
                Offset = new Offset2D { X = 0, Y = 0 },
                Extent = new Extent2D { Width = (uint)width, Height = (uint)height },
            };
            vk.CmdSetViewport(commandBuffer, 0, 1, &viewport);
            vk.CmdSetScissor(commandBuffer, 0, 1, &scissor);
            if (batches.Count > 0)
            {
                var vertex = vertexBuffer.Buffer;
                ulong vertexOffset = 0;
                vk.CmdBindVertexBuffers(commandBuffer, 0, 1, &vertex, &vertexOffset);
                vk.CmdBindIndexBuffer(commandBuffer, indexBuffer.Buffer, 0, IndexType.Uint32);
                bool? boundLinePipeline = null;
                for (var index = 0; index < batches.Count; index++)
                {
                    var batch = batches[index];
                    if (boundLinePipeline != batch.IsLine)
                    {
                        vk.CmdBindPipeline(commandBuffer, PipelineBindPoint.Graphics, pipeline.PipelineFor(batch.IsLine));
                        boundLinePipeline = batch.IsLine;
                    }

                    var dynamicOffset = checked((uint)((ulong)index * alignment));
                    vk.CmdBindDescriptorSets(
                        commandBuffer,
                        PipelineBindPoint.Graphics,
                        pipeline.PipelineLayout,
                        0,
                        1,
                        &descriptorSet,
                        1,
                        &dynamicOffset);
                    vk.CmdDrawIndexed(commandBuffer, batch.IndexCount, 1, batch.FirstIndex, 0, 0);
                }
            }

            vk.CmdEndRenderPass(commandBuffer);
            var copyRegion = new BufferImageCopy
            {
                BufferOffset = 0,
                BufferRowLength = 0,
                BufferImageHeight = 0,
                ImageSubresource = new ImageSubresourceLayers
                {
                    AspectMask = ImageAspectFlags.ColorBit,
                    MipLevel = 0,
                    BaseArrayLayer = 0,
                    LayerCount = 1,
                },
                ImageOffset = new Offset3D { X = 0, Y = 0, Z = 0 },
                ImageExtent = new Extent3D { Width = (uint)width, Height = (uint)height, Depth = 1 },
            };
            vk.CmdCopyImageToBuffer(
                commandBuffer,
                currentTarget.ColorImage,
                ImageLayout.TransferSrcOptimal,
                currentTarget.Staging.Buffer,
                1,
                &copyRegion);
            var barrier = new BufferMemoryBarrier
            {
                SType = StructureType.BufferMemoryBarrier,
                SrcAccessMask = AccessFlags.TransferWriteBit,
                DstAccessMask = AccessFlags.HostReadBit,
                SrcQueueFamilyIndex = uint.MaxValue,
                DstQueueFamilyIndex = uint.MaxValue,
                Buffer = currentTarget.Staging.Buffer,
                Offset = 0,
                Size = currentTarget.Staging.Size,
            };
            vk.CmdPipelineBarrier(
                commandBuffer,
                PipelineStageFlags.TransferBit,
                PipelineStageFlags.HostBit,
                0,
                0,
                null,
                1,
                &barrier,
                0,
                null);
            Check(vk.EndCommandBuffer(commandBuffer), "end command buffer");

            var command = commandBuffer;
            var submitInfo = new SubmitInfo
            {
                SType = StructureType.SubmitInfo,
                CommandBufferCount = 1,
                PCommandBuffers = &command,
            };
            var fenceHandle = fence;
            Check(vk.ResetFences(device, 1, &fenceHandle), "reset fence");
            Check(vk.QueueSubmit(pool.Queue, 1, &submitInfo, fenceHandle), "submit frame");
            Check(vk.WaitForFences(device, 1, &fenceHandle, true, ulong.MaxValue), "wait for frame");

            var byteCount = width * height * 4;
            var pixels = new byte[byteCount];
            currentTarget.Staging.Read(pixels);
            if (pipeline.ColorFormat == Format.R8G8B8A8Unorm)
            {
                for (var index = 0; index < pixels.Length; index += 4)
                {
                    (pixels[index], pixels[index + 2]) = (pixels[index + 2], pixels[index]);
                }
            }

            var elapsed = Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds;
            var uploaded = sceneBufferSize + colorBufferSize + vertexBufferSize + indexBufferSize;
            var statistics = new RenderStatistics(
                batches.Count,
                instancesDrawn,
                nodesCulled,
                checked((long)uploaded),
                elapsed);
            return new VulkanRenderResult(
                new RenderFrameImage(width, height, width * 4, RenderPixelFormat.Bgra8888Premultiplied, [.. pixels]),
                statistics);
        }
        finally
        {
            sceneBuffer.Dispose();
            colorBuffer?.Dispose();
            vertexBuffer?.Dispose();
            indexBuffer?.Dispose();
        }
    }

    private void EnsureTarget(int width, int height)
    {
        if (target is not null && target.Width == width && target.Height == height)
        {
            return;
        }

        target?.Dispose();
        target = new VulkanTargetResources(pool, pipeline, width, height);
    }

    private static void BuildBatches(
        RenderScene scene,
        List<VulkanVertex> vertices,
        List<uint> indices,
        List<Batch> batches,
        ref int instancesDrawn,
        ref int nodesCulled)
    {
        foreach (var node in scene.Nodes)
        {
            if (!node.IsVisible || node.Kind == SceneNodeKind.Label || node.Mesh.Vertices.IsDefaultOrEmpty || node.Mesh.Indices.IsDefaultOrEmpty)
            {
                nodesCulled++;
                continue;
            }

            var isLine = node.Mesh.Kind == MeshKind.LineSegment;
            if (node.Instances is { Instances.IsDefaultOrEmpty: false } instanceBuffer)
            {
                var groups = new List<ColorGroup>();
                foreach (var instance in instanceBuffer.Instances)
                {
                    var color = instance.Color ?? node.Material.Color;
                    var group = groups.FirstOrDefault(candidate => Equals(candidate.Color, color));
                    if (group is null)
                    {
                        group = new ColorGroup(color);
                        groups.Add(group);
                    }

                    group.Instances.Add(instance);
                }

                foreach (var group in groups)
                {
                    var startIndex = (uint)indices.Count;
                    foreach (var instance in group.Instances)
                    {
                        var transform = Matrix4x4.CreateScale(instance.Scale) *
                            Matrix4x4.CreateFromQuaternion(instance.Rotation) *
                            Matrix4x4.CreateTranslation(instance.Translation) *
                            node.Transform.Matrix;
                        AppendMesh(node.Mesh, transform, vertices, indices);
                        instancesDrawn++;
                    }

                    var indexCount = (uint)indices.Count - startIndex;
                    if (indexCount > 0)
                    {
                        batches.Add(new Batch(startIndex, indexCount, isLine, group.Color, node.Material.Opacity));
                    }
                }
            }
            else
            {
                var startIndex = (uint)indices.Count;
                AppendMesh(node.Mesh, node.Transform.Matrix, vertices, indices);
                var indexCount = (uint)indices.Count - startIndex;
                if (indexCount > 0)
                {
                    instancesDrawn++;
                    batches.Add(new Batch(startIndex, indexCount, isLine, node.Material.Color, node.Material.Opacity));
                }
            }
        }
    }

    private static void AppendMesh(
        Mesh mesh,
        Matrix4x4 transform,
        List<VulkanVertex> vertices,
        List<uint> indices)
    {
        var baseVertex = (uint)vertices.Count;
        foreach (var vertex in mesh.Vertices)
        {
            var position = Vector3.Transform(vertex.Position, transform);
            var normal = Vector3.TransformNormal(vertex.Normal, transform);
            if (normal.LengthSquared() > 1e-12f)
            {
                normal = Vector3.Normalize(normal);
            }

            vertices.Add(new VulkanVertex { Position = position, Normal = normal });
        }

        foreach (var index in mesh.Indices)
        {
            indices.Add(baseVertex + (uint)index);
        }
    }

    private static DescriptorPool CreateDescriptorPool(Vk vk, Device device)
    {
        var sizes = stackalloc DescriptorPoolSize[2];
        sizes[0] = new DescriptorPoolSize { Type = DescriptorType.UniformBuffer, DescriptorCount = 2 };
        sizes[1] = new DescriptorPoolSize { Type = DescriptorType.UniformBufferDynamic, DescriptorCount = 2 };
        var info = new DescriptorPoolCreateInfo
        {
            SType = StructureType.DescriptorPoolCreateInfo,
            MaxSets = 2,
            PoolSizeCount = 2,
            PPoolSizes = sizes,
        };
        Check(vk.CreateDescriptorPool(device, &info, null, out var descriptorPool), "create descriptor pool");
        return descriptorPool;
    }

    private static void Check(Result result, string operation)
    {
        if (result != Result.Success)
        {
            if (result == Result.ErrorDeviceLost)
            {
                throw new VulkanDeviceLostException($"Vulkan device lost during {operation}.");
            }

            throw new InvalidOperationException($"Vulkan {operation} failed: {result}.");
        }
    }

    private sealed class ColorGroup
    {
        public ColorGroup(RenderColor color) => Color = color;

        public RenderColor Color { get; }

        public List<InstanceTransform> Instances { get; } = [];
    }

    private readonly record struct Batch(
        uint FirstIndex,
        uint IndexCount,
        bool IsLine,
        RenderColor Color,
        float Opacity);
}

internal sealed record VulkanRenderResult(RenderFrameImage Image, RenderStatistics Statistics);
