// SPDX-License-Identifier: MIT

namespace Mocassin.Cli.Evaluate;

/// <summary>Column lists and quantity-unit table for the wide evaluation row contract.</summary>
internal static class EvaluationRowSchema
{
    public static readonly string[] JsonColumns =
    [
        "jobId", "collection", "config", "particle", "direction", "value", "unit", "kind",
        "temperatureK", "electricFieldVm", "status", "ensemble", "particleSymbol", "charge",
        "vacancy", "tracker", "transition", "site", "position", "cellA", "cellB", "cellC",
        "targetParticle", "targetSymbol", "pairI", "pairJ", "histogram", "bin", "energyEv",
        "energyEvPerCell", "shell", "distanceAngstrom", "variant", "quantity",
    ];

    public static readonly string[] CsvColumns =
    [
        "job", "collection", "config", "particle", "direction", "value", "unit", "kind",
        "temperature_k", "electric_field_vm", "status", "ensemble", "particle_symbol", "charge",
        "vacancy", "tracker", "transition", "site", "position", "cell_a", "cell_b", "cell_c",
        "target_particle", "target_symbol", "pair_i", "pair_j", "histogram", "bin", "energy_ev",
        "energy_ev_per_cell", "shell", "distance_angstrom", "variant", "quantity",
    ];

    public static readonly Dictionary<string, string> Units = new(StringComparer.Ordinal)
    {
        ["count"] = "1",
        ["cell_count_a"] = "1",
        ["cell_count_b"] = "1",
        ["cell_count_c"] = "1",
        ["unit_cell_count"] = "1",
        ["position_count"] = "1",
        ["unit_cell_volume"] = "m³",
        ["supercell_volume"] = "m³",
        ["temperature"] = "K",
        ["electric_field"] = "V/m",
        ["electric_field_direction"] = "1",
        ["simulated_time"] = "s",
        ["lattice_count"] = "1",
        ["lattice_density"] = "m^-3",
        ["tracked_count"] = "1",
        ["tracked_density"] = "m^-3",
        ["total_particles"] = "1",
        ["volume"] = "m³",
        ["sum"] = "m",
        ["radial_sum"] = "m",
        ["mean"] = "m",
        ["mean_radial"] = "m",
        ["squared_sum"] = "m²",
        ["radial_squared_sum"] = "m²",
        ["mean_squared"] = "m²",
        ["mean_radial_squared"] = "m²",
        ["msd"] = "m²",
        ["diffusion"] = "m²/s",
        ["density"] = "m^-3",
        ["mobility"] = "m²/(V·s)",
        ["conductivity"] = "S/m",
        ["d_sigma"] = "m²/s",
        ["haven_ratio"] = "1",
        ["sigma_norm"] = "S/m",
        ["migration_rate"] = "Hz",
        ["displacement"] = "m",
        ["radial_displacement"] = "m",
        ["mean_displacement"] = "m",
        ["conductivity_contribution"] = "S/m",
        ["self_squared_sum"] = "m²",
        ["self_mean"] = "m²",
        ["pair_sum"] = "m²",
        ["pair_mean"] = "m²",
        ["onsager_L"] = "1/(J·m·s)",
        ["fractional_displacement"] = "1",
        ["velocity"] = "m/s",
        ["speed"] = "m/s",
        ["accepted_count"] = "1",
        ["attempt_count"] = "1",
        ["estimated_jump_count"] = "1",
        ["migration_rate_accepted"] = "Hz",
        ["migration_rate_estimated"] = "Hz",
        ["histogram_min_ev"] = "eV",
        ["histogram_max_ev"] = "eV",
        ["histogram_bin_width_ev"] = "eV",
        ["histogram_length"] = "1",
        ["histogram_underflow"] = "1",
        ["histogram_overflow"] = "1",
        ["histogram_bin_count"] = "1",
        ["center_count"] = "1",
        ["coordination_number"] = "1",
        ["coordination_species_count"] = "1",
        ["shell_distance"] = "Å",
        ["shell_count"] = "1",
        ["shell_species_count"] = "1",
        ["alpha_samples"] = "1",
        ["free_energy"] = "eV/cell",
        ["mean_energy"] = "eV/cell",
        ["entropy"] = "eV/K/cell",
        ["log_dos_per_cell"] = "1",
    };
}
