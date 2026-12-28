// SPDX-License-Identifier: MIT

#pragma warning disable CS1591 // Public rendering contracts are documented in the design and XML summaries.
namespace Mocassin.Rendering.Scenes;
/// <summary>SceneLabel.</summary>
public sealed record SceneLabel(string Text, Transform Anchor, SceneTag? Tag = null, int Priority = 0);
