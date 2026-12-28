// SPDX-License-Identifier: MIT

using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Mocassin.Rendering.Backend.Frames;

namespace Mocassin.Rendering.Export;

/// <summary>
/// Encodes BGRA render frames as deterministic RGBA PNG documents using only BCL compression.
/// </summary>
/// <remarks>
/// Premultiplied BGRA pixels are converted to straight RGBA, scanline-filtered with filter type zero, compressed
/// with deterministic zlib settings, and written with big-endian PNG chunk lengths and CRC-32 checksums.
/// </remarks>
public static class PngFrameWriter
{
    private static readonly byte[] signature = [137, 80, 78, 71, 13, 10, 26, 10];

    /// <summary>
    /// Encodes one validated frame as PNG bytes.
    /// </summary>
    /// <param name="frame">The frame image; its dimensions must be at most 8192 by 8192 pixels.</param>
    /// <returns>The PNG document.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="frame"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The frame dimensions, stride, or pixel buffer are invalid.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The frame exceeds the 8192-pixel PNG export limit.</exception>
    public static byte[] Encode(RenderFrameImage frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        frame.Validate();
        if (frame.Width > 8192 || frame.Height > 8192)
        {
            throw new ArgumentOutOfRangeException(nameof(frame), "PNG export is limited to 8192 x 8192 pixels.");
        }

        var raw = new byte[(frame.Width * 4 + 1) * frame.Height];
        var rawOffset = 0;
        for (var y = 0; y < frame.Height; y++)
        {
            var row = y * frame.Stride;
            raw[rawOffset++] = 0;
            for (var x = 0; x < frame.Width; x++)
            {
                var source = row + (x * 4);
                var blue = frame.Pixels[source];
                var green = frame.Pixels[source + 1];
                var red = frame.Pixels[source + 2];
                var alpha = frame.Pixels[source + 3];
                raw[rawOffset++] = PremultipliedToStraight(red, alpha);
                raw[rawOffset++] = PremultipliedToStraight(green, alpha);
                raw[rawOffset++] = PremultipliedToStraight(blue, alpha);
                raw[rawOffset++] = alpha;
            }
        }

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            zlib.Write(raw);
        }

        using var output = new MemoryStream();
        output.Write(signature);
        Span<byte> header = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header[..4], frame.Width);
        BinaryPrimitives.WriteInt32BigEndian(header.Slice(4, 4), frame.Height);
        header[8] = 8;
        header[9] = 6;
        header[10] = 0;
        header[11] = 0;
        header[12] = 0;
        WriteChunk(output, "IHDR", header);
        WriteChunk(output, "IDAT", compressed.ToArray());
        WriteChunk(output, "IEND", []);
        return output.ToArray();
    }

    /// <summary>
    /// Encodes one frame and writes it to a stream.
    /// </summary>
    /// <param name="frame">The frame image.</param>
    /// <param name="stream">The destination stream, which must be writable.</param>
    /// <param name="cancellationToken">The cancellation token for the asynchronous write.</param>
    /// <returns>A task that completes when the PNG bytes have been written.</returns>
    public static async Task WriteAsync(
        RenderFrameImage frame,
        Stream stream,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var bytes = Encode(frame);
        await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
    }

    private static byte PremultipliedToStraight(byte component, byte alpha)
    {
        if (alpha == 0 || alpha == 255)
        {
            return component;
        }

        return (byte)Math.Clamp((component * 255 + (alpha / 2)) / alpha, 0, 255);
    }

    private static void WriteChunk(Stream output, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        output.Write(length);
        var typeBytes = Encoding.ASCII.GetBytes(type);
        output.Write(typeBytes);
        output.Write(data);
        var crc = Crc32(typeBytes, data);
        Span<byte> checksum = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(checksum, crc);
        output.Write(checksum);
    }

    private static uint Crc32(ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        var crc = 0xffffffffu;
        foreach (var value in type)
        {
            crc = Update(crc, value);
        }

        foreach (var value in data)
        {
            crc = Update(crc, value);
        }

        return crc ^ 0xffffffffu;
    }

    private static uint Update(uint crc, byte value)
    {
        crc ^= value;
        for (var bit = 0; bit < 8; bit++)
        {
            crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xedb88320u : crc >> 1;
        }

        return crc;
    }
}
