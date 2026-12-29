// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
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
/// Static mesh geometry is cached across frames and scene instance buffers are cached per scene; per-instance
/// transforms are supplied through a real instance vertex buffer and instanced draw calls.
/// </summary>
internal sealed unsafe class VulkanOffscreenRenderer : IDisposable
{
    private readonly VulkanDevicePool pool;
    private readonly long budgetBytes;
    private readonly VulkanPipelineResources pipeline;
    private readonly CommandPool commandPool;
    private readonly CommandBuffer commandBuffer;
    private readonly Fence fence;
    private readonly DescriptorPool descriptorPool;
    private readonly VulkanBufferAllocation sceneUniformBuffer;
    private readonly Dictionary<MeshKey, VulkanMeshResources> meshCache = [];
    private VulkanSceneResources? sceneResources;
    private RenderScene? sceneReference;
    private RenderScene? degradedSource;
    private RenderScene? degradedScene;
    private VulkanTargetResources? target;
    private bool disposed;

    /// <summary>
    /// Initializes the offscreen renderer and creates its pipeline, command, fence, descriptor, and uniform resources.
    /// </summary>
    /// <param name="pool">The shared device pool that owns the logical device and render thread.</param>
    /// <param name="budgetBytes">The optional positive GPU budget in bytes; zero disables budget enforcement.</param>
    public VulkanOffscreenRenderer(VulkanDevicePool pool, long budgetBytes = 0)
    {
        this.pool = pool;
        this.budgetBytes = budgetBytes;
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
            sceneUniformBuffer = new VulkanBufferAllocation(
                pool,
                192,
                BufferUsageFlags.UniformBufferBit,
                MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>
    /// Renders one live frame into the cached surface target, applying LOD degradation if the scene exceeds the
    /// configured GPU budget.
    /// </summary>
    /// <param name="scene">The immutable scene to render.</param>
    /// <param name="camera">The active camera in world coordinates.</param>
    /// <param name="options">Clear, background, and sample options.</param>
    /// <param name="surface">The output surface whose pixel dimensions select the cached target.</param>
    /// <returns>The rendered frame and statistics.</returns>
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

        scene = ApplyBudget(scene);
        EnsureTarget(surface.PixelWidth, surface.PixelHeight);
        return RenderToTarget(scene, camera, options, target!);
    }

    /// <summary>
    /// Captures one serialized offscreen frame at explicit dimensions using a temporary target up to the 8192-pixel
    /// export limit.
    /// </summary>
    /// <param name="scene">The immutable scene to render.</param>
    /// <param name="camera">The active camera in world coordinates.</param>
    /// <param name="request">The capture dimensions, transparency, and background options.</param>
    /// <returns>The immutable BGRA premultiplied frame image.</returns>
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

        scene = ApplyBudget(scene);
        using var captureTarget = new VulkanTargetResources(pool, pipeline, request.PixelWidth, request.PixelHeight);
        var options = new RenderFrameOptions(false, !request.TransparentBackground, request.Background, 1);
        return RenderToTarget(scene, camera, options, captureTarget).Image;
    }

    /// <summary>
    /// Releases all per-instance renderer resources and cached GPU buffers. Must run on the pool render thread.
    /// Repeated calls are no-ops.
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
        target?.Dispose();
        target = null;
        sceneResources?.Dispose();
        sceneResources = null;
        foreach (var mesh in meshCache.Values)
        {
            mesh.Dispose();
        }

        meshCache.Clear();
        sceneUniformBuffer?.Dispose();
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

        pipeline.Dispose();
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
        var sceneUploaded = GetSceneResources(scene);
        var resources = sceneResources!;
        var sceneTimestamp = Stopwatch.GetTimestamp();
        WriteSceneUniforms(scene, camera, width, height);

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
        bufferInfos[0] = new DescriptorBufferInfo { Buffer = sceneUniformBuffer.Buffer, Offset = 0, Range = 192 };
        bufferInfos[1] = new DescriptorBufferInfo { Buffer = resources.ColorBuffer.Buffer, Offset = 0, Range = 32 };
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

        var vertexBuffers = stackalloc Silk.NET.Vulkan.Buffer[2];
        var vertexOffsets = stackalloc ulong[2];
        vertexOffsets[0] = 0;
        vertexOffsets[1] = 0;
        foreach (var batch in resources.Batches)
        {
            var useLinePipeline = batch.Mesh.IsLinePrimitive || batch.UseWireframe;
            var useEdgeIndices = batch.UseWireframe && batch.Mesh.EdgeIndexBuffer is not null;
            var indexCount = useEdgeIndices ? batch.Mesh.EdgeIndexCount : batch.Mesh.IndexCount;
            if (indexCount == 0)
            {
                continue;
            }

            vk.CmdBindPipeline(
                commandBuffer,
                PipelineBindPoint.Graphics,
                pipeline.PipelineFor(useLinePipeline));
            vertexBuffers[0] = batch.Mesh.VertexBuffer.Buffer;
            vertexBuffers[1] = batch.InstanceBuffer.Buffer;
            vk.CmdBindVertexBuffers(commandBuffer, 0, 2, vertexBuffers, vertexOffsets);
            var indexBuffer = useEdgeIndices && batch.Mesh.EdgeIndexBuffer is not null
                ? batch.Mesh.EdgeIndexBuffer
                : batch.Mesh.IndexBuffer;
            vk.CmdBindIndexBuffer(commandBuffer, indexBuffer.Buffer, 0, IndexType.Uint32);
            var dynamicOffset = checked((uint)(batch.ColorSlot * resources.ColorAlignment));
            vk.CmdBindDescriptorSets(
                commandBuffer,
                PipelineBindPoint.Graphics,
                pipeline.PipelineLayout,
                0,
                1,
                &descriptorSet,
                1,
                &dynamicOffset);
            vk.CmdDrawIndexed(commandBuffer, indexCount, batch.InstanceCount, 0, 0, 0);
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
        var recordTimestamp = Stopwatch.GetTimestamp();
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
        var waitTimestamp = Stopwatch.GetTimestamp();

        var pixels = GC.AllocateUninitializedArray<byte>(width * height * 4);
        currentTarget.Staging.Read(pixels);
        if (pipeline.ColorFormat == Format.R8G8B8A8Unorm)
        {
            ConvertRgbaToBgra(pixels);
        }

        var image = new RenderFrameImage(
            width,
            height,
            width * 4,
            RenderPixelFormat.Bgra8888Premultiplied,
            ImmutableCollectionsMarshal.AsImmutableArray(pixels));
        var endTimestamp = Stopwatch.GetTimestamp();
        var elapsed = Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds;
        var uploaded = sceneUploaded + 192;
        var statistics = new RenderStatistics(
            resources.Batches.Count,
            resources.TotalInstances,
            resources.NodesCulled,
            uploaded,
            elapsed)
        {
            FrameWidth = width,
            FrameHeight = height,
            SceneMilliseconds = Stopwatch.GetElapsedTime(startTimestamp, sceneTimestamp).TotalMilliseconds,
            CommandRecordingMilliseconds = Stopwatch.GetElapsedTime(sceneTimestamp, recordTimestamp).TotalMilliseconds,
            SubmitWaitMilliseconds = Stopwatch.GetElapsedTime(recordTimestamp, waitTimestamp).TotalMilliseconds,
            ReadbackMilliseconds = Stopwatch.GetElapsedTime(waitTimestamp, endTimestamp).TotalMilliseconds,
        };
        return new VulkanRenderResult(image, statistics);
    }

    /// <summary>
    /// Converts packed RGBA bytes in place to BGRA bytes by swapping the red and blue channel of each pixel.
    /// </summary>
    /// <param name="pixels">A pixel buffer whose length is a multiple of four bytes.</param>
    internal static void ConvertRgbaToBgra(Span<byte> pixels)
    {
        var words = MemoryMarshal.Cast<byte, uint>(pixels);
        for (var index = 0; index < words.Length; index++)
        {
            var value = words[index];
            words[index] = (value & 0xFF00FF00u) |
                ((value & 0x00FF0000u) >> 16) |
                ((value & 0x000000FFu) << 16);
        }
    }

    private RenderScene ApplyBudget(RenderScene scene)
    {
        if (budgetBytes <= 0 || EstimateSceneBytes(scene) <= budgetBytes)
        {
            return scene;
        }

        if (ReferenceEquals(degradedSource, scene) && degradedScene is not null)
        {
            return degradedScene;
        }

        var nodes = new List<SceneNode>(scene.Nodes.Length);
        foreach (var node in scene.Nodes)
        {
            if (node.Mesh.SubdivisionLevel <= 0 || node.Kind == SceneNodeKind.Label)
            {
                nodes.Add(node);
                continue;
            }

            var mesh = MeshFactory.Create(node.Mesh.Kind, 0);
            var instances = node.Instances is { } buffer
                ? buffer with { MeshKey = mesh.Key }
                : null;
            nodes.Add(new SceneNode
            {
                NodeId = node.NodeId,
                Kind = node.Kind,
                Transform = node.Transform,
                Material = node.Material,
                Mesh = mesh,
                Tag = node.Tag,
                IsVisible = node.IsVisible,
                IsPickable = node.IsPickable,
                Instances = instances,
                Category = node.Category,
                Bounds = node.Bounds,
            });
        }

        var degraded = new RenderScene
        {
            Nodes = [.. nodes],
            Box = scene.Box,
            Lighting = scene.Lighting,
            Guides = scene.Guides,
            Labels = scene.Labels,
            VisibleCategories = scene.VisibleCategories,
            EstimatedGpuBytes = scene.EstimatedGpuBytes,
        };
        if (EstimateSceneBytes(degraded) > budgetBytes)
        {
            throw new RenderBackendBudgetExceededException(
                $"The scene exceeds the Vulkan lease GPU budget of {budgetBytes} bytes after LOD degradation.");
        }

        degradedSource = scene;
        degradedScene = degraded;
        return degraded;
    }

    private static long EstimateSceneBytes(RenderScene scene)
    {
        long bytes = 0;
        foreach (var node in scene.Nodes)
        {
            if (!node.IsVisible || node.Kind == SceneNodeKind.Label)
            {
                continue;
            }

            bytes += 256;
            bytes += node.Mesh.Vertices.Length * 32L;
            bytes += node.Mesh.Indices.Length * 4L;
            bytes += (node.Instances?.Instances.Length ?? 1) * 64L;
        }

        return bytes;
    }

    private long GetSceneResources(RenderScene scene)
    {
        if (sceneResources is not null && ReferenceEquals(sceneReference, scene))
        {
            return 0;
        }

        sceneResources?.Dispose();
        sceneResources = null;
        sceneReference = scene;
        long meshUpload = 0;
        var resources = VulkanSceneResources.Build(
            pool,
            scene,
            mesh =>
            {
                if (meshCache.TryGetValue(mesh.Key, out var existing))
                {
                    return existing;
                }

                var created = VulkanMeshResources.Create(pool, mesh);
                meshCache.Add(mesh.Key, created);
                meshUpload += created.UploadedBytes;
                return created;
            });
        var uploaded = resources.UploadedBytes + meshUpload;
        if (budgetBytes > 0 && uploaded > budgetBytes)
        {
            resources.Dispose();
            throw new RenderBackendBudgetExceededException(
                $"Vulkan scene upload of {uploaded} bytes exceeds the lease GPU budget of {budgetBytes} bytes.");
        }

        sceneResources = resources;
        return uploaded;
    }

    private void WriteSceneUniforms(RenderScene scene, Camera camera, int width, int height)
    {
        Span<float> values = stackalloc float[48];
        var viewProjection = camera.GetMatrices(width / (float)height).ViewProjection *
            Matrix4x4.CreateScale(1f, -1f, 1f);
        WriteMatrix(values, 0, viewProjection);
        WriteVector(values, 16, camera.Position.X, camera.Position.Y, camera.Position.Z, 1f);
        var ambient = scene.Lighting?.Ambient ?? new RenderColor(48, 48, 48);
        WriteVector(values, 20, ambient.R / 255f, ambient.G / 255f, ambient.B / 255f, 1f);
        var directional = scene.Lighting?.Directional ?? [];
        WriteLightDirection(values, 24, directional, 0);
        WriteLightColor(values, 28, directional, 0);
        WriteLightDirection(values, 32, directional, 1);
        WriteLightColor(values, 36, directional, 1);
        var point = scene.Lighting?.Point ?? [];
        if (!point.IsDefaultOrEmpty)
        {
            var light = point[0];
            WriteVector(values, 40, light.Position.X, light.Position.Y, light.Position.Z, Math.Max(0.0001f, light.Range));
            WriteVector(values, 44, light.Color.R / 255f, light.Color.G / 255f, light.Color.B / 255f, light.Intensity);
        }
        else
        {
            WriteVector(values, 40, 0f, 0f, 0f, 1f);
            WriteVector(values, 44, 1f, 1f, 1f, 0f);
        }

        sceneUniformBuffer.Write<float>(values);

        static void WriteMatrix(Span<float> values, int offset, Matrix4x4 matrix)
        {
            var source = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref matrix, 1));
            var floats = MemoryMarshal.Cast<byte, float>(source);
            for (var index = 0; index < 16; index++)
            {
                values[offset + index] = floats[index];
            }
        }

        static void WriteVector(Span<float> values, int offset, float x, float y, float z, float w)
        {
            values[offset] = x;
            values[offset + 1] = y;
            values[offset + 2] = z;
            values[offset + 3] = w;
        }

        static void WriteLightDirection(Span<float> values, int offset, ImmutableArray<DirectionalLight> lights, int index)
        {
            if (index < lights.Length)
            {
                var direction = lights[index].Direction;
                if (direction.LengthSquared() > 1e-8f)
                {
                    direction = Vector3.Normalize(direction);
                }

                WriteVector(values, offset, direction.X, direction.Y, direction.Z, lights[index].Intensity);
            }
            else
            {
                WriteVector(values, offset, 0f, 0f, 1f, 0f);
            }
        }

        static void WriteLightColor(Span<float> values, int offset, ImmutableArray<DirectionalLight> lights, int index)
        {
            if (index < lights.Length)
            {
                var color = lights[index].Color;
                WriteVector(values, offset, color.R / 255f, color.G / 255f, color.B / 255f, 1f);
            }
            else
            {
                WriteVector(values, offset, 1f, 1f, 1f, 0f);
            }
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
}

/// <summary>
/// Result of one Vulkan offscreen render.
/// </summary>
/// <param name="Image">The rendered premultiplied BGRA frame image.</param>
/// <param name="Statistics">The draw, instance, cull, upload, and timing statistics.</param>
internal sealed record VulkanRenderResult(RenderFrameImage Image, RenderStatistics Statistics);

/// <summary>
/// Signals that a scene or upload exceeds the Vulkan lease GPU budget even after LOD degradation.
/// </summary>
internal sealed class RenderBackendBudgetExceededException : Exception
{
    /// <summary>
    /// Initializes the exception with a diagnostic message.
    /// </summary>
    /// <param name="message">The diagnostic message describing the exceeded budget.</param>
    public RenderBackendBudgetExceededException(string message) : base(message)
    {
    }
}
