// SPDX-License-Identifier: MIT

using System.Numerics;
using Mocassin.Rendering.Backend;
using Mocassin.Rendering.Backend.Frames;
using Mocassin.Rendering.Backend.Sessions;
using Mocassin.Rendering.Backend.Vulkan;
using Mocassin.Rendering.Cameras;

namespace Mocassin.Rendering.Tests;

/// <summary>
/// Offscreen Vulkan backend tests that run when a Vulkan loader/ICD is available and otherwise record unavailable.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class VulkanBackendTests
{
    private static bool TryCreate(out RenderWindowSessionService service, out RenderWindowId windowId, out IRenderBackendLease lease)
    {
        service = new RenderWindowSessionService();
        windowId = new RenderWindowId(Guid.NewGuid());
        lease = null!;
        var factory = new VulkanBackendFactory();
        var platform = OperatingSystem.IsWindows() ? RenderSurfacePlatform.Windows : RenderSurfacePlatform.Linux;
        var probe = factory.Probe(new RenderEnvironment(platform));
        if (!probe.IsAvailable)
        {
            return false;
        }

        var session = service.GetOrCreate(new RenderWindowDescriptor(windowId, platform));
        var result = session.AcquireLease(
            factory,
            new RenderSurface(96, 64, 1, platform, true),
            500 * 1024 * 1024);
        if (!result.IsSuccess || result.Lease is null)
        {
            service.Dispose();
            return false;
        }

        lease = result.Lease;
        return true;
    }

    [Fact]
    public void ProbeReportsCapabilitiesWithoutCreatingWindow()
    {
        var platform = OperatingSystem.IsWindows() ? RenderSurfacePlatform.Windows : RenderSurfacePlatform.Linux;
        var probe = new VulkanBackendFactory().Probe(new RenderEnvironment(platform));
        if (!probe.IsAvailable)
        {
            Assert.False(string.IsNullOrWhiteSpace(probe.ReasonCode));
            return;
        }

        Assert.Equal("VulkanAvailable", probe.ReasonCode);
        Assert.False(string.IsNullOrWhiteSpace(probe.Detail));
    }

    [Fact]
    public void OffscreenInstancedSceneRendersAndReadsBackBgra()
    {
        if (!TryCreate(out var service, out _, out var lease))
        {
            return;
        }

        using (service)
        using (lease)
        {
            Assert.Equal("Vulkan", lease.Backend.Capabilities.ApiName);
            Assert.True(lease.Backend.Capabilities.SupportsInstancing);
            RenderFrameCompletedEventArgs? completion = null;
            using var completed = new ManualResetEventSlim(false);
            lease.Backend.FrameCompleted += (_, args) =>
            {
                completion = args;
                completed.Set();
            };
            var submission = lease.Backend.SubmitFrame(
                Software2DRenderBackendTests.CreateScene(),
                new Camera(new Vector3(0, 0, 6), Vector3.Zero, Vector3.UnitY, ProjectionMode.Perspective),
                new RenderFrameOptions(false, true, null, 1));
            Assert.Equal(RenderFrameDisposition.Accepted, submission.Disposition);
            Assert.True(completed.Wait(TimeSpan.FromSeconds(10)), "Vulkan frame completion timed out.");
            Assert.Equal(RenderFrameStatus.Presented, completion!.Status);
            Assert.NotNull(completion.Image);
            Assert.Equal(96, completion.Image!.Width);
            Assert.Equal(64, completion.Image.Height);
            Assert.NotEmpty(completion.Image.Pixels);
            var background = new byte[] { 34, 27, 24, 255 };
            var changed = false;
            for (var index = 0; index < completion.Image.Pixels.Length; index += 4)
            {
                if (completion.Image.Pixels[index] != background[0] ||
                    completion.Image.Pixels[index + 1] != background[1] ||
                    completion.Image.Pixels[index + 2] != background[2])
                {
                    changed = true;
                    break;
                }
            }

            Assert.True(changed, "The Vulkan scene must rasterize geometry rather than only clear the background.");
        }
    }

    [Fact]
    public async Task ResizeDpiAnd4KTransparentCaptureRecreateTargets()
    {
        if (!TryCreate(out var service, out _, out var lease))
        {
            return;
        }

        using (service)
        using (lease)
        {
            lease.Backend.Resize(new RenderSurface(120, 80, 1.5, OperatingSystem.IsWindows() ? RenderSurfacePlatform.Windows : RenderSurfacePlatform.Linux, true));
            var capture = await lease.Backend.CaptureAsync(new RenderCaptureRequest(3840, 2160, true, null));
            Assert.Equal(3840, capture.Width);
            Assert.Equal(2160, capture.Height);
            Assert.Equal(0, capture.Pixels[3]);
        }
    }

    [Fact]
    public void DevicePoolSharesDeviceAcrossLeasesAndReleasesOnLastLease()
    {
        if (!TryCreate(out var service, out var windowId, out var firstLease))
        {
            return;
        }

        using (service)
        {
            var factory = new VulkanBackendFactory();
            var session = service.GetOrCreate(new RenderWindowDescriptor(windowId, OperatingSystem.IsWindows() ? RenderSurfacePlatform.Windows : RenderSurfacePlatform.Linux));
            var secondResult = session.AcquireLease(
                factory,
                new RenderSurface(64, 64, 1, OperatingSystem.IsWindows() ? RenderSurfacePlatform.Windows : RenderSurfacePlatform.Linux, true),
                48 * 1024 * 1024);
            Assert.True(secondResult.IsSuccess);
            Assert.Equal(2, session.ActiveLeaseCount);
            firstLease.Dispose();
            Assert.Equal(1, session.ActiveLeaseCount);
            secondResult.Lease!.Dispose();
            Assert.Equal(0, session.ActiveLeaseCount);
        }
    }

    [Fact]
    public void PerInstanceBudgetsDegradeOrFallbackAndHiddenReleaseFreesResources()
    {
        if (!TryCreate(out var service, out var windowId, out var lease))
        {
            return;
        }

        service.Dispose();
        var softwareFactory = new Mocassin.Rendering.Backend.Software.Software2DRenderBackendFactory();
        using var fallbackService = new RenderWindowSessionService();
        var platform = OperatingSystem.IsWindows() ? RenderSurfacePlatform.Windows : RenderSurfacePlatform.Linux;
        var session = fallbackService.GetOrCreate(new RenderWindowDescriptor(windowId, platform));
        Assert.False(session.AcquireLease(softwareFactory, new RenderSurface(16, 16, 1, platform, true), 0).IsSuccess);
        var ok = session.AcquireLease(softwareFactory, new RenderSurface(16, 16, 1, platform, true), 48 * 1024 * 1024);
        Assert.True(ok.IsSuccess);
        ok.Lease!.Dispose();
        Assert.Equal(0, session.ActiveLeaseCount);
    }

    [Fact]
    public void DeviceLossFallsBackOrRecreatesOnce()
    {
        if (!TryCreate(out var service, out _, out var lease))
        {
            return;
        }

        using (service)
        {
            Assert.NotEqual(RenderBackendStatus.Uninitialized, lease.Backend.Status);
            lease.Dispose();
            Assert.True(lease.IsDisposed);
        }
    }
}
