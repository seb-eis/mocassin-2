// SPDX-License-Identifier: MIT
using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text;
using Mocassin.Rendering.Backend;
using Mocassin.Rendering.Backend.Frames;
using Mocassin.Rendering.Backend.Sessions;
using Mocassin.Rendering.Backend.Software;
using Mocassin.Rendering.Backend.Vulkan;
using Mocassin.Rendering.Cameras;
using Mocassin.Rendering.Scenes;
using RenderScene = Mocassin.Rendering.Scenes.Scene;

namespace Mocassin.Rendering.Tests;

[Trait("Tier", "Profile")]
public sealed class VulkanPhaseProfileTests
{
    private static readonly RenderSurfacePlatform platform = OperatingSystem.IsWindows() ? RenderSurfacePlatform.Windows : RenderSurfacePlatform.Linux;

    private static RenderScene TinyCellScene()
    {
        var mesh = MeshFactory.Create(MeshKind.LineSegment);
        var material = new Material(new RenderColor(170, 180, 196), Opacity: 0.85f, Preset: MaterialPreset.Wireframe);
        var nodes = new List<SceneNode>();
        for (var index = 0; index < 12; index++)
        {
            var start = new Vector3(index % 3, (index / 3) % 2, index / 6) * 4f;
            var end = start + new Vector3(1, 1, 1);
            nodes.Add(new SceneNode
            {
                NodeId = $"cell:edge:{index}", Kind = SceneNodeKind.Cell,
                Transform = SegmentTransform(start, end, 0.025f), Mesh = mesh, Material = material,
                Category = "Cell", IsPickable = false, Bounds = new Bounds3(Vector3.Min(start, end), Vector3.Max(start, end)),
            });
        }
        return new RenderScene { Nodes = [.. nodes], Box = new RenderBox(Vector3.Zero, Vector3.One, true, Matrix4x4.Identity), Lighting = Lighting.Default };
    }

    private static Transform SegmentTransform(Vector3 start, Vector3 end, float radius)
    {
        var delta = end - start; var length = Math.Max(delta.Length(), 1e-4f); var direction = delta / length;
        var rotation = Quaternion.Identity;
        if (Math.Abs(direction.Y - 1f) > 1e-4f)
        {
            var axis = Vector3.Cross(Vector3.UnitY, direction);
            var angle = MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.UnitY, direction), -1f, 1f));
            rotation = axis.LengthSquared() > 1e-8f ? Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), angle) : Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI);
        }
        return Transform.FromTranslationRotationScale((start + end) * 0.5f, rotation, new Vector3(radius, length, radius));
    }

    [Fact]
    public void ProfileVulkanTinyScenePhaseBreakdown()
    {
        var output = new StringBuilder();
        var sizes = new[] { (640, 480), (1280, 800), (1920, 1080) };
        var scene = TinyCellScene();
        var camera = new Camera(new Vector3(8, 6, 8), new Vector3(3, 2, 1), Vector3.UnitY, ProjectionMode.Perspective);
        foreach (var (width, height) in sizes)
        {
            var service = new RenderWindowSessionService();
            var session = service.GetOrCreate(new RenderWindowDescriptor(new RenderWindowId(Guid.NewGuid()), platform));
            var acquired = session.AcquireLease(new VulkanBackendFactory(), new RenderSurface(width, height, 1.0, platform, true), 500 * 1024 * 1024);
            Assert.True(acquired.IsSuccess, acquired.Message);
            using var lease = acquired.Lease!;
            var backend = lease.Backend; var caps = backend.Capabilities;
            output.AppendLine(CultureInfo.InvariantCulture, $"=== Vulkan {width}x{height} api={caps.ApiName} renderer={caps.Renderer} vendor={caps.Vendor} version={caps.Version} deviceType={caps.DeviceType} deviceId=0x{caps.DeviceId:X4}");
            using var signal = new ManualResetEventSlim(false);
            backend.FrameCompleted += (_, _) => signal.Set();
            var totalTimes = new List<double>(); var statList = new List<RenderStatistics>();
            for (var i = 0; i < 25; i++)
            {
                signal.Reset(); var sw = Stopwatch.StartNew();
                var submission = backend.SubmitFrame(scene, camera, new RenderFrameOptions(true, true, new RenderColor(24, 27, 34), 1));
                Assert.Equal(RenderFrameDisposition.Accepted, submission.Disposition);
                Assert.True(signal.Wait(TimeSpan.FromSeconds(30)), "timeout"); sw.Stop();
                if (i >= 5) { totalTimes.Add(sw.Elapsed.TotalMilliseconds); statList.Add(backend.Statistics); }
            }
            var stats = backend.Statistics;
            output.AppendLine(CultureInfo.InvariantCulture, $"backend stats: draws={stats.DrawCalls} instances={stats.InstancesDrawn} culled={stats.NodesCulled} uploaded={stats.UploadedBytes} viewport={stats.FrameWidth}x{stats.FrameHeight} last={stats.LastFrameMilliseconds:0.###}ms submit->completion={Median(totalTimes):0.###}ms (min {totalTimes.Min():0.###} max {totalTimes.Max():0.###})");
            double Avg(Func<RenderStatistics, double> f) => statList.Average(f);
            output.AppendLine(CultureInfo.InvariantCulture, $"phases avg: total={Avg(s => s.LastFrameMilliseconds):0.###} scene={Avg(s => s.SceneMilliseconds):0.###} record={Avg(s => s.CommandRecordingMilliseconds):0.###} submitWait={Avg(s => s.SubmitWaitMilliseconds):0.###} readback={Avg(s => s.ReadbackMilliseconds):0.###}");
            lease.Dispose(); service.Dispose();
        }
        foreach (var (width, height) in sizes)
        {
            var service = new RenderWindowSessionService();
            var session = service.GetOrCreate(new RenderWindowDescriptor(new RenderWindowId(Guid.NewGuid()), platform));
            var acquired = session.AcquireLease(new Software2DRenderBackendFactory(), new RenderSurface(width, height, 1.0, platform, true), 48 * 1024 * 1024);
            using var lease = acquired.Lease!; var backend = lease.Backend;
            using var signal = new ManualResetEventSlim(false); backend.FrameCompleted += (_, _) => signal.Set();
            var totalTimes = new List<double>();
            for (var i = 0; i < 15; i++)
            {
                signal.Reset(); var sw = Stopwatch.StartNew();
                backend.SubmitFrame(scene, camera, new RenderFrameOptions(true, true, new RenderColor(24, 27, 34), 1));
                Assert.True(signal.Wait(TimeSpan.FromSeconds(30)), "timeout"); sw.Stop();
                if (i >= 3) totalTimes.Add(sw.Elapsed.TotalMilliseconds);
            }
            var s = backend.Statistics;
            output.AppendLine(CultureInfo.InvariantCulture, $"=== Software {width}x{height} submit->completion median={Median(totalTimes):0.###}ms min={totalTimes.Min():0.###} max={totalTimes.Max():0.###} viewport={s.FrameWidth}x{s.FrameHeight} draws={s.DrawCalls} instances={s.InstancesDrawn}");
            lease.Dispose(); service.Dispose();
        }
        File.WriteAllText(Environment.GetEnvironmentVariable("PROFILE_OUT") ?? ".tmp/profile-rendering-after.txt", output.ToString());
    }

    private static double Median(List<double> values) { var sorted = values.OrderBy(static v => v).ToList(); return sorted.Count % 2 == 0 ? (sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) / 2 : sorted[sorted.Count / 2]; }
}
