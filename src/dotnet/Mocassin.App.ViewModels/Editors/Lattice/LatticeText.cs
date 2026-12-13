// SPDX-License-Identifier: MIT

using System.Globalization;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Particles;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Lattice;

/// <summary>
/// Formats lattice particles with the symbol, name, and explicit charge used by the tables and pickers.
/// </summary>
internal static class LatticeText
{
    /// <summary>
    /// Formats one particle reference.
    /// </summary>
    /// <param name="project">The current project.</param>
    /// <param name="id">The particle id.</param>
    /// <returns>The symbol, name, and charge text.</returns>
    public static string Particle(ProjectModel project, ParticleId id)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (id == ParticleId.Void)
        {
            return "∅ (Void, 0)";
        }

        var particle = project.Find(id);
        return particle is null
            ? string.Create(CultureInfo.InvariantCulture, $"Unknown ({id.Value:D})")
            : string.Create(
                CultureInfo.InvariantCulture,
                $"{particle.Symbol} ({particle.Name}, {FormatCharge(particle.Charge.Value)} e)");
    }

    /// <summary>
    /// Formats a charge with an explicit sign except for zero.
    /// </summary>
    /// <param name="charge">The charge in elementary units.</param>
    /// <returns>The invariant charge text.</returns>
    public static string FormatCharge(double charge) =>
        charge.ToString("+0.###;-0.###;0", CultureInfo.InvariantCulture);

    /// <summary>
    /// Formats an elementary-charge delta with an explicit sign and an <c>e</c> unit.
    /// </summary>
    /// <param name="delta">The charge delta.</param>
    /// <returns>The invariant delta text.</returns>
    public static string FormatDelta(double delta) =>
        delta.ToString("+0.###;-0.###;0", CultureInfo.InvariantCulture) + " e";

    /// <summary>
    /// Gets the particle charge, or <see langword="null"/> when the particle is unknown.
    /// </summary>
    /// <param name="project">The current project.</param>
    /// <param name="id">The particle id.</param>
    /// <returns>The charge in elementary units, or <see langword="null"/>.</returns>
    public static double? ChargeOf(ProjectModel project, ParticleId id) =>
        project.Find(id)?.Charge.Value;

    /// <summary>
    /// Gets a particle or the implicit void particle.
    /// </summary>
    /// <param name="project">The current project.</param>
    /// <param name="id">The particle id.</param>
    /// <returns>The particle, or <see langword="null"/>.</returns>
    public static Particle? Find(ProjectModel project, ParticleId id) => project.Find(id);
}
