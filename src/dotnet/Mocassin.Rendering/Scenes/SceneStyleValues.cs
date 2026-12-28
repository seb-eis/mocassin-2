// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Numerics;

namespace Mocassin.Rendering.Scenes;

/// <summary>
/// Surface material parameters for a scene node.
/// </summary>
/// <param name="Color">The base diffuse color.</param>
/// <param name="Roughness">The surface roughness in 0..1; lower values are glossier.</param>
/// <param name="Metallic">The metallic factor in 0..1.</param>
/// <param name="Opacity">The material opacity in 0..1.</param>
/// <param name="Wireframe">Whether triangles are drawn as wireframe edges.</param>
/// <param name="Preset">The named material preset that produced this material.</param>
/// <param name="Unlit">Whether lighting is bypassed and the base color is emitted directly.</param>
/// <param name="Emissive">The reserved emissive strength used by material presets.</param>
public sealed record Material(RenderColor Color, float Roughness = 0.6f, float Metallic = 0f, float Opacity = 1f,
    bool Wireframe = false, MaterialPreset Preset = MaterialPreset.Standard, bool Unlit = false, float Emissive = 0f);

/// <summary>
/// Named semantic material preset used by scene builders and style resolution.
/// </summary>
public enum MaterialPreset
{
    /// <summary>Default lit material.</summary>
    Standard,

    /// <summary>High-roughness matte surface.</summary>
    Matte,

    /// <summary>Low-roughness glossy surface.</summary>
    Glossy,

    /// <summary>High-metallic surface.</summary>
    Metallic,

    /// <summary>Translucent unstable-site surface.</summary>
    Unstable,

    /// <summary>Emphasized selection or highlight surface.</summary>
    Highlight,

    /// <summary>Wireframe outline material.</summary>
    Wireframe,
}

/// <summary>
/// Lighting environment applied to lit scene materials.
/// </summary>
/// <param name="Directional">The directional lights; the first two are active in the Vulkan shader.</param>
/// <param name="Point">The point lights; the first light is active in the Vulkan shader.</param>
/// <param name="Ambient">The ambient light color.</param>
/// <param name="Preset">The named lighting preset that produced this configuration.</param>
public sealed record Lighting(ImmutableArray<DirectionalLight> Directional, ImmutableArray<PointLight> Point,
    RenderColor Ambient, LightingPreset Preset = LightingPreset.Standard)
{
    /// <summary>
    /// Gets the default lighting: one key directional light, one fill point light, and a neutral ambient color.
    /// </summary>
    public static Lighting Default { get; } = new(
        [new DirectionalLight(System.Numerics.Vector3.Normalize(new System.Numerics.Vector3(-1, -1, -2)), new RenderColor(255, 255, 255), 1f)],
        [new PointLight(new System.Numerics.Vector3(2, 3, 4), new RenderColor(255, 255, 255), 0.4f, 20f)],
        new RenderColor(48, 48, 48));
}

/// <summary>
/// Named lighting environment preset.
/// </summary>
public enum LightingPreset
{
    /// <summary>Default balanced lighting.</summary>
    Standard,

    /// <summary>High-contrast lighting for accessibility and visibility.</summary>
    HighContrast,

    /// <summary>Neutral studio-style fill lighting.</summary>
    Studio,
}

/// <summary>
/// Directional light with a travel direction, color, and intensity.
/// </summary>
/// <param name="Direction">The light travel direction; the surface is lit toward the opposite vector.</param>
/// <param name="Color">The light color.</param>
/// <param name="Intensity">The scalar light intensity.</param>
public sealed record DirectionalLight(Vector3 Direction, RenderColor Color, float Intensity);

/// <summary>
/// Point light with a world position, color, intensity, and range.
/// </summary>
/// <param name="Position">The light position in world Cartesian units.</param>
/// <param name="Color">The light color.</param>
/// <param name="Intensity">The scalar light intensity.</param>
/// <param name="Range">The falloff range in world units; fragments beyond the range receive no contribution.</param>
public sealed record PointLight(Vector3 Position, RenderColor Color, float Intensity, float Range);

/// <summary>
/// Straight (non-premultiplied) RGBA color with 8-bit channels.
/// </summary>
/// <param name="R">The red channel in 0..255.</param>
/// <param name="G">The green channel in 0..255.</param>
/// <param name="B">The blue channel in 0..255.</param>
/// <param name="A">The alpha channel in 0..255, opaque by default.</param>
public sealed record RenderColor(byte R, byte G, byte B, byte A = 255)
{
    /// <summary>
    /// Creates a color from a packed 0xRRGGBB RGB value and optional alpha.
    /// </summary>
    /// <param name="rgb">The packed 24-bit RGB value.</param>
    /// <param name="alpha">The alpha byte in 0..255.</param>
    /// <returns>The color.</returns>
    public static RenderColor FromRgb(uint rgb, byte alpha = 255) => new((byte)((rgb >> 16) & 0xff), (byte)((rgb >> 8) & 0xff), (byte)(rgb & 0xff), alpha);

    /// <summary>
    /// Converts the RGB channels to a normalized linear-looking vector in 0..1, ignoring alpha.
    /// </summary>
    /// <returns>The normalized color vector.</returns>
    public Vector3 ToVector3() => new(R / 255f, G / 255f, B / 255f);
}
