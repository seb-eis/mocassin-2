// SPDX-License-Identifier: MIT

namespace Mocassin.Rendering.Scenes;

/// <summary>
/// Optional per-object or per-category style overrides; null fields inherit the node's authored value.
/// </summary>
/// <param name="Visible">Overrides node visibility when set.</param>
/// <param name="Color">Overrides the material and instance color when set.</param>
/// <param name="Roughness">Overrides material roughness in 0..1 when set.</param>
/// <param name="Metallic">Overrides material metallic factor in 0..1 when set.</param>
/// <param name="Opacity">Overrides material opacity in 0..1 when set.</param>
/// <param name="Wireframe">Overrides wireframe rendering when set.</param>
/// <param name="Scale">Multiplies instance or node-local scale when set.</param>
/// <param name="Quality">Optional requested mesh subdivision quality hint.</param>
public sealed record ViewerObjectStyle(bool? Visible = null, RenderColor? Color = null, float? Roughness = null,
    float? Metallic = null, float? Opacity = null, bool? Wireframe = null, float? Scale = null, int? Quality = null);
