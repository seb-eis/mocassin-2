// SPDX-License-Identifier: MIT

#pragma warning disable CS1591 // Public rendering contracts are documented in the design and XML summaries.

using System.Collections.Immutable;
using System.Numerics;

namespace Mocassin.Rendering.Scenes;

/// <summary>Material.</summary>
public sealed record Material(RenderColor Color, float Roughness = 0.6f, float Metallic = 0f, float Opacity = 1f,
    bool Wireframe = false, MaterialPreset Preset = MaterialPreset.Standard, bool Unlit = false, float Emissive = 0f);

/// <summary>MaterialPreset.</summary>
public enum MaterialPreset { Standard, Matte, Glossy, Metallic, Unstable, Highlight, Wireframe }

/// <summary>Lighting.</summary>
public sealed record Lighting(ImmutableArray<DirectionalLight> Directional, ImmutableArray<PointLight> Point,
    RenderColor Ambient, LightingPreset Preset = LightingPreset.Standard)
{
    /// <summary>Default.</summary>
    public static Lighting Default { get; } = new(
        [new DirectionalLight(System.Numerics.Vector3.Normalize(new System.Numerics.Vector3(-1, -1, -2)), new RenderColor(255, 255, 255), 1f)],
        [new PointLight(new System.Numerics.Vector3(2, 3, 4), new RenderColor(255, 255, 255), 0.4f, 20f)],
        new RenderColor(48, 48, 48));
}

/// <summary>LightingPreset.</summary>
public enum LightingPreset { Standard, HighContrast, Studio }

/// <summary>DirectionalLight.</summary>
public sealed record DirectionalLight(Vector3 Direction, RenderColor Color, float Intensity);

/// <summary>PointLight.</summary>
public sealed record PointLight(Vector3 Position, RenderColor Color, float Intensity, float Range);

/// <summary>RenderColor.</summary>
public sealed record RenderColor(byte R, byte G, byte B, byte A = 255)
{
    /// <summary>FromRgb.</summary>
    public static RenderColor FromRgb(uint rgb, byte alpha = 255) => new((byte)((rgb >> 16) & 0xff), (byte)((rgb >> 8) & 0xff), (byte)(rgb & 0xff), alpha);
    /// <summary>ToVector3.</summary>
    public Vector3 ToVector3() => new(R / 255f, G / 255f, B / 255f);
}
