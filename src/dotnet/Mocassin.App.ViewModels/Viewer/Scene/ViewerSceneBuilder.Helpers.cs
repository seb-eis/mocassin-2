// SPDX-License-Identifier: MIT

using System.Numerics;
using Mocassin.Core.Geometry;
using Mocassin.Rendering.Scenes;
using Mocassin.Symmetry.Geometry;

namespace Mocassin.App.ViewModels.Viewer.Scene;

internal sealed partial class ViewerSceneBuilder
{
    private static readonly RenderColor[] palette =
    [
        new(126, 200, 80),
        new(214, 93, 93),
        new(72, 147, 224),
        new(230, 185, 74),
        new(171, 116, 214),
        new(65, 196, 183),
        new(236, 138, 42),
        new(180, 180, 180),
    ];

    private static readonly RenderColor unstableColor = new(160, 160, 176, 150);
    private static readonly RenderColor highlightColor = new(255, 190, 70);

    private static RenderColor SpeciesColor(string key, int ordinal, bool colorBlindSafe)
    {
        if (colorBlindSafe)
        {
            var cb = new[]
            {
                new RenderColor(0, 114, 178), new RenderColor(213, 94, 0),
                new RenderColor(0, 158, 115), new RenderColor(204, 121, 167),
                new RenderColor(230, 159, 0), new RenderColor(86, 180, 233),
            };
            return cb[Math.Abs(key.Aggregate(23, static (hash, ch) => (hash * 31) + ch)) % cb.Length];
        }

        return palette[Math.Abs(ordinal) % palette.Length];
    }

    private static RenderColor ParseColor(string? color, RenderColor fallback)
    {
        if (string.IsNullOrWhiteSpace(color))
        {
            return fallback;
        }

        var text = color.Trim();
        if (text.StartsWith('#'))
        {
            text = text[1..];
        }
        else
        {
            return text.ToLowerInvariant() switch
            {
                "red" => new RenderColor(214, 64, 64),
                "green" => new RenderColor(86, 176, 86),
                "blue" => new RenderColor(64, 116, 214),
                "white" => new RenderColor(240, 240, 240),
                "black" => new RenderColor(0, 0, 0),
                "gray" or "grey" => new RenderColor(128, 128, 128),
                _ => fallback,
            };
        }

        if ((text.Length is not (6 or 8) || !uint.TryParse(text, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var value)))
        {
            return fallback;
        }

        return text.Length == 8
            ? new RenderColor((byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value)
            : new RenderColor((byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }

    private static Transform SegmentTransform(Vector3 start, Vector3 end, float radius)
    {
        var delta = end - start;
        var length = delta.Length();
        if (length < 1e-5f)
        {
            return Transform.Identity;
        }

        var direction = delta / length;
        var rotation = FromToRotation(Vector3.UnitX, direction);
        var midpoint = (start + end) * 0.5f;
        return Transform.FromTranslationRotationScale(midpoint, rotation, new Vector3(length, radius, radius));
    }

    private static Quaternion FromToRotation(Vector3 from, Vector3 to)
    {
        var dot = Vector3.Dot(from, to);
        if (dot > 0.99999f)
        {
            return Quaternion.Identity;
        }

        if (dot < -0.99999f)
        {
            return Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI);
        }

        var axis = Vector3.Normalize(Vector3.Cross(from, to));
        return Quaternion.CreateFromAxisAngle(axis, MathF.Acos(Math.Clamp(dot, -1f, 1f)));
    }

    private static Matrix4x4 CellMatrix(CellGeometry geometry)
    {
        var a = geometry.A;
        var b = geometry.B;
        var c = geometry.C;
        return new Matrix4x4(
            (float)a.X, (float)a.Y, (float)a.Z, 0f,
            (float)b.X, (float)b.Y, (float)b.Z, 0f,
            (float)c.X, (float)c.Y, (float)c.Z, 0f,
            0f, 0f, 0f, 1f);
    }

    private static Vector3 Cartesian(CellGeometry geometry, Fractional3 fractional)
    {
        var point = geometry.ToCartesian(fractional);
        return new Vector3((float)point.X, (float)point.Y, (float)point.Z);
    }

    private static string StableIdOf(Guid id) => id.ToString("D");
}
