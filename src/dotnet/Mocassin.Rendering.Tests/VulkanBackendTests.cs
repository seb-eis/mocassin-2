// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Numerics;
using Mocassin.Rendering.Tests.TestSupport;
using Mocassin.Rendering.Backend;
using Mocassin.Rendering.Backend.Frames;
using Mocassin.Rendering.Backend.Sessions;
using Mocassin.Rendering.Backend.Software;
using Mocassin.Rendering.Backend.Vulkan;
using Mocassin.Rendering.Cameras;
using Mocassin.Rendering.Scenes;
using Silk.NET.Vulkan;
using RenderScene = Mocassin.Rendering.Scenes.Scene;

namespace Mocassin.Rendering.Tests;

/// <summary>
/// Offscreen Vulkan backend tests. When Vulkan is unavailable the tests are explicitly skipped with the
/// probe reason (never silently green) via <see cref="VulkanFactAttribute"/>.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class VulkanBackendTests
{
    private static readonly RenderSurfacePlatform platform =
        OperatingSystem.IsWindows() ? RenderSurfacePlatform.Windows : RenderSurfacePlatform.Linux;

    private static (RenderWindowSessionService Service, RenderWindowId WindowId, IRenderBackendLease Lease) CreateLease(
        int budgetBytes = 500 * 1024 * 1024,
        RenderSurface? surface = null)
    {
        var service = new RenderWindowSessionService();
        var windowId = new RenderWindowId(Guid.NewGuid());
        var session = service.GetOrCreate(new RenderWindowDescriptor(windowId, platform));
        var result = session.AcquireLease(
            new VulkanBackendFactory(),
            surface ?? new RenderSurface(96, 64, 1, platform, true),
            budgetBytes);
        Assert.True(result.IsSuccess, $"Vulkan probe reported available but lease acquisition failed: {result.ReasonCode} {result.Message}");
        Assert.NotNull(result.Lease);
        return (service, windowId, result.Lease!);
    }

    private static RenderFrameCompletedEventArgs SubmitAndWait(
        IRenderBackend backend,
        RenderScene scene,
        Camera camera,
        int surfaceWidth = 96,
        int surfaceHeight = 64)
    {
        RenderFrameCompletedEventArgs? completion = null;
        using var completed = new ManualResetEventSlim(false);
        void Handler(object? sender, RenderFrameCompletedEventArgs args)
        {
            completion = args;
            completed.Set();
        }

        backend.FrameCompleted += Handler;
        try
        {
            var submission = backend.SubmitFrame(scene, camera, new RenderFrameOptions(false, true, null, 1));
            Assert.Equal(RenderFrameDisposition.Accepted, submission.Disposition);
            Assert.True(completed.Wait(TimeSpan.FromSeconds(20)), "Vulkan frame completion timed out.");
            Assert.NotNull(completion);
            Assert.Equal(submission.Sequence, completion!.Sequence);
            return completion;
        }
        finally
        {
            backend.FrameCompleted -= Handler;
        }
    }

    [VulkanFact]
    public void ProbeReportsCapabilitiesWithoutCreatingWindow()
    {
        var probe = new VulkanBackendFactory().Probe(new RenderEnvironment(platform));
        Assert.True(probe.IsAvailable, $"{probe.ReasonCode}: {probe.Detail}");
        Assert.Equal("VulkanAvailable", probe.ReasonCode);
        Assert.False(string.IsNullOrWhiteSpace(probe.Detail));
        Assert.NotEqual("VulkanUnsupportedPlatform", probe.ReasonCode);
        var mac = new VulkanBackendFactory().Probe(new RenderEnvironment(RenderSurfacePlatform.MacOS));
        Assert.False(mac.IsAvailable);
        Assert.Equal("VulkanUnsupportedPlatform", mac.ReasonCode);
    }

    [VulkanFact]
    public void OffscreenInstancedSceneRendersAndReadsBackBgra()
    {
        var (service, _, lease) = CreateLease();
        using (service)
        using (lease)
        {
            Assert.Equal("Vulkan", lease.Backend.Capabilities.ApiName);
            Assert.True(lease.Backend.Capabilities.SupportsInstancing);
            Assert.True(lease.Backend.Capabilities.SupportsFramebufferReadback);
            Assert.False(lease.Backend.Capabilities.SupportsMsaa);
            Assert.False(lease.Backend.Capabilities.SupportsFxaa);
            Assert.False(lease.Backend.Capabilities.SupportsSsao);
            var completion = SubmitAndWait(
                lease.Backend,
                Software2DRenderBackendTests.CreateScene(),
                new Camera(new Vector3(0, 0, 6), Vector3.Zero, Vector3.UnitY, ProjectionMode.Perspective));
            Assert.True(completion.Status == RenderFrameStatus.Presented, completion.Message);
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

    [VulkanFact]
    public void InstancedSceneUsesOneDrawCallAndCachesStaticMeshAndSceneBuffers()
    {
        var (service, _, lease) = CreateLease();
        using (service)
        using (lease)
        {
            var mesh = MeshFactory.Create(MeshKind.UnitSphere, 2);
            var instances = Enumerable.Range(0, 500)
                .Select(index => new InstanceTransform(
                    new Vector3((index % 20) - 9.5f, ((index / 20) % 10) - 4.5f, -((index / 200) * 2f)),
                    Quaternion.Identity,
                    new Vector3(0.2f),
                    new RenderColor(120, 140, 200)))
                .ToImmutableArray();
            var node = new SceneNode
            {
                NodeId = "sphere-batch",
                Kind = SceneNodeKind.Atom,
                Mesh = mesh,
                Material = new Material(new RenderColor(180, 120, 80)),
                Instances = new InstanceBuffer(mesh.Key, instances),
                Bounds = new Bounds3(-Vector3.One, Vector3.One),
            };
            var scene = new RenderScene
            {
                Nodes = [node],
                Box = new RenderBox(new Vector3(-12), new Vector3(12), true, Matrix4x4.Identity),
                Lighting = Lighting.Default,
                EstimatedGpuBytes = 5_000_000,
            };
            var camera = new Camera(new Vector3(0, 2, 18), Vector3.Zero, Vector3.UnitY, ProjectionMode.Perspective);

            var first = SubmitAndWait(lease.Backend, scene, camera);
            Assert.True(first.Status == RenderFrameStatus.Presented, first.Message);
            Assert.Equal(1, lease.Backend.Statistics.DrawCalls);
            Assert.Equal(500, lease.Backend.Statistics.InstancesDrawn);
            var firstUpload = lease.Backend.Statistics.UploadedBytes;
            Assert.True(firstUpload > 500 * 64, "First frame should upload the static mesh and instance buffers.");

            var second = SubmitAndWait(lease.Backend, scene, camera);
            Assert.Equal(RenderFrameStatus.Presented, second.Status);
            Assert.Equal(1, lease.Backend.Statistics.DrawCalls);
            Assert.Equal(500, lease.Backend.Statistics.InstancesDrawn);
            Assert.Equal(192, lease.Backend.Statistics.UploadedBytes);

            // A new scene with the same mesh key reuses cached vertex/index buffers and uploads only scene buffers.
            var secondNode = new SceneNode
            {
                NodeId = "sphere-batch-2",
                Kind = SceneNodeKind.Atom,
                Mesh = mesh,
                Material = new Material(new RenderColor(180, 120, 80)),
                Instances = new InstanceBuffer(mesh.Key, instances.Take(100).ToImmutableArray()),
                Bounds = new Bounds3(-Vector3.One, Vector3.One),
            };
            var secondScene = new RenderScene
            {
                Nodes = [secondNode],
                Box = scene.Box,
                Lighting = scene.Lighting,
                EstimatedGpuBytes = 2_000_000,
            };
            var third = SubmitAndWait(lease.Backend, secondScene, camera);
            Assert.Equal(RenderFrameStatus.Presented, third.Status);
            Assert.Equal(1, lease.Backend.Statistics.DrawCalls);
            Assert.Equal(100, lease.Backend.Statistics.InstancesDrawn);
            Assert.True(lease.Backend.Statistics.UploadedBytes < firstUpload / 4);
        }
    }

    [VulkanFact]
    public async Task ResizeDpiAnd4KTransparentCaptureRecreateTargets()
    {
        var (service, _, lease) = CreateLease();
        using (service)
        using (lease)
        {
            lease.Backend.Resize(new RenderSurface(120, 80, 1.5, platform, true));
            var capture = await lease.Backend.CaptureAsync(new RenderCaptureRequest(3840, 2160, true, null));
            Assert.Equal(3840, capture.Width);
            Assert.Equal(2160, capture.Height);
            Assert.Equal(0, capture.Pixels[3]);
        }
    }

    [VulkanFact]
    public void DevicePoolSharesDeviceAcrossLeasesAndReleasesOnLastLease()
    {
        var (service, windowId, firstLease) = CreateLease();
        using (service)
        {
            var session = service.GetOrCreate(new RenderWindowDescriptor(windowId, platform));
            var secondResult = session.AcquireLease(
                new VulkanBackendFactory(),
                new RenderSurface(64, 64, 1, platform, true),
                48 * 1024 * 1024);
            Assert.True(secondResult.IsSuccess);
            var firstBackend = Assert.IsType<VulkanRenderBackend>(firstLease.Backend);
            var secondBackend = Assert.IsType<VulkanRenderBackend>(secondResult.Lease!.Backend);
            Assert.Same(firstBackend.PoolForTests, secondBackend.PoolForTests);
            Assert.Equal(2, session.ActiveLeaseCount);
            var sharedPool = firstBackend.PoolForTests;
            var firstLeaseId = firstLease.LeaseId;
            firstLease.Dispose();
            Assert.Equal(1, session.ActiveLeaseCount);
            Assert.False(sharedPool.IsDisposed);
            Assert.Equal(1, sharedPool.LeaseCount);
            secondResult.Lease.Dispose();
            Assert.Equal(0, session.ActiveLeaseCount);
            Assert.True(sharedPool.IsDisposed);
            Assert.NotEqual(firstLeaseId, secondResult.Lease.LeaseId);
        }
    }

    [VulkanFact]
    public void PerInstanceBudgetsDegradeOrFallbackAndHiddenReleaseFreesResources()
    {
        var highMesh = MeshFactory.Create(MeshKind.UnitSphere, 4);
        var camera = new Camera(new Vector3(0, 0, 6), Vector3.Zero, Vector3.UnitY, ProjectionMode.Perspective);
        RenderScene BudgetScene(Mesh sphere) => new()
        {
            Nodes =
            [
                new SceneNode
                {
                    NodeId = "budget-sphere",
                    Kind = SceneNodeKind.Atom,
                    Mesh = sphere,
                    Material = new Material(new RenderColor(180, 120, 80)),
                    Bounds = new Bounds3(-Vector3.One, Vector3.One),
                },
            ],
            Box = new RenderBox(new Vector3(-1), new Vector3(1), true, Matrix4x4.Identity),
            Lighting = Lighting.Default,
        };

        // A budget below the level-4 mesh estimate degrades to LOD 0 and still presents.
        var (degradeService, _, degradeLease) = CreateLease(8000);
        using (degradeService)
        using (degradeLease)
        {
            var completion = SubmitAndWait(degradeLease.Backend, BudgetScene(highMesh), camera);
            Assert.True(completion.Status == RenderFrameStatus.Presented, completion.Message);
            Assert.True(degradeLease.Backend.Statistics.UploadedBytes <= 8000);
        }

        // A budget below even the degraded scene fails the frame with an explicit budget reason.
        var (tinyService, _, tinyLease) = CreateLease(256);
        using (tinyService)
        using (tinyLease)
        {
            RenderBackendStatusChangedEventArgs? failure = null;
            tinyLease.Backend.StatusChanged += (_, args) =>
            {
                if (args.Status is RenderBackendStatus.Failed or RenderBackendStatus.Lost)
                {
                    failure = args;
                }
            };
            var completion = SubmitAndWait(tinyLease.Backend, BudgetScene(highMesh), camera);
            Assert.Equal(RenderFrameStatus.Failed, completion.Status);
            Assert.Contains("budget", completion.Message ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            Assert.NotNull(failure);
            Assert.Equal("VulkanBudgetExceeded", failure!.ReasonCode);
            Assert.Contains("budget", failure.Message ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        }

        // Hidden surfaces drop frames and release per-instance renderer resources; disposal releases the pool.
        var (hiddenService, _, hiddenLease) = CreateLease();
        using (hiddenService)
        {
            var backend = Assert.IsType<VulkanRenderBackend>(hiddenLease.Backend);
            var presented = SubmitAndWait(backend, BudgetScene(highMesh), camera);
            Assert.Equal(RenderFrameStatus.Presented, presented.Status);
            Assert.True(backend.HasRendererForTests);
            backend.Resize(new RenderSurface(96, 64, 1, platform, false));
            var hidden = backend.SubmitFrame(BudgetScene(highMesh), camera, new RenderFrameOptions(false, true, null, 1));
            Assert.Equal(RenderFrameDisposition.DroppedHidden, hidden.Disposition);
            var deadline = Environment.TickCount64 + 5000;
            while (backend.HasRendererForTests && Environment.TickCount64 < deadline)
            {
                Thread.Sleep(10);
            }

            Assert.False(backend.HasRendererForTests);
            var pool = backend.PoolForTests;
            hiddenLease.Dispose();
            Assert.True(pool.IsDisposed);
        }
    }

    [VulkanFact]
    public async Task RendererCreationFailureCompletesFrameAndCaptureWithoutHang()
    {
        var (service, _, lease) = CreateLease();
        using (service)
        using (lease)
        {
            var backend = Assert.IsType<VulkanRenderBackend>(lease.Backend);
            var scene = Software2DRenderBackendTests.CreateScene();
            var camera = new Camera(new Vector3(0, 0, 6), Vector3.Zero, Vector3.UnitY, ProjectionMode.Perspective);
            backend.Resize(new RenderSurface(96, 64, 1, platform, false));
            var releaseDeadline = Environment.TickCount64 + 5000;
            while (backend.HasRendererForTests && Environment.TickCount64 < releaseDeadline)
            {
                Thread.Sleep(10);
            }

            Assert.False(backend.HasRendererForTests);
            backend.RendererFactoryForTests = _ => throw new InvalidOperationException("Simulated renderer creation failure.");
            backend.Resize(new RenderSurface(96, 64, 1, platform, true));

            RenderFrameCompletedEventArgs? failed = null;
            using var frameSignal = new ManualResetEventSlim(false);
            void OnCompleted(object? sender, RenderFrameCompletedEventArgs args)
            {
                failed = args;
                frameSignal.Set();
            }

            backend.FrameCompleted += OnCompleted;
            try
            {
                var submission = backend.SubmitFrame(scene, camera, new RenderFrameOptions(false, true, null, 1));
                Assert.Equal(RenderFrameDisposition.Accepted, submission.Disposition);
                Assert.True(frameSignal.Wait(TimeSpan.FromSeconds(10)), "Renderer creation failure hung the frame completion.");
            }
            finally
            {
                backend.FrameCompleted -= OnCompleted;
            }

            Assert.NotNull(failed);
            Assert.Equal(RenderFrameStatus.Failed, failed!.Status);
            Assert.Contains("Simulated renderer creation failure", failed.Message ?? string.Empty, StringComparison.Ordinal);

            // The scheduler and backend continue after the failed frame once rendering can be recreated.
            backend.RendererFactoryForTests = null;
            var recovered = SubmitAndWait(backend, scene, camera);
            Assert.Equal(RenderFrameStatus.Presented, recovered.Status);

            // Capture uses a separate renderer-creation path and must also complete with the failure.
            backend.Resize(new RenderSurface(96, 64, 1, platform, false));
            releaseDeadline = Environment.TickCount64 + 5000;
            while (backend.HasRendererForTests && Environment.TickCount64 < releaseDeadline)
            {
                Thread.Sleep(10);
            }

            Assert.False(backend.HasRendererForTests);
            backend.RendererFactoryForTests = _ => throw new InvalidOperationException("Simulated capture renderer creation failure.");
            var capture = backend.CaptureAsync(new RenderCaptureRequest(32, 32, false, null));
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await capture.WaitAsync(TimeSpan.FromSeconds(10)));
            Assert.Contains("Simulated capture renderer creation failure", exception.Message, StringComparison.Ordinal);
            backend.RendererFactoryForTests = null;
        }
    }

    [VulkanFact]
    public void DeviceLossRecreatesPoolOnceThenSignalsFallback()
    {
        var (service, windowId, firstLease) = CreateLease();
        using (service)
        using (firstLease)
        {
            var session = service.GetOrCreate(new RenderWindowDescriptor(windowId, platform));
            var secondResult = session.AcquireLease(
                new VulkanBackendFactory(),
                new RenderSurface(64, 64, 1, platform, true),
                48 * 1024 * 1024);
            Assert.True(secondResult.IsSuccess);
            var secondLease = secondResult.Lease!;
            using (secondLease)
            {
                var first = Assert.IsType<VulkanRenderBackend>(firstLease.Backend);
                var second = Assert.IsType<VulkanRenderBackend>(secondLease.Backend);
                var oldPool = first.PoolForTests;
                Assert.Same(oldPool, second.PoolForTests);
                var statuses = new List<RenderBackendStatus>();
                first.StatusChanged += (_, args) => statuses.Add(args.Status);

                oldPool.RunOnRenderThread(() => first.SimulateDeviceLossForTests("Simulated first device loss."));

                var disposedDeadline = Environment.TickCount64 + 5000;
                while (!oldPool.IsDisposed && Environment.TickCount64 < disposedDeadline)
                {
                    Thread.Sleep(10);
                }

                Assert.True(oldPool.IsDisposed);
                var newPool = first.PoolForTests;
                Assert.Same(newPool, second.PoolForTests);
                Assert.NotSame(oldPool, newPool);
                Assert.False(newPool.IsDisposed);
                Assert.Contains(RenderBackendStatus.Ready, statuses);
                Assert.True(first.HasRendererForTests);
                Assert.True(second.HasRendererForTests);
                var presented = SubmitAndWait(
                    firstLease.Backend,
                    Software2DRenderBackendTests.CreateScene(),
                    new Camera(new Vector3(0, 0, 6), Vector3.Zero, Vector3.UnitY, ProjectionMode.Perspective));
                Assert.Equal(RenderFrameStatus.Presented, presented.Status);

                RenderBackendStatusChangedEventArgs? fallback = null;
                first.StatusChanged += (_, args) =>
                {
                    if (args.Status == RenderBackendStatus.Lost)
                    {
                        fallback = args;
                    }
                };
                first.SimulateDeviceLossForTests("Simulated second device loss.");
                Assert.NotNull(fallback);
                Assert.True(fallback!.IsFallback);
                Assert.Same(newPool, first.PoolForTests);
                Assert.False(newPool.IsDisposed);
            }

            // After releasing the failed leases, a software fallback lease is acquirable in the same session.
            firstLease.Dispose();
            var software = new Software2DRenderBackendFactory();
            var fallbackLease = session.AcquireLease(software, new RenderSurface(32, 32, 1, platform, true), 48 * 1024 * 1024);
            Assert.True(fallbackLease.IsSuccess);
            Assert.Equal("Software2D", fallbackLease.Lease!.Backend.Capabilities.ApiName);
            fallbackLease.Lease.Dispose();
        }
    }

    [VulkanFact]
    public async Task LightingMaterialWireframeOpacityAndStyleOverridesAffectRenderedPixels()
    {
        var (service, _, lease) = CreateLease();
        using (service)
        using (lease)
        {
            var mesh = MeshFactory.Create(MeshKind.UnitSphere, 2);
            SceneNode Node(Material material) => new()
            {
                NodeId = "material-sphere",
                Kind = SceneNodeKind.Atom,
                Mesh = mesh,
                Transform = Transform.FromTranslationRotationScale(Vector3.Zero, Quaternion.Identity, new Vector3(1.4f)),
                Material = material,
                Instances = new InstanceBuffer(
                    mesh.Key,
                    [new InstanceTransform(Vector3.Zero, Quaternion.Identity, new Vector3(1.4f), material.Color)]),
                Category = "Atom",
                Bounds = new Bounds3(-Vector3.One, Vector3.One),
            };
            RenderScene SceneWith(SceneNode node, Lighting? lighting = null) => new()
            {
                Nodes = [node],
                Box = new RenderBox(new Vector3(-3), new Vector3(3), true, Matrix4x4.Identity),
                Lighting = lighting ?? Lighting.Default,
            };
            var camera = new Camera(new Vector3(0, 0, 5), Vector3.Zero, Vector3.UnitY, ProjectionMode.Perspective);
            async Task<byte[]> Render(RenderScene scene)
            {
                lease.Backend.SubmitFrame(scene, camera, new RenderFrameOptions(false, true, new RenderColor(24, 27, 34), 1));
                var image = await lease.Backend.CaptureAsync(new RenderCaptureRequest(96, 64, false, new RenderColor(24, 27, 34)));
                return image.Pixels.ToArray();
            }

            var baselineMaterial = new Material(new RenderColor(190, 120, 70), Roughness: 0.2f, Metallic: 0f, Opacity: 1f);
            var baselineNode = Node(baselineMaterial);
            var baselineScene = SceneWith(baselineNode);
            var baseline = await Render(baselineScene);

            var differentLighting = await Render(SceneWith(
                baselineNode,
                new Lighting(
                    [new DirectionalLight(Vector3.Normalize(new Vector3(1, 1, 1)), new RenderColor(255, 240, 220), 1.7f)],
                    [],
                    new RenderColor(80, 60, 40))));
            Assert.False(baseline.SequenceEqual(differentLighting), "Lighting did not affect Vulkan pixels.");

            var rough = await Render(SceneWith(Node(baselineMaterial with { Roughness = 0.02f })));
            var matte = await Render(SceneWith(Node(baselineMaterial with { Roughness = 0.98f })));
            Assert.False(rough.SequenceEqual(matte), "Roughness did not affect Vulkan pixels.");

            var dielectric = await Render(SceneWith(Node(baselineMaterial with { Metallic = 0f })));
            var metal = await Render(SceneWith(Node(baselineMaterial with { Metallic = 1f })));
            Assert.False(dielectric.SequenceEqual(metal), "Metallic did not affect Vulkan pixels.");

            var wireframe = await Render(SceneWith(Node(baselineMaterial with { Wireframe = true })));
            Assert.False(baseline.SequenceEqual(wireframe), "Wireframe did not affect Vulkan pixels.");

            var translucent = await Render(SceneWith(Node(baselineMaterial with { Opacity = 0.3f })));
            Assert.False(baseline.SequenceEqual(translucent), "Opacity did not affect Vulkan pixels.");

            var blueOverride = new Scene
            {
                Nodes = [Node(baselineMaterial)],
                Box = baselineScene.Box,
                Lighting = baselineScene.Lighting,
            }.WithStyleOverrides(new Mocassin.Rendering.Scenes.ViewerStyleOverrides(
                new Dictionary<string, Mocassin.Rendering.Scenes.ViewerObjectStyle>
                {
                    ["Atom"] = new(Color: new RenderColor(20, 40, 230)),
                },
                new Dictionary<Guid, Mocassin.Rendering.Scenes.ViewerObjectStyle>()));
            var overridden = await Render(blueOverride);
            Assert.False(baseline.SequenceEqual(overridden), "Style color override did not affect Vulkan instance pixels.");
            long red = 0;
            long blue = 0;
            for (var index = 0; index + 3 < overridden.Length; index += 4)
            {
                blue += overridden[index];
                red += overridden[index + 2];
            }

            Assert.True(blue > red, $"Blue override was not visible (red={red}, blue={blue}).");
        }
    }

    [VulkanFact]
    public async Task CancelledCaptureAndConcurrentLeaseDisposeCompleteWithoutHang()
    {
        var (service, _, lease) = CreateLease();
        using (service)
        {
            var backend = lease.Backend;
            using (var cancelled = new CancellationTokenSource())
            {
                cancelled.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                    backend.CaptureAsync(new RenderCaptureRequest(32, 32, false, null), cancelled.Token));
            }

            var completion = SubmitAndWait(
                backend,
                Software2DRenderBackendTests.CreateScene(),
                new Camera(new Vector3(0, 0, 6), Vector3.Zero, Vector3.UnitY, ProjectionMode.Perspective));
            Assert.Equal(RenderFrameStatus.Presented, completion.Status);

            var capture = backend.CaptureAsync(new RenderCaptureRequest(64, 64, false, null));
            var disposal = Task.Run(lease.Dispose);
            try
            {
                await capture.WaitAsync(TimeSpan.FromSeconds(10));
            }
            catch (Exception exception) when (exception is ObjectDisposedException or InvalidOperationException or OperationCanceledException)
            {
                // Disposal races are reported instead of hanging.
            }

            await disposal.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(lease.IsDisposed);
        }
    }

    [VulkanFact]
    public void PoolLeaseCountsAreSynchronizedAndDisposedPoolRejectsRenderThreadWork()
    {
        var pool = VulkanDevicePool.Create();
        try
        {
            Parallel.For(0, 256, _ =>
            {
                pool.AcquireLease();
                pool.ReleaseLease();
            });
            Assert.Equal(0, pool.LeaseCount);
            Assert.False(pool.IsDisposed);
        }
        finally
        {
            pool.Dispose();
        }

        Assert.True(pool.IsDisposed);
        Assert.Throws<ObjectDisposedException>(() => pool.RunOnRenderThread(() => { }));
    }

    [Fact]
    public void RgbaToBgraConversionSwapsRedAndBlueChannels()
    {
        var pixels = new byte[]
        {
            10, 20, 30, 40,
            255, 0, 128, 255,
            1, 2, 3, 4,
        };
        VulkanOffscreenRenderer.ConvertRgbaToBgra(pixels);
        Assert.Equal(
            new byte[]
            {
                30, 20, 10, 40,
                128, 0, 255, 255,
                3, 2, 1, 4,
            },
            pixels);
    }

    [Fact]
    public void DeviceSelectionScorePrefersHardwareAdaptersOverSoftwareCpu()
    {
        var discrete = default(PhysicalDeviceProperties);
        discrete.DeviceType = PhysicalDeviceType.DiscreteGpu;
        var integrated = default(PhysicalDeviceProperties);
        integrated.DeviceType = PhysicalDeviceType.IntegratedGpu;
        var virtualGpu = default(PhysicalDeviceProperties);
        virtualGpu.DeviceType = PhysicalDeviceType.VirtualGpu;
        var cpu = default(PhysicalDeviceProperties);
        cpu.DeviceType = PhysicalDeviceType.Cpu;
        Assert.True(VulkanDeviceSelection.ComputeScore(discrete) > VulkanDeviceSelection.ComputeScore(integrated));
        Assert.True(VulkanDeviceSelection.ComputeScore(integrated) > VulkanDeviceSelection.ComputeScore(virtualGpu));
        Assert.True(VulkanDeviceSelection.ComputeScore(virtualGpu) > VulkanDeviceSelection.ComputeScore(cpu));
        Assert.True(VulkanDeviceSelection.ComputeScore(cpu) > 0);
    }

    [VulkanFact]
    public void CapabilitiesExposeSelectedAdapterIdentityAndPoolDescriptor()
    {
        var (service, _, lease) = CreateLease();
        using (service)
        using (lease)
        {
            var backend = Assert.IsType<VulkanRenderBackend>(lease.Backend);
            var capabilities = backend.Capabilities;
            Assert.Equal("Vulkan", capabilities.ApiName);
            Assert.False(string.IsNullOrWhiteSpace(capabilities.Renderer));
            Assert.False(string.IsNullOrWhiteSpace(capabilities.Vendor));
            Assert.False(string.IsNullOrWhiteSpace(capabilities.Version));
            Assert.False(string.IsNullOrWhiteSpace(capabilities.DeviceType));
            Assert.True(capabilities.DeviceType is "DiscreteGpu" or "IntegratedGpu" or "VirtualGpu" or "Cpu" or "Other");
            var descriptor = backend.DevicePoolDescriptor;
            Assert.Equal(capabilities.Renderer, descriptor.DeviceName);
            Assert.Equal(capabilities.Vendor, descriptor.Vendor);
            Assert.Equal(capabilities.Version, descriptor.Version);
            Assert.Equal(capabilities.DeviceId, descriptor.DeviceId);
            Assert.Equal(capabilities.DeviceType, descriptor.DeviceType.ToString());
        }
    }

    [VulkanFact]
    public void AdjacentCompatibleBatchesMergeIntoOneInstancedDraw()
    {
        var mesh = MeshFactory.Create(MeshKind.LineSegment);
        var material = new Material(new RenderColor(170, 180, 196), Opacity: 0.85f, Preset: MaterialPreset.Wireframe);
        var nodes = new List<SceneNode>();
        for (var index = 0; index < 12; index++)
        {
            var start = new Vector3(index % 3, (index / 3) % 2, index / 6) * 4f;
            var end = start + new Vector3(1, 1, 1);
            nodes.Add(SegmentNode($"edge:{index}", start, end, mesh, material));
        }

        nodes.Add(SegmentNode("edge:different", Vector3.Zero, Vector3.One, mesh, new Material(new RenderColor(240, 80, 60))));
        var scene = new RenderScene
        {
            Nodes = [.. nodes],
            Box = new RenderBox(Vector3.Zero, Vector3.One, true, Matrix4x4.Identity),
            Lighting = Lighting.Default,
        };
        var camera = new Camera(new Vector3(8, 6, 8), new Vector3(3, 2, 1), Vector3.UnitY, ProjectionMode.Perspective);
        var (service, _, lease) = CreateLease();
        using (service)
        using (lease)
        {
            var first = SubmitAndWait(lease.Backend, scene, camera, 640, 480);
            Assert.Equal(RenderFrameStatus.Presented, first.Status);
            Assert.Equal(2, lease.Backend.Statistics.DrawCalls);
            Assert.Equal(13, lease.Backend.Statistics.InstancesDrawn);
            var second = SubmitAndWait(lease.Backend, scene, camera, 640, 480);
            Assert.Equal(RenderFrameStatus.Presented, second.Status);
            Assert.Equal(2, lease.Backend.Statistics.DrawCalls);
            Assert.Equal(13, lease.Backend.Statistics.InstancesDrawn);
            Assert.Equal(192, lease.Backend.Statistics.UploadedBytes);
        }
    }

    [VulkanFact]
    public void LiveFrameReusesStagingAndAllocatesOnlyOneFrameBuffer()
    {
        using var pool = VulkanDevicePool.Create();
        using var renderer = new VulkanOffscreenRenderer(pool);
        var scene = Software2DRenderBackendTests.CreateScene();
        var camera = new Camera(new Vector3(0, 0, 6), Vector3.Zero, Vector3.UnitY, ProjectionMode.Perspective);
        var surface = new RenderSurface(320, 240, 1, platform, true);
        var options = new RenderFrameOptions(false, true, new RenderColor(24, 27, 34), 1);
        var first = renderer.Render(scene, camera, options, surface);
        var firstPixel = first.Image.Pixels[0];
        var firstStatistics = first.Statistics;
        Assert.Equal(320, firstStatistics.FrameWidth);
        Assert.Equal(240, firstStatistics.FrameHeight);
        Assert.True(firstStatistics.LastFrameMilliseconds >= 0);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var second = renderer.Render(scene, camera, options with { Background = new RenderColor(200, 30, 30) }, surface);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        var frameBytes = 320 * 240 * 4;
        Assert.True(
            allocated < frameBytes + (128 * 1024),
            $"The second live frame allocated {allocated} bytes for a {frameBytes}-byte image; expected one frame buffer plus overhead.");
        Assert.Equal(firstPixel, first.Image.Pixels[0]);
        Assert.NotEqual(first.Image.Pixels[0], second.Image.Pixels[0]);
    }

    private static SceneNode SegmentNode(
        string id,
        Vector3 start,
        Vector3 end,
        Mesh mesh,
        Material material)
    {
        var delta = end - start;
        var length = Math.Max(delta.Length(), 1e-4f);
        var direction = delta / length;
        var rotation = Quaternion.Identity;
        if (Math.Abs(direction.Y - 1f) > 1e-4f)
        {
            var axis = Vector3.Cross(Vector3.UnitY, direction);
            var angle = MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.UnitY, direction), -1f, 1f));
            rotation = axis.LengthSquared() > 1e-8f
                ? Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), angle)
                : Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI);
        }

        return new SceneNode
        {
            NodeId = id,
            Kind = SceneNodeKind.Cell,
            Transform = Transform.FromTranslationRotationScale((start + end) * 0.5f, rotation, new Vector3(0.025f, length, 0.025f)),
            Mesh = mesh,
            Material = material,
            Category = "Cell",
            IsPickable = false,
            Bounds = new Bounds3(Vector3.Min(start, end), Vector3.Max(start, end)),
        };
    }
}
