// SPDX-License-Identifier: MIT

#pragma warning disable CS1591 // Public rendering contracts are documented in the design and XML summaries.
namespace Mocassin.Rendering.Backend;
/// <summary>RenderSurfacePlatform.</summary>
public enum RenderSurfacePlatform { Windows, Linux, MacOS, Headless }
/// <summary>RenderBackendKind.</summary>
public enum RenderBackendKind { Software2D, Vulkan }
/// <summary>RenderBackendStatus.</summary>
public enum RenderBackendStatus { Uninitialized, Ready, Lost, Failed }
/// <summary>RenderSurface.</summary>
public sealed record RenderSurface(int PixelWidth, int PixelHeight, double DpiScale, RenderSurfacePlatform Platform, bool IsVisible);
/// <summary>RenderBackendCapabilities.</summary>
public sealed record RenderBackendCapabilities(string ApiName, string Renderer, string Vendor, string Version,
    int MaxTextureSize, int MaxInstancesPerBatch, bool SupportsFramebufferReadback, bool SupportsInstancing)
{
    /// <summary>Gets a value indicating whether hardware/framebuffer MSAA is available.</summary>
    public bool SupportsMsaa { get; init; }

    /// <summary>Gets a value indicating whether FXAA post-processing is available.</summary>
    public bool SupportsFxaa { get; init; }

    /// <summary>Gets a value indicating whether SSAO is available.</summary>
    public bool SupportsSsao { get; init; }
}
/// <summary>RenderBackendLostEventArgs.</summary>
public sealed record RenderBackendLostEventArgs(string Reason, Exception? Exception);
/// <summary>RenderStatistics.</summary>
public sealed record RenderStatistics(int DrawCalls, int InstancesDrawn, int NodesCulled, long UploadedBytes, double LastFrameMilliseconds);
/// <summary>RenderBackendStatusChangedEventArgs.</summary>
public sealed record RenderBackendStatusChangedEventArgs(RenderBackendStatus Status, string? ReasonCode, string? Message, bool IsFallback);
