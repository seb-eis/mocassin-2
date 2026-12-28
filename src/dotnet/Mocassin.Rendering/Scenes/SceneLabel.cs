// SPDX-License-Identifier: MIT

namespace Mocassin.Rendering.Scenes;

/// <summary>
/// Text label anchored to a scene transform.
/// </summary>
/// <param name="Text">The label text.</param>
/// <param name="Anchor">The world transform whose origin locates the label.</param>
/// <param name="Tag">The optional typed tag shared with the labelled object.</param>
/// <param name="Priority">The label ordering/collision priority; lower values are laid out first.</param>
public sealed record SceneLabel(string Text, Transform Anchor, SceneTag? Tag = null, int Priority = 0);
