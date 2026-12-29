// SPDX-License-Identifier: MIT

using Silk.NET.Vulkan;

namespace Mocassin.Rendering.Backend.Vulkan;

/// <summary>
/// Per-size offscreen color/depth targets, framebuffer, and staging buffer used by one Vulkan render pass.
/// </summary>
/// <remarks>
/// The color image supports color attachment and transfer-source use; the staging buffer is host-visible and
/// writable as a transfer destination for readback. All native objects are created on the owning device pool and
/// released idempotently on disposal.
/// </remarks>
internal sealed unsafe class VulkanTargetResources : IDisposable
{
    private readonly VulkanDevicePool pool;
    private Image colorImage;
    private DeviceMemory colorMemory;
    private ImageView colorView;
    private Image depthImage;
    private DeviceMemory depthMemory;
    private ImageView depthView;
    private Framebuffer framebuffer;
    private VulkanBufferAllocation? staging;
    private bool disposed;

    public VulkanTargetResources(VulkanDevicePool pool, VulkanPipelineResources pipeline, int width, int height)
    {
        this.pool = pool;
        Width = width;
        Height = height;
        var vk = pool.Vk;
        var device = pool.Device;
        try
        {
            colorImage = CreateImage(vk, device, pipeline.ColorFormat, width, height, ImageAspectFlags.ColorBit, ImageUsageFlags.ColorAttachmentBit | ImageUsageFlags.TransferSrcBit, out colorMemory);
            colorView = CreateImageView(vk, device, colorImage, pipeline.ColorFormat, ImageAspectFlags.ColorBit);
            depthImage = CreateImage(vk, device, pipeline.DepthFormat, width, height, ImageAspectFlags.DepthBit, ImageUsageFlags.DepthStencilAttachmentBit, out depthMemory);
            depthView = CreateImageView(vk, device, depthImage, pipeline.DepthFormat, ImageAspectFlags.DepthBit);
            var attachments = stackalloc ImageView[2];
            attachments[0] = colorView;
            attachments[1] = depthView;
            var framebufferInfo = new FramebufferCreateInfo
            {
                SType = StructureType.FramebufferCreateInfo,
                RenderPass = pipeline.RenderPass,
                AttachmentCount = 2,
                PAttachments = attachments,
                Width = (uint)width,
                Height = (uint)height,
                Layers = 1,
            };
            var createdFramebuffer = default(Framebuffer);
            var result = vk.CreateFramebuffer(device, &framebufferInfo, null, &createdFramebuffer);
            if (result != Result.Success)
            {
                throw new InvalidOperationException($"Vulkan framebuffer creation failed: {result}.");
            }

            framebuffer = createdFramebuffer;

            staging = new VulkanBufferAllocation(
                pool,
                (ulong)width * (ulong)height * 4ul,
                BufferUsageFlags.TransferDstBit,
                MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit,
                MemoryPropertyFlags.HostCachedBit);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>
    /// Gets the target width in pixels.
    /// </summary>
    public int Width { get; }

    /// <summary>
    /// Gets the target height in pixels.
    /// </summary>
    public int Height { get; }

    /// <summary>
    /// Gets the offscreen color attachment image that receives the rendered frame.
    /// </summary>
    public Image ColorImage => colorImage;

    /// <summary>
    /// Gets the framebuffer combining the color and depth attachments.
    /// </summary>
    public Framebuffer Framebuffer => framebuffer;

    /// <summary>
    /// Gets the host-visible staging buffer used to read the rendered color image back to CPU memory.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The target has been disposed.</exception>
    public VulkanBufferAllocation Staging => staging ?? throw new ObjectDisposedException(nameof(VulkanTargetResources));

    /// <summary>
    /// Releases the staging buffer, framebuffer, image views, images, and memory. Repeated calls are no-ops.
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
        staging?.Dispose();
        staging = null;
        if (framebuffer.Handle != 0)
        {
            vk.DestroyFramebuffer(device, framebuffer, null);
        }

        if (depthView.Handle != 0)
        {
            vk.DestroyImageView(device, depthView, null);
        }

        if (depthImage.Handle != 0)
        {
            vk.DestroyImage(device, depthImage, null);
        }

        if (depthMemory.Handle != 0)
        {
            vk.FreeMemory(device, depthMemory, null);
        }

        if (colorView.Handle != 0)
        {
            vk.DestroyImageView(device, colorView, null);
        }

        if (colorImage.Handle != 0)
        {
            vk.DestroyImage(device, colorImage, null);
        }

        if (colorMemory.Handle != 0)
        {
            vk.FreeMemory(device, colorMemory, null);
        }
    }

    private Image CreateImage(
        Vk vk,
        Device device,
        Format format,
        int width,
        int height,
        ImageAspectFlags aspect,
        ImageUsageFlags usage,
        out DeviceMemory memory)
    {
        memory = default;
        var createInfo = new ImageCreateInfo
        {
            SType = StructureType.ImageCreateInfo,
            ImageType = ImageType.Type2D,
            Format = format,
            Extent = new Extent3D { Width = (uint)width, Height = (uint)height, Depth = 1 },
            MipLevels = 1,
            ArrayLayers = 1,
            Samples = SampleCountFlags.Count1Bit,
            Tiling = ImageTiling.Optimal,
            Usage = usage,
            SharingMode = SharingMode.Exclusive,
            InitialLayout = ImageLayout.Undefined,
        };
        var result = vk.CreateImage(device, &createInfo, null, out var image);
        if (result != Result.Success)
        {
            throw new InvalidOperationException($"Vulkan {aspect} image creation failed: {result}.");
        }

        try
        {
            MemoryRequirements requirements;
            vk.GetImageMemoryRequirements(device, image, &requirements);
            var allocateInfo = new MemoryAllocateInfo
            {
                SType = StructureType.MemoryAllocateInfo,
                AllocationSize = requirements.Size,
                MemoryTypeIndex = pool.FindMemoryType(requirements.MemoryTypeBits, MemoryPropertyFlags.DeviceLocalBit),
            };
            result = vk.AllocateMemory(device, &allocateInfo, null, out memory);
            if (result != Result.Success)
            {
                throw new InvalidOperationException($"Vulkan {aspect} image memory allocation failed: {result}.");
            }

            result = vk.BindImageMemory(device, image, memory, 0);
            if (result != Result.Success)
            {
                throw new InvalidOperationException($"Vulkan {aspect} image memory binding failed: {result}.");
            }

            return image;
        }
        catch
        {
            vk.DestroyImage(device, image, null);
            if (memory.Handle != 0)
            {
                vk.FreeMemory(device, memory, null);
                memory = default;
            }

            throw;
        }
    }

    private static ImageView CreateImageView(
        Vk vk,
        Device device,
        Image image,
        Format format,
        ImageAspectFlags aspect)
    {
        var viewInfo = new ImageViewCreateInfo
        {
            SType = StructureType.ImageViewCreateInfo,
            Image = image,
            ViewType = ImageViewType.Type2D,
            Format = format,
            Components = default,
            SubresourceRange = new ImageSubresourceRange
            {
                AspectMask = aspect,
                BaseMipLevel = 0,
                LevelCount = 1,
                BaseArrayLayer = 0,
                LayerCount = 1,
            },
        };
        var result = vk.CreateImageView(device, &viewInfo, null, out var view);
        if (result != Result.Success)
        {
            throw new InvalidOperationException($"Vulkan image view creation failed: {result}.");
        }

        return view;
    }
}
