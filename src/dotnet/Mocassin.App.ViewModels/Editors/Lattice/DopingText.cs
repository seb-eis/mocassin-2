// SPDX-License-Identifier: MIT

using System.Globalization;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Lattice;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Lattice;

/// <summary>
/// Formats the doping exchanges, charge deltas, compensation ratio, and effective fraction used by the table,
/// sequence, and detail. It reads authored exchanges only and never computes a doping count.
/// </summary>
internal static class DopingText
{
    /// <summary>Gets a resolved exchange, or <see langword="null"/>.</summary>
    /// <param name="project">The current project.</param>
    /// <param name="id">The exchange id, or <see langword="null"/>.</param>
    /// <returns>The exchange, or <see langword="null"/>.</returns>
    public static OccupationExchange? Exchange(ProjectModel project, OccupationExchangeId? id) =>
        id is { } value ? project.Find(value) : null;

    /// <summary>Formats an exchange name, or an em dash when it is missing/unknown.</summary>
    /// <param name="project">The current project.</param>
    /// <param name="id">The exchange id, or <see langword="null"/>.</param>
    /// <returns>The exchange name, or <c>—</c>.</returns>
    public static string ExchangeName(ProjectModel project, OccupationExchangeId? id) =>
        Exchange(project, id)?.Name ?? "—";

    /// <summary>
    /// Gets the derived exchange charge delta <c>target − source</c>.
    /// </summary>
    /// <param name="project">The current project.</param>
    /// <param name="id">The exchange id, or <see langword="null"/>.</param>
    /// <returns>The delta in elementary units, or <see langword="null"/>.</returns>
    public static double? Delta(ProjectModel project, OccupationExchangeId? id)
    {
        if (Exchange(project, id) is not { } exchange)
        {
            return null;
        }

        var source = project.Find(exchange.SourceParticleId);
        var target = project.Find(exchange.TargetParticleId);
        return source is null || target is null ? null : target.Charge.Value - source.Charge.Value;
    }

    /// <summary>Formats a delta with a sign and unit, or an em dash.</summary>
    /// <param name="delta">The delta, or <see langword="null"/>.</param>
    /// <returns>The invariant text.</returns>
    public static string DeltaText(double? delta) =>
        delta is { } value ? LatticeText.FormatDelta(value) : "—";

    /// <summary>
    /// Formats the required compensation ratio from the two authored exchange deltas.
    /// </summary>
    /// <param name="primaryDelta">The primary delta, or <see langword="null"/>.</param>
    /// <param name="dependentDelta">The dependent delta, or <see langword="null"/>.</param>
    /// <param name="compensation">Whether compensation is enabled.</param>
    /// <returns>
    /// "Not compensated (primary Δq …)" when off, a dependent-per-primary ratio when valid, or <c>—</c> when the
    /// pair cannot compensate.
    /// </returns>
    public static string RatioText(double? primaryDelta, double? dependentDelta, bool compensation)
    {
        if (!compensation)
        {
            return primaryDelta is { } primary
                ? string.Create(
                    CultureInfo.InvariantCulture,
                    $"Not compensated (primary Δq {LatticeText.FormatDelta(primary)})")
                : "Not compensated";
        }

        if (primaryDelta is not { } p ||
            dependentDelta is not { } d ||
            p == 0.0 ||
            d == 0.0 ||
            Math.Sign(p) == Math.Sign(d))
        {
            return "—";
        }

        var ratio = -p / d;
        var text = ratio >= 1.0
            ? string.Create(CultureInfo.InvariantCulture, $"1 primary : {ratio:0.###} dependent")
            : string.Create(CultureInfo.InvariantCulture, $"{1.0 / ratio:0.###} primary : 1 dependent");
        return string.Create(CultureInfo.InvariantCulture, $"Dependent per primary: {ratio:0.###} ({text})");
    }

    /// <summary>Formats an effective fraction as an invariant percentage.</summary>
    /// <param name="fraction">The fraction.</param>
    /// <returns>The percentage text.</returns>
    public static string EffectiveFractionText(double fraction) =>
        string.Create(CultureInfo.InvariantCulture, $"{fraction * 100.0:0.###} %");
}
