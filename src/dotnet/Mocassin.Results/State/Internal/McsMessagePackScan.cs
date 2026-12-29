// SPDX-License-Identifier: MIT

using System.Buffers.Binary;
using System.Text;
using Mocassin.Contracts.Results;

namespace Mocassin.Results.State.Internal;

/// <summary>
/// Non-allocating MessagePack bounds and duplicate-key scan for a <c>.mcs</c> document.
/// </summary>
internal static class McsMessagePackScan
{
    public static void Validate(
        ReadOnlyMemory<byte> data,
        long maxEncodedBytes,
        int maxSingleArrayBytes,
        int maxDepth)
    {
        if (data.Length > maxEncodedBytes)
        {
            throw Error(
                McsErrorKind.SizeCap,
                $"The state document is {data.Length} bytes, above the configured {maxEncodedBytes}-byte cap.");
        }

        if (data.IsEmpty)
        {
            throw Error(McsErrorKind.Decode, "The state document is empty.");
        }

        var span = data.Span;
        var position = 0;
        if ((span[0] & 0xF0) is not (>= 0x80 and <= 0x8F) && span[0] is not (0xDE or 0xDF))
        {
            throw Error(McsErrorKind.Format, "The .mcs top-level value must be a MessagePack map.");
        }

        ScanValue(span, ref position, 0, maxSingleArrayBytes, maxDepth);
        if (position != span.Length)
        {
            throw Error(McsErrorKind.Decode, "The .mcs document contains trailing bytes after the root value.");
        }
    }

    private static void ScanValue(
        ReadOnlySpan<byte> data,
        ref int position,
        int depth,
        int maxSingleArrayBytes,
        int maxDepth)
    {
        if (depth > maxDepth)
        {
            throw Error(McsErrorKind.Decode, $"The .mcs MessagePack nesting exceeds depth {maxDepth}.");
        }

        var prefix = ReadByte(data, ref position);
        switch (prefix)
        {
            case <= 0x7F:
            case >= 0xE0:
            case 0xC0:
            case 0xC2:
            case 0xC3:
                return;

            case 0x80:
                ScanMap(data, ref position, 0, depth, maxSingleArrayBytes, maxDepth);
                return;
            case >= 0x81 and <= 0x8F:
                ScanMap(data, ref position, prefix & 0x0F, depth, maxSingleArrayBytes, maxDepth);
                return;

            case 0x90:
                ScanArray(data, ref position, 0, depth, maxSingleArrayBytes, maxDepth);
                return;
            case >= 0x91 and <= 0x9F:
                ScanArray(data, ref position, prefix & 0x0F, depth, maxSingleArrayBytes, maxDepth);
                return;

            case >= 0xA0 and <= 0xBF:
                SkipBytes(data, ref position, prefix & 0x1F, maxSingleArrayBytes, "string");
                return;

            case 0xC1:
                throw Error(McsErrorKind.Decode, "The .mcs document contains the reserved MessagePack byte 0xC1.");

            case 0xC4:
                SkipBytes(data, ref position, ReadByte(data, ref position), maxSingleArrayBytes, "bin");
                return;
            case 0xC5:
                SkipBytes(data, ref position, ReadU16(data, ref position), maxSingleArrayBytes, "bin");
                return;
            case 0xC6:
                SkipBytes(data, ref position, ReadU32AsLong(data, ref position), maxSingleArrayBytes, "bin");
                return;

            case 0xC7:
                {
                    var length = ReadByte(data, ref position);
                    SkipExt(data, ref position, length, maxSingleArrayBytes);
                    return;
                }
            case 0xC8:
                {
                    var length = ReadU16(data, ref position);
                    SkipExt(data, ref position, length, maxSingleArrayBytes);
                    return;
                }
            case 0xC9:
                {
                    var length = ReadU32AsLong(data, ref position);
                    SkipExt(data, ref position, length, maxSingleArrayBytes);
                    return;
                }

            case 0xCA:
                SkipBytes(data, ref position, 4, int.MaxValue, "float32");
                return;
            case 0xCB:
                SkipBytes(data, ref position, 8, int.MaxValue, "float64");
                return;
            case 0xCC:
                SkipBytes(data, ref position, 1, int.MaxValue, "uint8");
                return;
            case 0xCD:
                SkipBytes(data, ref position, 2, int.MaxValue, "uint16");
                return;
            case 0xCE:
                SkipBytes(data, ref position, 4, int.MaxValue, "uint32");
                return;
            case 0xCF:
                SkipBytes(data, ref position, 8, int.MaxValue, "uint64");
                return;
            case 0xD0:
                SkipBytes(data, ref position, 1, int.MaxValue, "int8");
                return;
            case 0xD1:
                SkipBytes(data, ref position, 2, int.MaxValue, "int16");
                return;
            case 0xD2:
                SkipBytes(data, ref position, 4, int.MaxValue, "int32");
                return;
            case 0xD3:
                SkipBytes(data, ref position, 8, int.MaxValue, "int64");
                return;

            case 0xD4:
                SkipExt(data, ref position, 1, maxSingleArrayBytes);
                return;
            case 0xD5:
                SkipExt(data, ref position, 2, maxSingleArrayBytes);
                return;
            case 0xD6:
                SkipExt(data, ref position, 4, maxSingleArrayBytes);
                return;
            case 0xD7:
                SkipExt(data, ref position, 8, maxSingleArrayBytes);
                return;
            case 0xD8:
                SkipExt(data, ref position, 16, maxSingleArrayBytes);
                return;

            case 0xD9:
                SkipBytes(data, ref position, ReadByte(data, ref position), maxSingleArrayBytes, "string");
                return;
            case 0xDA:
                SkipBytes(data, ref position, ReadU16(data, ref position), maxSingleArrayBytes, "string");
                return;
            case 0xDB:
                SkipBytes(data, ref position, ReadU32AsLong(data, ref position), maxSingleArrayBytes, "string");
                return;

            case 0xDC:
                ScanArray(data, ref position, ReadU16(data, ref position), depth, maxSingleArrayBytes, maxDepth);
                return;
            case 0xDD:
                ScanArray(data, ref position, ReadU32AsLong(data, ref position), depth, maxSingleArrayBytes, maxDepth);
                return;
            case 0xDE:
                ScanMap(data, ref position, ReadU16(data, ref position), depth, maxSingleArrayBytes, maxDepth);
                return;
            case 0xDF:
                ScanMap(data, ref position, ReadU32AsLong(data, ref position), depth, maxSingleArrayBytes, maxDepth);
                return;

            default:
                throw Error(McsErrorKind.Decode, $"Unsupported MessagePack prefix 0x{prefix:X2}.");
        }
    }

    private static void ScanMap(
        ReadOnlySpan<byte> data,
        ref int position,
        long count,
        int depth,
        int maxSingleArrayBytes,
        int maxDepth)
    {
        var remaining = data.Length - position;
        if (count > remaining / 2 || count > maxSingleArrayBytes)
        {
            throw Error(McsErrorKind.SizeCap, $"The .mcs map declares {count} entries beyond the remaining bytes.");
        }

        if (depth >= maxDepth && count > 0)
        {
            throw Error(McsErrorKind.Decode, $"The .mcs MessagePack nesting exceeds depth {maxDepth}.");
        }

        var keys = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < count; index++)
        {
            var keyStart = position;
            var text = TryReadString(data, ref position);
            if (text is not null)
            {
                if (!keys.Add(text))
                {
                    throw Error(McsErrorKind.Decode, $"The .mcs document contains duplicate map key '{text}'.");
                }
            }
            else
            {
                position = keyStart;
                ScanValue(data, ref position, depth + 1, maxSingleArrayBytes, maxDepth);
            }

            ScanValue(data, ref position, depth + 1, maxSingleArrayBytes, maxDepth);
        }
    }

    private static void ScanArray(
        ReadOnlySpan<byte> data,
        ref int position,
        long count,
        int depth,
        int maxSingleArrayBytes,
        int maxDepth)
    {
        var remaining = data.Length - position;
        if (count > remaining || count > maxSingleArrayBytes)
        {
            throw Error(McsErrorKind.SizeCap, $"The .mcs array declares {count} entries beyond the remaining bytes.");
        }

        if (depth >= maxDepth && count > 0)
        {
            throw Error(McsErrorKind.Decode, $"The .mcs MessagePack nesting exceeds depth {maxDepth}.");
        }

        for (var index = 0; index < count; index++)
        {
            ScanValue(data, ref position, depth + 1, maxSingleArrayBytes, maxDepth);
        }
    }

    private static string? TryReadString(ReadOnlySpan<byte> data, ref int position)
    {
        if ((uint)position >= (uint)data.Length)
        {
            return null;
        }

        var start = position;
        var prefix = data[position];
        int length;
        if (prefix is >= 0xA0 and <= 0xBF)
        {
            position++;
            length = prefix & 0x1F;
        }
        else if (prefix == 0xD9)
        {
            position++;
            length = ReadByte(data, ref position);
        }
        else if (prefix == 0xDA)
        {
            position++;
            length = ReadU16(data, ref position);
        }
        else if (prefix == 0xDB)
        {
            position++;
            var longLength = ReadU32AsLong(data, ref position);
            if (longLength > int.MaxValue || longLength > data.Length - position)
            {
                position = start;
                return null;
            }

            length = (int)longLength;
        }
        else
        {
            return null;
        }

        if (length > data.Length - position)
        {
            position = start;
            return null;
        }

        var text = Encoding.UTF8.GetString(data.Slice(position, length));
        position += length;
        return text;
    }

    private static void SkipBytes(
        ReadOnlySpan<byte> data,
        ref int position,
        long length,
        int maxSingleArrayBytes,
        string kind)
    {
        if (position < 0 || length > maxSingleArrayBytes || length < 0 || length > data.Length - position)
        {
            throw Error(McsErrorKind.SizeCap, $"The .mcs {kind} length {length} exceeds the remaining bytes or cap.");
        }

        position += (int)length;
    }

    private static void SkipExt(ReadOnlySpan<byte> data, ref int position, long length, int maxSingleArrayBytes)
    {
        if (position < 0 || length > maxSingleArrayBytes || length < 0 || length > data.Length - position - 1)
        {
            throw Error(McsErrorKind.SizeCap, $"The .mcs extension length {length} exceeds the remaining bytes or cap.");
        }

        SkipBytes(data, ref position, 1 + length, maxSingleArrayBytes, "extension");
    }

    private static byte ReadByte(ReadOnlySpan<byte> data, ref int position)
    {
        if ((uint)position >= (uint)data.Length)
        {
            throw Error(McsErrorKind.Decode, "The .mcs document is truncated.");
        }

        return data[position++];
    }

    private static int ReadU16(ReadOnlySpan<byte> data, ref int position) =>
        checked((int)ReadU16AsLong(data, ref position));

    private static long ReadU16AsLong(ReadOnlySpan<byte> data, ref int position)
    {
        if (position < 0 || data.Length - position < 2)
        {
            throw Error(McsErrorKind.Decode, "The .mcs document is truncated.");
        }

        var value = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(position, 2));
        position += 2;
        return value;
    }

    private static long ReadU32AsLong(ReadOnlySpan<byte> data, ref int position)
    {
        if (position < 0 || data.Length - position < 4)
        {
            throw Error(McsErrorKind.Decode, "The .mcs document is truncated.");
        }

        var value = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(position, 4));
        position += 4;
        return value;
    }

    private static McsReaderException Error(McsErrorKind kind, string message) =>
        new(kind, ResultsDiagnosticCodes.StateDecode, message);
}
