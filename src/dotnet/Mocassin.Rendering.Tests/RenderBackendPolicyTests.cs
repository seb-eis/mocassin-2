// SPDX-License-Identifier: MIT

using Mocassin.Rendering.Backend;
using Mocassin.Rendering.Backend.Sessions;
using Mocassin.Rendering.Backend.Software;
using Mocassin.Rendering.Backend.Vulkan;

namespace Mocassin.Rendering.Tests;

/// <summary>
/// Neutral backend selection, macOS software mode, fallback reasons, future registration, and no OpenGL/Metal.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class RenderBackendPolicyTests
{
    [Fact]
    public void WindowsLinuxSelectHighestPriorityAvailableFactoryAndSoftwareOnProbeFailure()
    {
        var software = new Software2DRenderBackendFactory();
        var high = new StubFactory("high", RenderBackendKind.Vulkan, 100, true, "Available");
        var low = new StubFactory("low", RenderBackendKind.Vulkan, 10, true, "Available");
        var request = new RenderBackendSelectionRequest(
            RenderSurfacePlatform.Linux,
            [high, software, low],
            new RenderEnvironment(RenderSurfacePlatform.Linux));
        var selection = RenderBackendPolicy.Select(request);
        Assert.Equal("high", selection.BackendId);
        Assert.False(selection.IsFallback);

        var failed = new RenderBackendSelectionRequest(
            RenderSurfacePlatform.Windows,
            [new StubFactory("vulkan", RenderBackendKind.Vulkan, 100, false, "LoaderMissing"), software],
            new RenderEnvironment(RenderSurfacePlatform.Windows));
        var fallback = RenderBackendPolicy.Select(failed);
        Assert.Equal("software2d", fallback.BackendId);
        Assert.True(fallback.IsFallback);
        Assert.Contains("2D projection", fallback.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public void MacOSSelectsSoftwareWhenNoMacOSGpuFactoryIsAvailableWithNormalPlatformMode()
    {
        var request = new RenderBackendSelectionRequest(
            RenderSurfacePlatform.MacOS,
            [new VulkanBackendFactory(), new Software2DRenderBackendFactory()],
            new RenderEnvironment(RenderSurfacePlatform.MacOS));
        var selection = RenderBackendPolicy.Select(request);
        Assert.Equal("software2d", selection.BackendId);
        Assert.True(selection.IsPlatformDefault);
        Assert.False(selection.IsFallback);
        Assert.Equal("2D projection (software renderer)", selection.StatusText);
        Assert.Contains("Metal", selection.HelpText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void VulkanProbeUnavailableDeviceFeatureFallsBackWithReason()
    {
        var request = new RenderBackendSelectionRequest(
            RenderSurfacePlatform.Linux,
            [new StubFactory("vulkan", RenderBackendKind.Vulkan, 100, false, "VulkanFeatureMissing"), new Software2DRenderBackendFactory()],
            new RenderEnvironment(RenderSurfacePlatform.Linux));
        var candidates = RenderBackendPolicy.Probe(request);
        Assert.Contains(candidates, candidate => candidate.BackendId == "vulkan" && !candidate.Probe.IsAvailable && candidate.Probe.ReasonCode == "VulkanFeatureMissing");
        var selection = RenderBackendPolicy.Select(request, candidates);
        Assert.True(selection.IsFallback);
        Assert.Equal("software2d", selection.BackendId);
    }

    [Fact]
    public void DeviceLossRetriesOnceThenFallsBackToSoftware()
    {
        var factory = new ProbeSequenceFactory("vulkan", RenderBackendKind.Vulkan, 100, true, false);
        var request = new RenderBackendSelectionRequest(
            RenderSurfacePlatform.Windows,
            [factory, new Software2DRenderBackendFactory()],
            new RenderEnvironment(RenderSurfacePlatform.Windows));
        var first = RenderBackendPolicy.Select(request);
        Assert.Equal("vulkan", first.BackendId);
        Assert.False(first.IsFallback);
        Assert.Equal(1, factory.ProbeAttempts);

        var secondCandidates = RenderBackendPolicy.Probe(request);
        Assert.Contains(secondCandidates, static candidate => candidate.BackendId == "vulkan" && !candidate.Probe.IsAvailable);
        var second = RenderBackendPolicy.Select(request, secondCandidates);
        Assert.Equal("software2d", second.BackendId);
        Assert.True(second.IsFallback);
        Assert.Equal(2, factory.ProbeAttempts);
    }

    [Fact]
    public void FutureMetalFactoryCanRegisterWithoutChangingSelectionSignature()
    {
        var metal = new StubFactory("metal", RenderBackendKind.Vulkan, 200, true, "MetalReady");
        var request = new RenderBackendSelectionRequest(
            RenderSurfacePlatform.MacOS,
            [metal, new Software2DRenderBackendFactory()],
            new RenderEnvironment(RenderSurfacePlatform.MacOS));
        var selection = RenderBackendPolicy.Select(request);
        Assert.Equal("metal", selection.BackendId);
        Assert.False(selection.IsPlatformDefault);
    }

    [Fact]
    public void NoOpenGLOrMetalBackendFactoryIsRegistered()
    {
        var assembly = typeof(IRenderBackend).Assembly;
        var factoryNames = assembly.GetTypes()
            .Where(type => typeof(IRenderBackendFactory).IsAssignableFrom(type) && !type.IsAbstract)
            .Select(static type => type.Name)
            .ToArray();
        Assert.Contains("VulkanBackendFactory", factoryNames);
        Assert.Contains("Software2DRenderBackendFactory", factoryNames);
        Assert.DoesNotContain(factoryNames, name => name.Contains("OpenGL", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(factoryNames, name => name.Contains("Metal", StringComparison.OrdinalIgnoreCase));
    }


    private sealed class ProbeSequenceFactory(
        string id,
        RenderBackendKind kind,
        int priority,
        bool firstAvailable,
        bool secondAvailable) : IRenderBackendFactory
    {
        public int ProbeAttempts { get; private set; }
        public string BackendId { get; } = id;
        public RenderBackendKind Kind { get; } = kind;
        public int Priority { get; } = priority;
        public RenderBackendProbe Probe(RenderEnvironment environment)
        {
            ProbeAttempts++;
            return ProbeAttempts == 1
                ? new RenderBackendProbe(firstAvailable, firstAvailable ? "VulkanAvailable" : "DeviceLost", "first")
                : new RenderBackendProbe(secondAvailable, secondAvailable ? "VulkanAvailable" : "DeviceLost", "second");
        }
        public IRenderBackend Create(IRenderBackendCreateContext context) => throw new InvalidOperationException();
    }

    private sealed class StubFactory(
        string id,
        RenderBackendKind kind,
        int priority,
        bool available,
        string reason) : IRenderBackendFactory
    {
        public string BackendId { get; } = id;
        public RenderBackendKind Kind { get; } = kind;
        public int Priority { get; } = priority;
        public RenderBackendProbe Probe(RenderEnvironment environment) => new(available, reason, available ? "available" : "unavailable");
        public IRenderBackend Create(IRenderBackendCreateContext context) => throw new InvalidOperationException();
    }
}
