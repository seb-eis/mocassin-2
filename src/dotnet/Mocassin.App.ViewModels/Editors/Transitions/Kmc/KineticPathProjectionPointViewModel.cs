// SPDX-License-Identifier: MIT

namespace Mocassin.App.ViewModels.Editors.Transitions.Kmc;

/// <summary>
/// One projected path point. The glyph and word carry the stability; colour is never the only cue.
/// </summary>
/// <param name="Index">The zero-based path index.</param>
/// <param name="P">The canonical P1 position index.</param>
/// <param name="X">The canvas x coordinate.</param>
/// <param name="Y">The canvas y coordinate.</param>
/// <param name="Glyph">The stability glyph.</param>
/// <param name="Word">The stability word.</param>
/// <param name="SiteName">The resolved owning reference-site name.</param>
/// <param name="AccessibleName">The full accessible name.</param>
internal sealed record KineticPathProjectionPointViewModel(
    int Index,
    int P,
    double X,
    double Y,
    string Glyph,
    string Word,
    string SiteName,
    string AccessibleName);
