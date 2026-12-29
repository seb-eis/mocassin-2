// SPDX-License-Identifier: MIT

namespace Mocassin.Rendering.Backend;

/// <summary>
/// Host platform used by backend selection, probe policy, and surface validation.
/// </summary>
public enum RenderSurfacePlatform
{
    /// <summary>Windows desktop.</summary>
    Windows,

    /// <summary>Linux desktop or headless server.</summary>
    Linux,

    /// <summary>macOS desktop; software 2D projection is the normal renderer.</summary>
    MacOS,

    /// <summary>Headless or test host with no windowing platform.</summary>
    Headless,
}

/// <summary>
/// Identifies one rendering backend implementation.
/// </summary>
public enum RenderBackendKind
{
    /// <summary>Deterministic CPU software 2D projection backend.</summary>
    Software2D,

    /// <summary>Native offscreen Vulkan backend for Windows and Linux.</summary>
    Vulkan,
}

/// <summary>
/// Lifecycle state of one render backend or lease.
/// </summary>
public enum RenderBackendStatus
{
    /// <summary>The backend has not been initialized yet.</summary>
    Uninitialized,

    /// <summary>The backend is initialized and can accept frames.</summary>
    Ready,

    /// <summary>The native graphics device or context was lost and requires fallback or recovery.</summary>
    Lost,

    /// <summary>The backend failed to initialize or render and cannot continue on the current device.</summary>
    Failed,
}

/// <summary>
/// Immutable description of the output surface in device pixels.
/// </summary>
/// <param name="PixelWidth">The surface width in physical pixels, which must be positive.</param>
/// <param name="PixelHeight">The surface height in physical pixels, which must be positive.</param>
/// <param name="DpiScale">The display scale factor applied to logical coordinates (1.0 for 96 DPI).</param>
/// <param name="Platform">The host platform used for backend selection and surface validation.</param>
/// <param name="IsVisible">Whether the owning host is currently visible and allowed to render.</param>
public sealed record RenderSurface(int PixelWidth, int PixelHeight, double DpiScale, RenderSurfacePlatform Platform, bool IsVisible);

/// <summary>
/// Describes the public capabilities reported by one initialized render backend.
/// </summary>
/// <param name="ApiName">The graphics API name, for example <c>Vulkan</c> or <c>Software2D</c>.</param>
/// <param name="Renderer">The renderer or adapter display name.</param>
/// <param name="Vendor">The adapter vendor or implementation owner.</param>
/// <param name="Version">The API, driver, or backend version string.</param>
/// <param name="MaxTextureSize">The maximum supported texture or offscreen target dimension in pixels.</param>
/// <param name="MaxInstancesPerBatch">The maximum number of instances submitted in one draw batch.</param>
/// <param name="SupportsFramebufferReadback">Whether rendered frames can be read back to CPU memory.</param>
/// <param name="SupportsInstancing">Whether the backend accepts instanced draw submissions.</param>
public sealed record RenderBackendCapabilities(string ApiName, string Renderer, string Vendor, string Version,
    int MaxTextureSize, int MaxInstancesPerBatch, bool SupportsFramebufferReadback, bool SupportsInstancing)
{
    /// <summary>
    /// Gets a value indicating whether hardware/framebuffer MSAA is available. MSAA is currently deferred, so
    /// built-in backends report <see langword="false"/> even when this compatibility flag is parsed from settings.
    /// </summary>
    public bool SupportsMsaa { get; init; }

    /// <summary>
    /// Gets a value indicating whether FXAA post-processing is available. FXAA is currently deferred, so
    /// built-in backends report <see langword="false"/>.
    /// </summary>
    public bool SupportsFxaa { get; init; }

    /// <summary>
    /// Gets a value indicating whether SSAO is available. SSAO is currently deferred, so built-in backends report
    /// <see langword="false"/>.
    /// </summary>
    public bool SupportsSsao { get; init; }

    /// <summary>
    /// Gets the selected adapter's device type, such as <c>IntegratedGpu</c>, <c>DiscreteGpu</c>, or <c>Cpu</c>,
    /// when known. Distinguishes hardware Vulkan devices from CPU/software adapters in diagnostics.
    /// </summary>
    public string? DeviceType { get; init; }

    /// <summary>
    /// Gets the selected adapter's numeric device identifier, when known. Zero when the backend does not expose one.
    /// </summary>
    public uint DeviceId { get; init; }
}

/// <summary>
/// Event payload reporting that a backend lost its native graphics context.
/// </summary>
/// <param name="Reason">A short stable reason code describing the loss.</param>
/// <param name="Exception">The underlying exception, when one is available.</param>
public sealed record RenderBackendLostEventArgs(string Reason, Exception? Exception);

/// <summary>
/// Snapshot of the most recent render statistics for one backend.
/// </summary>
/// <param name="DrawCalls">The number of draw batches submitted for the frame.</param>
/// <param name="InstancesDrawn">The number of primitive instances drawn.</param>
/// <param name="NodesCulled">The number of scene nodes skipped because they were hidden or not rendered.</param>
/// <param name="UploadedBytes">The number of bytes uploaded to the backend for the frame.</param>
/// <param name="LastFrameMilliseconds">The wall-clock time spent rendering the last frame, in milliseconds.</param>
public sealed record RenderStatistics(int DrawCalls, int InstancesDrawn, int NodesCulled, long UploadedBytes, double LastFrameMilliseconds)
{
    /// <summary>
    /// Gets the rendered frame width in pixels. Zero when the backend does not report a viewport.
    /// </summary>
    public int FrameWidth { get; init; }

    /// <summary>
    /// Gets the rendered frame height in pixels. Zero when the backend does not report a viewport.
    /// </summary>
    public int FrameHeight { get; init; }

    /// <summary>
    /// Gets the time spent preparing cached scene resources for the last frame, in milliseconds.
    /// </summary>
    public double SceneMilliseconds { get; init; }

    /// <summary>
    /// Gets the time spent writing uniforms and recording commands for the last frame, in milliseconds.
    /// </summary>
    public double CommandRecordingMilliseconds { get; init; }

    /// <summary>
    /// Gets the time spent submitting the last frame and waiting for the device fence, in milliseconds.
    /// </summary>
    public double SubmitWaitMilliseconds { get; init; }

    /// <summary>
    /// Gets the time spent reading back, converting, and materializing the last frame image, in milliseconds.
    /// </summary>
    public double ReadbackMilliseconds { get; init; }
}

/// <summary>
/// Event payload reporting a backend status transition or fallback activation.
/// </summary>
/// <param name="Status">The new backend status.</param>
/// <param name="ReasonCode">A short stable reason code, or <see langword="null"/> when not applicable.</param>
/// <param name="Message">A diagnostic message for logs, banners, and the accessibility status text.</param>
/// <param name="IsFallback">Whether the transition moved a GPU-capable platform to the software fallback.</param>
public sealed record RenderBackendStatusChangedEventArgs(RenderBackendStatus Status, string? ReasonCode, string? Message, bool IsFallback);
