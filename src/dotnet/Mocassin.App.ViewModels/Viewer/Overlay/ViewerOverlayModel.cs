// SPDX-License-Identifier: MIT

using System.Collections.Immutable;

namespace Mocassin.App.ViewModels.Viewer.Overlay;

/// <summary>
/// One screen-space overlay text primitive.
/// </summary>
/// <param name="X">The x coordinate in viewport pixels.</param>
/// <param name="Y">The y coordinate in viewport pixels.</param>
/// <param name="Text">The display text.</param>
/// <param name="Color">The ARGB color (0xAARRGGBB).</param>
/// <param name="Priority">The collision priority.</param>
internal sealed record ViewerOverlayText(double X, double Y, string Text, uint Color, int Priority = 0);

/// <summary>
/// One screen-space overlay line primitive.
/// </summary>
/// <param name="X1">The start x.</param>
/// <param name="Y1">The start y.</param>
/// <param name="X2">The end x.</param>
/// <param name="Y2">The end y.</param>
/// <param name="Color">The ARGB color.</param>
/// <param name="Thickness">The stroke thickness.</param>
internal sealed record ViewerOverlayLine(double X1, double Y1, double X2, double Y2, uint Color, double Thickness = 1.5);

/// <summary>
/// One screen-space overlay marker ring.
/// </summary>
/// <param name="X">The center x.</param>
/// <param name="Y">The center y.</param>
/// <param name="Radius">The radius in pixels.</param>
/// <param name="Color">The ARGB color.</param>
/// <param name="Kind">The marker kind: selection, hover, chiral.</param>
internal sealed record ViewerOverlayMarker(double X, double Y, double Radius, uint Color, string Kind);

/// <summary>
/// One legend row.
/// </summary>
/// <param name="Label">The row label.</param>
/// <param name="Detail">The optional value/detail.</param>
/// <param name="Color">The optional ARGB swatch color.</param>
internal sealed record ViewerLegendRow(string Label, string? Detail = null, uint? Color = null);

/// <summary>
/// The complete deterministic overlay layer for one viewport.
/// </summary>
/// <param name="ViewportWidth">The viewport width in pixels.</param>
/// <param name="ViewportHeight">The viewport height in pixels.</param>
/// <param name="Texts">The text primitives.</param>
/// <param name="Lines">The line primitives.</param>
/// <param name="Markers">The marker primitives.</param>
/// <param name="Legend">The legend rows.</param>
internal sealed record ViewerOverlayModel(
    int ViewportWidth,
    int ViewportHeight,
    ImmutableArray<ViewerOverlayText> Texts,
    ImmutableArray<ViewerOverlayLine> Lines,
    ImmutableArray<ViewerOverlayMarker> Markers,
    ImmutableArray<ViewerLegendRow> Legend)
{
    /// <summary>Gets the empty overlay.</summary>
    public static ViewerOverlayModel Empty { get; } = new(0, 0, [], [], [], []);
}
