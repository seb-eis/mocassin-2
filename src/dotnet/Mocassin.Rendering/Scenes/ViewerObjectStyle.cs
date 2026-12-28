// SPDX-License-Identifier: MIT

#pragma warning disable CS1591 // Public rendering contracts are documented in the design and XML summaries.
namespace Mocassin.Rendering.Scenes;
/// <summary>ViewerObjectStyle.</summary>
public sealed record ViewerObjectStyle(bool? Visible = null, RenderColor? Color = null, float? Roughness = null,
    float? Metallic = null, float? Opacity = null, bool? Wireframe = null, float? Scale = null, int? Quality = null);
