// SPDX-License-Identifier: MIT

using System.Buffers.Binary;
using Mocassin.Rendering.Backend.Frames;
using Mocassin.Rendering.Export;

namespace Mocassin.Rendering.Tests;

/// <summary>
/// PNG encoding uses only BCL compression and writes valid dimensions and chunks.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class PngFrameWriterTests
{
    [Fact]
    public async Task EncodesValidPngHeaderDimensionsAndChunksDeterministically()
    {
        var pixels = Enumerable.Repeat((byte)0, 2 * 2 * 4).ToArray();
        pixels[0] = 10;
        pixels[1] = 20;
        pixels[2] = 30;
        pixels[3] = 255;
        var frame = new RenderFrameImage(2, 2, 8, RenderPixelFormat.Bgra8888Premultiplied, [.. pixels]);
        var bytes = PngFrameWriter.Encode(frame);
        Assert.Equal([137, 80, 78, 71, 13, 10, 26, 10], bytes.Take(8).ToArray());
        Assert.Equal(2, BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16, 4)));
        Assert.Equal(2, BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20, 4)));
        Assert.Contains("IHDR", System.Text.Encoding.ASCII.GetString(bytes));
        Assert.Contains("IDAT", System.Text.Encoding.ASCII.GetString(bytes));
        Assert.Contains("IEND", System.Text.Encoding.ASCII.GetString(bytes));
        Assert.Equal(bytes, PngFrameWriter.Encode(frame));
        using var stream = new MemoryStream();
        await PngFrameWriter.WriteAsync(frame, stream);
        Assert.Equal(bytes, stream.ToArray());
    }

    [Fact]
    public void RejectsInvalidFrameMetadata()
    {
        var invalid = new RenderFrameImage(0, 2, 8, RenderPixelFormat.Bgra8888Premultiplied, []);
        Assert.Throws<ArgumentException>(() => PngFrameWriter.Encode(invalid));
        var shortStride = new RenderFrameImage(2, 2, 4, RenderPixelFormat.Bgra8888Premultiplied, [.. new byte[16]]);
        Assert.Throws<ArgumentException>(() => PngFrameWriter.Encode(shortStride));
    }
}

/// <summary>
/// Scene summary JSON determinism and content.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class SceneSummaryExportTests
{
    [Fact]
    public void SummaryJsonIncludesVersionCountsCameraAndRendererMode()
    {
        var scene = Software2DRenderBackendTests.CreateScene();
        var camera = new Mocassin.Rendering.Cameras.Camera(
            System.Numerics.Vector3.UnitZ * 5,
            System.Numerics.Vector3.Zero,
            System.Numerics.Vector3.UnitY,
            Mocassin.Rendering.Cameras.ProjectionMode.Perspective);
        var summary = SceneSummary.From(scene, camera, "2D projection (software renderer)", null);
        var json = SceneSummaryExporter.ToJson(summary);
        Assert.Equal(json, SceneSummaryExporter.ToJson(summary));
        Assert.Contains("\"version\": \"viewer-scene-summary/1\"", json);
        Assert.Contains("\"category\": \"Atom\"", json);
        Assert.Contains("\"instances\": 1", json);
        Assert.Contains("2D projection (software renderer)", json);
    }
}
