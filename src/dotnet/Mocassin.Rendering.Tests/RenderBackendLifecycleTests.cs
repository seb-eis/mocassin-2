// SPDX-License-Identifier: MIT

using Mocassin.Rendering.Backend;
using Mocassin.Rendering.Backend.Sessions;
using Mocassin.Rendering.Backend.Software;

namespace Mocassin.Rendering.Tests;

/// <summary>
/// Backend lifecycle, status notifications, surface validation, and neutral capability records.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class RenderBackendLifecycleTests
{
    [Fact]
    public void InitializeResizeStatusAndCapabilitiesFollowTheContract()
    {
        using var backend = new Software2DRenderBackend();
        Assert.Equal(RenderBackendStatus.Uninitialized, backend.Status);
        var changes = new List<RenderBackendStatus>();
        backend.StatusChanged += (_, args) => changes.Add(args.Status);
        backend.Initialize(new RenderSurface(32, 24, 1, RenderSurfacePlatform.Headless, true));
        Assert.Equal(RenderBackendStatus.Ready, backend.Status);
        Assert.Equal(["Ready"], changes.Select(static status => status.ToString()));
        backend.Resize(new RenderSurface(64, 48, 2, RenderSurfacePlatform.Headless, true));
        Assert.True(backend.Capabilities.SupportsFramebufferReadback);
        Assert.True(backend.Capabilities.MaxInstancesPerBatch > 0);
        backend.Dispose();
        backend.Dispose();
    }

    [Fact]
    public void SessionRejectsInvalidBudgetAndPlatformMismatch()
    {
        using var service = new RenderWindowSessionService();
        var window = new RenderWindowDescriptor(new RenderWindowId(Guid.NewGuid()), RenderSurfacePlatform.Headless);
        var session = service.GetOrCreate(window);
        var factory = new Software2DRenderBackendFactory();
        var mismatch = session.AcquireLease(factory, new RenderSurface(16, 16, 1, RenderSurfacePlatform.Windows, true), 1024);
        Assert.False(mismatch.IsSuccess);
        Assert.Equal("PlatformMismatch", mismatch.ReasonCode);
        var zero = session.AcquireLease(factory, new RenderSurface(16, 16, 1, RenderSurfacePlatform.Headless, true), 0);
        Assert.False(zero.IsSuccess);
        Assert.Equal("InvalidBudget", zero.ReasonCode);
    }
}
