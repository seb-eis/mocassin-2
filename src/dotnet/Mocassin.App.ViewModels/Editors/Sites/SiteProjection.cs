// SPDX-License-Identifier: MIT

namespace Mocassin.App.ViewModels.Editors.Sites;

/// <summary>
/// The deterministic orthographic projection shared by the 24A P1 preview and the 25A2 cluster mini preview.
/// </summary>
internal static class SiteProjection
{
    /// <summary>The square canvas side in pixels.</summary>
    public const double Canvas = 300d;

    /// <summary>The canvas margin in pixels.</summary>
    public const double Margin = 12d;

    /// <summary>
    /// Projects a Cartesian point onto one of the three axis planes.
    /// </summary>
    /// <param name="x">The Cartesian x coordinate.</param>
    /// <param name="y">The Cartesian y coordinate.</param>
    /// <param name="z">The Cartesian z coordinate.</param>
    /// <param name="plane">The plane name: a–b, a–c, or b–c.</param>
    /// <returns>The projected u/v pair.</returns>
    public static (double U, double V) Project(double x, double y, double z, string plane) => plane switch
    {
        "a–c" => (x, z),
        "b–c" => (y, z),
        _ => (x, y),
    };

    /// <summary>
    /// Normalizes one coordinate into the canvas with the shared margin.
    /// </summary>
    /// <param name="value">The projected coordinate.</param>
    /// <param name="min">The minimum projected coordinate.</param>
    /// <param name="max">The maximum projected coordinate.</param>
    /// <param name="span">The drawable span (<see cref="Canvas"/> minus two margins).</param>
    /// <returns>The canvas coordinate.</returns>
    public static double Normalize(double value, double min, double max, double span) =>
        max - min <= 1e-12
            ? Margin + (span / 2d)
            : Margin + (((value - min) / (max - min)) * span);
}
