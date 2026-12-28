// SPDX-License-Identifier: MIT

using System.Runtime.InteropServices;
using Silk.NET.Vulkan;

namespace Mocassin.Rendering.Backend.Vulkan;

/// <summary>
/// Vertex layout shared by the Vulkan scene shaders: a 3-component position followed by a 3-component normal.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct VulkanVertex
{
    /// <summary>
    /// The local-space vertex position.
    /// </summary>
    public System.Numerics.Vector3 Position;

    /// <summary>
    /// The local-space vertex normal.
    /// </summary>
    public System.Numerics.Vector3 Normal;
}

/// <summary>
/// Device-lifetime Vulkan pipeline, render-pass, and descriptor-layout resources shared by all frames and targets.
/// </summary>
/// <remarks>
/// Construction loads the embedded SPIR-V shaders, creates the two uniform descriptor bindings (scene uniforms
/// and dynamic per-color uniforms), the offscreen render pass, and the triangle and line-list pipelines. Disposal
/// destroys every created handle and is idempotent.
/// </remarks>
internal sealed unsafe class VulkanPipelineResources : IDisposable
{
    private readonly VulkanDevicePool pool;
    private ShaderModule vertexShader;
    private ShaderModule fragmentShader;
    private DescriptorSetLayout descriptorSetLayout;
    private PipelineLayout pipelineLayout;
    private RenderPass renderPass;
    private Pipeline trianglePipeline;
    private Pipeline linePipeline;
    private bool disposed;

    public VulkanPipelineResources(VulkanDevicePool pool)
    {
        this.pool = pool;
        ColorFormat = pool.ColorFormat;
        DepthFormat = pool.DepthFormat;
        var vk = pool.Vk;
        var device = pool.Device;
        try
        {
            vertexShader = CreateShader(vk, device, "scene.vert.spv");
            fragmentShader = CreateShader(vk, device, "scene.frag.spv");
            descriptorSetLayout = CreateDescriptorSetLayout(vk, device);
            pipelineLayout = CreatePipelineLayout(vk, device, descriptorSetLayout);
            renderPass = CreateRenderPass(vk, device, ColorFormat, DepthFormat, out var colorSamples);
            if ((colorSamples & SampleCountFlags.Count1Bit) == 0)
            {
                throw new InvalidOperationException("Vulkan color attachment does not support single-sample rendering.");
            }

            trianglePipeline = CreatePipeline(vk, device, PrimitiveTopology.TriangleList);
            linePipeline = CreatePipeline(vk, device, PrimitiveTopology.LineList);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>
    /// Gets the color attachment format used by the render pass and offscreen targets.
    /// </summary>
    public Format ColorFormat { get; }

    /// <summary>
    /// Gets the depth attachment format used by the render pass and offscreen targets.
    /// </summary>
    public Format DepthFormat { get; }

    /// <summary>
    /// Gets the descriptor set layout with the scene and dynamic color uniform bindings.
    /// </summary>
    public DescriptorSetLayout DescriptorSetLayout => descriptorSetLayout;

    /// <summary>
    /// Gets the pipeline layout used for every draw.
    /// </summary>
    public PipelineLayout PipelineLayout => pipelineLayout;

    /// <summary>
    /// Gets the offscreen render pass with one color and one depth attachment.
    /// </summary>
    public RenderPass RenderPass => renderPass;

    /// <summary>
    /// Returns the pipeline for line-list or triangle-list primitives.
    /// </summary>
    /// <param name="lineList">Whether to return the line-list pipeline.</param>
    /// <returns>The matching graphics pipeline.</returns>
    public Pipeline PipelineFor(bool lineList) => lineList ? linePipeline : trianglePipeline;

    /// <summary>
    /// Destroys the pipelines, render pass, layouts, descriptor layout, and shader modules. Repeated calls are no-ops.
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
        if (linePipeline.Handle != 0)
        {
            vk.DestroyPipeline(device, linePipeline, null);
        }

        if (trianglePipeline.Handle != 0)
        {
            vk.DestroyPipeline(device, trianglePipeline, null);
        }

        if (renderPass.Handle != 0)
        {
            vk.DestroyRenderPass(device, renderPass, null);
        }

        if (pipelineLayout.Handle != 0)
        {
            vk.DestroyPipelineLayout(device, pipelineLayout, null);
        }

        if (descriptorSetLayout.Handle != 0)
        {
            vk.DestroyDescriptorSetLayout(device, descriptorSetLayout, null);
        }

        if (fragmentShader.Handle != 0)
        {
            vk.DestroyShaderModule(device, fragmentShader, null);
        }

        if (vertexShader.Handle != 0)
        {
            vk.DestroyShaderModule(device, vertexShader, null);
        }
    }

    private ShaderModule CreateShader(Vk vk, Device device, string suffix)
    {
        var bytes = LoadShader(suffix);
        ShaderModule module;
        fixed (byte* code = bytes)
        {
            var createInfo = new ShaderModuleCreateInfo
            {
                SType = StructureType.ShaderModuleCreateInfo,
                CodeSize = (nuint)bytes.Length,
                PCode = (uint*)code,
            };
            Check(vk.CreateShaderModule(device, &createInfo, null, &module), $"create shader {suffix}");
        }

        return module;
    }

    private static byte[] LoadShader(string suffix)
    {
        var assembly = typeof(VulkanPipelineResources).Assembly;
        var resource = assembly.GetManifestResourceNames()
            .Single(name => name.EndsWith(suffix, StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Missing embedded shader resource {suffix}.");
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        var bytes = memory.ToArray();
        if (bytes.Length == 0 || bytes.Length % 4 != 0)
        {
            throw new InvalidOperationException($"Embedded shader {suffix} is not valid SPIR-V word length.");
        }

        return bytes;
    }

    private static DescriptorSetLayout CreateDescriptorSetLayout(Vk vk, Device device)
    {
        var bindings = stackalloc DescriptorSetLayoutBinding[2];
        bindings[0] = new DescriptorSetLayoutBinding
        {
            Binding = 0,
            DescriptorType = DescriptorType.UniformBuffer,
            DescriptorCount = 1,
            StageFlags = ShaderStageFlags.VertexBit | ShaderStageFlags.FragmentBit,
        };
        bindings[1] = new DescriptorSetLayoutBinding
        {
            Binding = 1,
            DescriptorType = DescriptorType.UniformBufferDynamic,
            DescriptorCount = 1,
            StageFlags = ShaderStageFlags.FragmentBit,
        };
        var createInfo = new DescriptorSetLayoutCreateInfo
        {
            SType = StructureType.DescriptorSetLayoutCreateInfo,
            BindingCount = 2,
            PBindings = bindings,
        };
        DescriptorSetLayout layout;
        Check(vk.CreateDescriptorSetLayout(device, &createInfo, null, &layout), "create descriptor set layout");
        return layout;
    }

    private static PipelineLayout CreatePipelineLayout(Vk vk, Device device, DescriptorSetLayout layout)
    {
        var createInfo = new PipelineLayoutCreateInfo
        {
            SType = StructureType.PipelineLayoutCreateInfo,
            SetLayoutCount = 1,
            PSetLayouts = &layout,
        };
        PipelineLayout pipelineLayout;
        Check(vk.CreatePipelineLayout(device, &createInfo, null, &pipelineLayout), "create pipeline layout");
        return pipelineLayout;
    }

    private static RenderPass CreateRenderPass(Vk vk, Device device, Format colorFormat, Format depthFormat, out SampleCountFlags samples)
    {
        var color = new AttachmentDescription
        {
            Format = colorFormat,
            Samples = SampleCountFlags.Count1Bit,
            LoadOp = AttachmentLoadOp.Clear,
            StoreOp = AttachmentStoreOp.Store,
            StencilLoadOp = AttachmentLoadOp.DontCare,
            StencilStoreOp = AttachmentStoreOp.DontCare,
            InitialLayout = ImageLayout.Undefined,
            FinalLayout = ImageLayout.TransferSrcOptimal,
        };
        var depth = new AttachmentDescription
        {
            Format = depthFormat,
            Samples = SampleCountFlags.Count1Bit,
            LoadOp = AttachmentLoadOp.Clear,
            StoreOp = AttachmentStoreOp.DontCare,
            StencilLoadOp = AttachmentLoadOp.DontCare,
            StencilStoreOp = AttachmentStoreOp.DontCare,
            InitialLayout = ImageLayout.Undefined,
            FinalLayout = ImageLayout.DepthStencilAttachmentOptimal,
        };
        var attachments = stackalloc AttachmentDescription[2];
        attachments[0] = color;
        attachments[1] = depth;
        var colorReference = new AttachmentReference
        {
            Attachment = 0,
            Layout = ImageLayout.ColorAttachmentOptimal,
        };
        var depthReference = new AttachmentReference
        {
            Attachment = 1,
            Layout = ImageLayout.DepthStencilAttachmentOptimal,
        };
        var subpass = new SubpassDescription
        {
            PipelineBindPoint = PipelineBindPoint.Graphics,
            ColorAttachmentCount = 1,
            PColorAttachments = &colorReference,
            PDepthStencilAttachment = &depthReference,
        };
        var dependencies = stackalloc SubpassDependency[2];
        dependencies[0] = new SubpassDependency
        {
            SrcSubpass = uint.MaxValue,
            DstSubpass = 0,
            SrcStageMask = PipelineStageFlags.ColorAttachmentOutputBit | PipelineStageFlags.EarlyFragmentTestsBit,
            DstStageMask = PipelineStageFlags.ColorAttachmentOutputBit | PipelineStageFlags.EarlyFragmentTestsBit,
            DstAccessMask = AccessFlags.ColorAttachmentWriteBit | AccessFlags.DepthStencilAttachmentWriteBit,
        };
        dependencies[1] = new SubpassDependency
        {
            SrcSubpass = 0,
            DstSubpass = uint.MaxValue,
            SrcStageMask = PipelineStageFlags.ColorAttachmentOutputBit,
            DstStageMask = PipelineStageFlags.TransferBit,
            SrcAccessMask = AccessFlags.ColorAttachmentWriteBit,
            DstAccessMask = AccessFlags.TransferReadBit,
        };
        var createInfo = new RenderPassCreateInfo
        {
            SType = StructureType.RenderPassCreateInfo,
            AttachmentCount = 2,
            PAttachments = attachments,
            SubpassCount = 1,
            PSubpasses = &subpass,
            DependencyCount = 2,
            PDependencies = dependencies,
        };
        RenderPass renderPass;
        Check(vk.CreateRenderPass(device, &createInfo, null, &renderPass), "create render pass");
        samples = SampleCountFlags.Count1Bit;
        return renderPass;
    }

    private Pipeline CreatePipeline(Vk vk, Device device, PrimitiveTopology topology)
    {
        var stages = stackalloc PipelineShaderStageCreateInfo[2];
        fixed (byte* mainName = "main"u8)
        {
            stages[0] = new PipelineShaderStageCreateInfo
            {
                SType = StructureType.PipelineShaderStageCreateInfo,
                Stage = ShaderStageFlags.VertexBit,
                Module = vertexShader,
                PName = mainName,
            };
            stages[1] = new PipelineShaderStageCreateInfo
            {
                SType = StructureType.PipelineShaderStageCreateInfo,
                Stage = ShaderStageFlags.FragmentBit,
                Module = fragmentShader,
                PName = mainName,
            };
            var bindings = stackalloc VertexInputBindingDescription[2];
            bindings[0] = new VertexInputBindingDescription
            {
                Binding = 0,
                Stride = (uint)Marshal.SizeOf<VulkanVertex>(),
                InputRate = VertexInputRate.Vertex,
            };
            bindings[1] = new VertexInputBindingDescription
            {
                Binding = 1,
                Stride = 64,
                InputRate = VertexInputRate.Instance,
            };
            var attributes = stackalloc VertexInputAttributeDescription[6];
            attributes[0] = new VertexInputAttributeDescription
            {
                Location = 0,
                Binding = 0,
                Format = Format.R32G32B32Sfloat,
                Offset = 0,
            };
            attributes[1] = new VertexInputAttributeDescription
            {
                Location = 1,
                Binding = 0,
                Format = Format.R32G32B32Sfloat,
                Offset = 12,
            };
            for (var attribute = 0; attribute < 4; attribute++)
            {
                attributes[2 + attribute] = new VertexInputAttributeDescription
                {
                    Location = (uint)(2 + attribute),
                    Binding = 1,
                    Format = Format.R32G32B32A32Sfloat,
                    Offset = (uint)(attribute * 16),
                };
            }

            var vertexInput = new PipelineVertexInputStateCreateInfo
            {
                SType = StructureType.PipelineVertexInputStateCreateInfo,
                VertexBindingDescriptionCount = 2,
                PVertexBindingDescriptions = bindings,
                VertexAttributeDescriptionCount = 6,
                PVertexAttributeDescriptions = attributes,
            };
            var inputAssembly = new PipelineInputAssemblyStateCreateInfo
            {
                SType = StructureType.PipelineInputAssemblyStateCreateInfo,
                Topology = topology,
                PrimitiveRestartEnable = false,
            };
            var viewportState = new PipelineViewportStateCreateInfo
            {
                SType = StructureType.PipelineViewportStateCreateInfo,
                ViewportCount = 1,
                ScissorCount = 1,
            };
            var rasterization = new PipelineRasterizationStateCreateInfo
            {
                SType = StructureType.PipelineRasterizationStateCreateInfo,
                PolygonMode = PolygonMode.Fill,
                CullMode = CullModeFlags.None,
                FrontFace = FrontFace.CounterClockwise,
                LineWidth = 1f,
            };
            var multisample = new PipelineMultisampleStateCreateInfo
            {
                SType = StructureType.PipelineMultisampleStateCreateInfo,
                RasterizationSamples = SampleCountFlags.Count1Bit,
            };
            var depthStencil = new PipelineDepthStencilStateCreateInfo
            {
                SType = StructureType.PipelineDepthStencilStateCreateInfo,
                DepthTestEnable = true,
                DepthWriteEnable = true,
                DepthCompareOp = CompareOp.Less,
            };
            var blendAttachment = new PipelineColorBlendAttachmentState
            {
                BlendEnable = true,
                SrcColorBlendFactor = BlendFactor.One,
                DstColorBlendFactor = BlendFactor.OneMinusSrcAlpha,
                ColorBlendOp = BlendOp.Add,
                SrcAlphaBlendFactor = BlendFactor.One,
                DstAlphaBlendFactor = BlendFactor.OneMinusSrcAlpha,
                AlphaBlendOp = BlendOp.Add,
                ColorWriteMask = ColorComponentFlags.RBit | ColorComponentFlags.GBit | ColorComponentFlags.BBit | ColorComponentFlags.ABit,
            };
            var colorBlend = new PipelineColorBlendStateCreateInfo
            {
                SType = StructureType.PipelineColorBlendStateCreateInfo,
                AttachmentCount = 1,
                PAttachments = &blendAttachment,
            };
            var dynamicStates = stackalloc DynamicState[2];
            dynamicStates[0] = DynamicState.Viewport;
            dynamicStates[1] = DynamicState.Scissor;
            var dynamicState = new PipelineDynamicStateCreateInfo
            {
                SType = StructureType.PipelineDynamicStateCreateInfo,
                DynamicStateCount = 2,
                PDynamicStates = dynamicStates,
            };
            var createInfo = new GraphicsPipelineCreateInfo
            {
                SType = StructureType.GraphicsPipelineCreateInfo,
                StageCount = 2,
                PStages = stages,
                PVertexInputState = &vertexInput,
                PInputAssemblyState = &inputAssembly,
                PViewportState = &viewportState,
                PRasterizationState = &rasterization,
                PMultisampleState = &multisample,
                PDepthStencilState = &depthStencil,
                PColorBlendState = &colorBlend,
                PDynamicState = &dynamicState,
                Layout = pipelineLayout,
                RenderPass = renderPass,
                Subpass = 0,
                BasePipelineHandle = default,
                BasePipelineIndex = -1,
            };
            Pipeline pipeline;
            Check(vk.CreateGraphicsPipelines(device, default, 1, &createInfo, null, &pipeline), "create graphics pipeline");
            return pipeline;
        }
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
/// Signals that Vulkan reported <c>VK_ERROR_DEVICE_LOST</c> during a pipeline operation so the session can attempt
/// one shared device recreation before falling back.
/// </summary>
internal sealed class VulkanDeviceLostException : Exception
{
    /// <summary>
    /// Initializes the exception with a diagnostic message.
    /// </summary>
    /// <param name="message">The diagnostic message describing the failed operation.</param>
    public VulkanDeviceLostException(string message) : base(message)
    {
    }
}
