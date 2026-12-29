// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Consoles;
using Mocassin.App.ViewModels.Viewer;
using Mocassin.Rendering.Backend;
using Mocassin.Rendering.Backend.Sessions;
using Mocassin.Rendering.Backend.Vulkan;

namespace Mocassin.App.Tests.Viewer;

/// <summary>
/// Render statistics and diagnostics expose the selected adapter, viewport, and frame phase breakdown.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ViewerRenderDiagnosticsTests
{
    [Fact]
    public async Task StatsAndDiagnosticsExposeAdapterViewportAndPhaseBreakdown()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var console = new ConsoleService(new InlineUiDispatcher(), TimeProvider.System);
        var document = ViewerTestSupport.CreateDocument(entry, console: console);
        await document.EnsureInitializedAsync();
        var selection = new RenderBackendSelection(
            new VulkanBackendFactory(),
            "vulkan",
            RenderBackendKind.Vulkan,
            "VulkanAvailable",
            "Vulkan",
            "Hardware-accelerated 3D renderer.",
            false,
            false);
        var capabilities = new RenderBackendCapabilities(
            "Vulkan",
            "AMD Radeon 780M (RADV PHOENIX)",
            "0x1002",
            "25.0.7",
            16384,
            100000,
            true,
            true)
        {
            DeviceType = "IntegratedGpu",
            DeviceId = 0x15bf,
        };
        document.Viewer.UpdateRenderStatus(new ViewerRenderStatus(
            selection,
            RenderBackendStatus.Ready,
            "VulkanAvailable",
            "Vulkan renderer ready on AMD Radeon 780M (RADV PHOENIX).",
            false,
            false,
            "Vulkan",
            "Hardware-accelerated 3D renderer.")
        {
            Capabilities = capabilities,
        });
        document.Viewer.UpdateRenderStatistics(new RenderStatistics(1, 12, 0, 192, 3.25)
        {
            FrameWidth = 1920,
            FrameHeight = 1080,
            SceneMilliseconds = 0.01,
            CommandRecordingMilliseconds = 0.05,
            SubmitWaitMilliseconds = 1.2,
            ReadbackMilliseconds = 1.9,
        });

        var statsText = document.Viewer.RenderStatsText;
        Assert.NotNull(statsText);
        Assert.Contains(
            "1 draw(s), 12 instance(s), 0 culled, 192 B uploaded, 1920×1080, 3.25 ms",
            statsText,
            StringComparison.Ordinal);
        Assert.Contains(
            "scene 0.01, record 0.05, wait 1.2, readback 1.9",
            statsText,
            StringComparison.Ordinal);

        document.OpenDiagnosticsCommand.Execute(null);
        var report = Assert.Single(
            console.ApplicationChannel.VisibleEntries,
            entry => entry.Message.Contains("Renderer report:", StringComparison.Ordinal));
        Assert.Contains("adapter=AMD Radeon 780M (RADV PHOENIX)", report.Message, StringComparison.Ordinal);
        Assert.Contains("vendor=0x1002", report.Message, StringComparison.Ordinal);
        Assert.Contains("driver=25.0.7", report.Message, StringComparison.Ordinal);
        Assert.Contains("deviceType=IntegratedGpu", report.Message, StringComparison.Ordinal);
        Assert.Contains("deviceId=0x15BF", report.Message, StringComparison.Ordinal);
        Assert.Contains("viewport=1920x1080", report.Message, StringComparison.Ordinal);
        Assert.Contains(
            "phases(ms) scene=0.01 record=0.05 submitWait=1.2 readback=1.9",
            report.Message,
            StringComparison.Ordinal);
        Assert.DoesNotContain("detail=none", report.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DiagnosticsReportMissingStatsAndCapabilitiesExplicitly()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var console = new ConsoleService(new InlineUiDispatcher(), TimeProvider.System);
        var document = ViewerTestSupport.CreateDocument(entry, console: console);
        document.OpenDiagnosticsCommand.Execute(null);
        var report = Assert.Single(
            console.ApplicationChannel.VisibleEntries,
            entry => entry.Message.Contains("Renderer report:", StringComparison.Ordinal));
        Assert.Contains("viewport=unknown; stats=none", report.Message, StringComparison.Ordinal);
    }
}
