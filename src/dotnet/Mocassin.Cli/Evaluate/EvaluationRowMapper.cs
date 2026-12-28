// SPDX-License-Identifier: MIT

using Mocassin.Results.Context;
using Mocassin.Results.Evaluation;
using Mocassin.Results.Packages;
using Mocassin.Results.Store;

namespace Mocassin.Cli.Evaluate;

/// <summary>Builds the complete wide row set for all 14 evaluation queries.</summary>
internal static partial class EvaluationRowMapper
{

    public static (IReadOnlyList<EvaluationRow> Rows, IReadOnlyDictionary<string, string> Units) Map(
        string query,
        JobInfo job,
        ParameterizedModel model,
        object result)
    {
        var rows = new List<EvaluationRow>();
        var units = new SortedDictionary<string, string>(StringComparer.Ordinal);
        switch (query)
        {
            case "particle-count":
                MapParticleCount(rows, units, job, model, (ParticleCountResult)result);
                break;
            case "lattice-meta":
                MapLatticeMeta(rows, units, job, (LatticeMetaResult)result);
                break;
            case "ensemble-meta":
                MapEnsembleMeta(rows, units, job, model, (EnsembleMetaResult)result);
                break;
            case "displacement":
                MapDisplacement(rows, units, job, model, (DisplacementResult)result);
                break;
            case "msd":
                MapSquaredDisplacement(rows, units, job, model, (SquaredDisplacementResult)result);
                break;
            case "diffusion":
                MapDiffusion(rows, units, job, model, (DiffusionResult)result);
                break;
            case "mobility":
                MapMobility(rows, units, job, model, (MobilityResult)result);
                break;
            case "transition-mobility":
                MapTransitionMobility(rows, units, job, model, (TransitionMobilityResult)result);
                break;
            case "correlation":
                MapCorrelation(rows, units, job, model, (CorrelationResult)result);
                break;
            case "onsager":
                MapOnsager(rows, units, job, model, (OnsagerResult)result);
                break;
            case "static-tracking":
                MapStaticTracking(rows, units, job, model, (StaticTrackingResult)result);
                break;
            case "jump-statistics":
                MapJumpStatistics(rows, units, job, model, (JumpStatisticsResult)result);
                break;
            case "coordination":
                MapCoordination(rows, units, job, model, (CoordinationResult)result);
                break;
            case "mmcfe":
                MapMmcfe(rows, units, job, model, (MmcfeResult)result);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(query), query, "Unknown evaluation query.");
        }

        return (rows, units);
    }

    private static void MapParticleCount(
        List<EvaluationRow> rows,
        IDictionary<string, string> units,
        JobInfo job,
        ParameterizedModel model,
        ParticleCountResult result)
    {
        foreach (var entry in result.Particles)
        {
            var row = Add(rows, units, job, "count");
            SetSpecies(row, model, entry.ParticleIndex);
            row.Ensemble = $"species:{entry.ParticleIndex}";
            row.Value = entry.Count;
        }

        var total = Add(rows, units, job, "count");
        total.Ensemble = "total";
        total.Direction = "total";
        total.Value = result.Total;
    }

    private static void MapLatticeMeta(
        List<EvaluationRow> rows,
        IDictionary<string, string> units,
        JobInfo job,
        LatticeMetaResult result)
    {
        AddScalar(rows, units, job, "cell_count_a", "a", result.A);
        AddScalar(rows, units, job, "cell_count_b", "b", result.B);
        AddScalar(rows, units, job, "cell_count_c", "c", result.C);
        AddScalar(rows, units, job, "unit_cell_count", "total", result.UnitCellCount);
        AddScalar(rows, units, job, "position_count", "total", result.P);
        AddScalar(rows, units, job, "unit_cell_volume", "total", result.UnitCellVolumeM3);
        AddScalar(rows, units, job, "supercell_volume", "total", result.SupercellVolumeM3);
        AddScalar(rows, units, job, "temperature", "total", result.TemperatureK);
        AddScalar(rows, units, job, "electric_field", "total", result.ElectricFieldVm);
        AddVectorScalar(rows, units, job, "electric_field_direction", result.ElectricFieldDirection);
        AddScalar(rows, units, job, "simulated_time", "total", result.SimulatedTimeS);
    }

    private static void MapEnsembleMeta(
        List<EvaluationRow> rows,
        IDictionary<string, string> units,
        JobInfo job,
        ParameterizedModel model,
        EnsembleMetaResult result)
    {
        foreach (var entry in result.Species)
        {
            var ensemble = $"species:{entry.ParticleIndex}";
            AddSpeciesScalar(rows, units, job, model, entry.ParticleIndex, ensemble, "lattice_count", "total", entry.LatticeCount);
            AddSpeciesScalar(rows, units, job, model, entry.ParticleIndex, ensemble, "lattice_density", "total", entry.LatticeDensityM3);
            AddSpeciesScalar(rows, units, job, model, entry.ParticleIndex, ensemble, "tracked_count", "total", entry.TrackedCount);
            AddSpeciesScalar(rows, units, job, model, entry.ParticleIndex, ensemble, "tracked_density", "total", entry.TrackedDensityM3);
        }

        AddScalar(rows, units, job, "total_particles", "total", result.TotalParticles, ensemble: "total");
        AddScalar(rows, units, job, "volume", "total", result.VolumeM3, ensemble: "total");
    }

    private static void MapDisplacement(
        List<EvaluationRow> rows,
        IDictionary<string, string> units,
        JobInfo job,
        ParameterizedModel model,
        DisplacementResult result)
    {
        foreach (var entry in result.Species)
        {
            MapDisplacementEntry(rows, units, job, model, entry);
        }

        MapDisplacementEntry(rows, units, job, model, result.Total);
    }

    private static void MapDisplacementEntry(
        List<EvaluationRow> rows,
        IDictionary<string, string> units,
        JobInfo job,
        ParameterizedModel model,
        EnsembleDisplacementEntry entry)
    {
        AddEnsembleScalar(rows, units, job, model, entry, "tracked_count", "total", entry.N_s);
        AddEnsembleVector(rows, units, job, model, entry, "sum", entry.SumM);
        AddEnsembleScalar(rows, units, job, model, entry, "radial_sum", "radial", entry.RadialSumM);
        AddEnsembleVector(rows, units, job, model, entry, "mean", entry.MeanM);
        AddEnsembleScalar(rows, units, job, model, entry, "mean_radial", "radial", entry.MeanRadialM);
    }

    private static void MapSquaredDisplacement(
        List<EvaluationRow> rows,
        IDictionary<string, string> units,
        JobInfo job,
        ParameterizedModel model,
        SquaredDisplacementResult result)
    {
        foreach (var entry in result.Species)
        {
            MapSquaredEntry(rows, units, job, model, entry);
        }

        MapSquaredEntry(rows, units, job, model, result.Total);
    }

    private static void MapSquaredEntry(
        List<EvaluationRow> rows,
        IDictionary<string, string> units,
        JobInfo job,
        ParameterizedModel model,
        SquaredDisplacementEntry entry)
    {
        AddEnsembleScalar(rows, units, job, model, entry, "tracked_count", "total", entry.N_s);
        AddEnsembleVector(rows, units, job, model, entry, "squared_sum", entry.SquaredSumM2);
        AddEnsembleScalar(rows, units, job, model, entry, "radial_squared_sum", "radial", entry.RadialSquaredSumM2);
        AddEnsembleVector(rows, units, job, model, entry, "mean_squared", entry.MeanSquaredM2);
        AddEnsembleScalar(rows, units, job, model, entry, "mean_radial_squared", "radial", entry.MeanRadialSquaredM2);
    }

    private static void MapDiffusion(
        List<EvaluationRow> rows,
        IDictionary<string, string> units,
        JobInfo job,
        ParameterizedModel model,
        DiffusionResult result)
    {
        foreach (var entry in result.Species)
        {
            MapDiffusionEntry(rows, units, job, model, entry);
        }

        MapDiffusionEntry(rows, units, job, model, result.Total);
    }

    private static void MapDiffusionEntry(
        List<EvaluationRow> rows,
        IDictionary<string, string> units,
        JobInfo job,
        ParameterizedModel model,
        DiffusionEntry entry)
    {
        AddEnsembleScalar(rows, units, job, model, entry, "tracked_count", "total", entry.N_s);
        AddEnsembleValue(rows, units, job, model, entry, "msd", "x", entry.MsdX);
        AddEnsembleValue(rows, units, job, model, entry, "msd", "y", entry.MsdY);
        AddEnsembleValue(rows, units, job, model, entry, "msd", "z", entry.MsdZ);
        AddEnsembleValue(rows, units, job, model, entry, "msd", "total", entry.MsdTotal);
        AddEnsembleValue(rows, units, job, model, entry, "diffusion", "x", entry.Dx);
        AddEnsembleValue(rows, units, job, model, entry, "diffusion", "y", entry.Dy);
        AddEnsembleValue(rows, units, job, model, entry, "diffusion", "z", entry.Dz);
        AddEnsembleValue(rows, units, job, model, entry, "diffusion", "total", entry.DTracer);
    }

    private static void MapMobility(
        List<EvaluationRow> rows,
        IDictionary<string, string> units,
        JobInfo job,
        ParameterizedModel model,
        MobilityResult result)
    {
        foreach (var entry in result.Species)
        {
            MapMobilityEntry(rows, units, job, model, entry.Ensemble, entry.ParticleIndex, entry.Symbol, entry.Charge, entry.IsVacancy, entry);
        }

        MapMobilityEntry(rows, units, job, model, result.Total.Ensemble, result.Total.ParticleIndex, result.Total.Symbol, result.Total.Charge, result.Total.IsVacancy, result.Total);
    }

    private static void MapMobilityEntry(
        List<EvaluationRow> rows,
        IDictionary<string, string> units,
        JobInfo job,
        ParameterizedModel model,
        string ensemble,
        int? particle,
        string? symbol,
        double? charge,
        bool? vacancy,
        MobilityEntry entry)
    {
        AddMobilityRow(rows, units, job, "tracked_count", "total", entry.N_s, ensemble, particle, symbol, charge, vacancy);
        AddMobilityRow(rows, units, job, "density", "total", entry.DensityM3, ensemble, particle, symbol, charge, vacancy);
        AddMobilityRow(rows, units, job, "mobility", "field", entry.MobilityM2PerVs, ensemble, particle, symbol, charge, vacancy);
        AddMobilityRow(rows, units, job, "conductivity", "field", entry.ConductivitySPerM, ensemble, particle, symbol, charge, vacancy);
        AddMobilityRow(rows, units, job, "d_sigma", "total", entry.DSigmaM2PerS, ensemble, particle, symbol, charge, vacancy);
        AddMobilityRow(rows, units, job, "haven_ratio", "total", entry.HavenRatio, ensemble, particle, symbol, charge, vacancy);
        AddMobilityRow(rows, units, job, "sigma_norm", "field", entry.SigmaNormSPerM, ensemble, particle, symbol, charge, vacancy);
        AddMobilityRow(rows, units, job, "migration_rate", "total", entry.MigrationRateHz, ensemble, particle, symbol, charge, vacancy);
    }

    private static void AddMobilityRow(
        List<EvaluationRow> rows,
        IDictionary<string, string> units,
        JobInfo job,
        string quantity,
        string direction,
        double? value,
        string ensemble,
        int? particle,
        string? symbol,
        double? charge,
        bool? vacancy)
    {
        var row = Add(rows, units, job, quantity);
        row.Ensemble = ensemble;
        row.Particle = particle;
        row.ParticleSymbol = symbol;
        row.Charge = charge;
        row.Vacancy = vacancy;
        row.Direction = direction;
        row.Value = value;
    }

    private static void MapTransitionMobility(
        List<EvaluationRow> rows,
        IDictionary<string, string> units,
        JobInfo job,
        ParameterizedModel model,
        TransitionMobilityResult result)
    {
        foreach (var entry in result.Trackers)
        {
            var ensemble = $"species:{entry.ParticleIndex}";
            void AddValue(string quantity, string direction, double? value) =>
                AddTrackerRow(rows, units, job, model, quantity, direction, value, entry, ensemble);
            AddValue("tracked_count", "total", entry.N_s);
            AddTrackerVector(rows, units, job, model, "displacement", entry, ensemble, entry.DisplacementM);
            AddValue("radial_displacement", "radial", entry.RadialDisplacementM);
            AddTrackerVector(rows, units, job, model, "mean_displacement", entry, ensemble, entry.MeanDisplacementM);
            AddValue("mobility", "field", entry.MobilityM2PerVs);
            AddValue("conductivity_contribution", "field", entry.ConductivityContributionSPerM);
        }
    }

    private static void AddTrackerRow(
        List<EvaluationRow> rows,
        IDictionary<string, string> units,
        JobInfo job,
        ParameterizedModel model,
        string quantity,
        string direction,
        double? value,
        TransitionMobilityEntry entry,
        string ensemble)
    {
        var row = Add(rows, units, job, quantity);
        row.Ensemble = ensemble;
        row.Tracker = entry.GlobalTrackerIndex;
        row.Transition = entry.TransitionIndex;
        row.Particle = entry.ParticleIndex;
        SetSpecies(row, model, entry.ParticleIndex);
        row.Direction = direction;
        row.Value = value;
    }

    private static void AddTrackerVector(
        List<EvaluationRow> rows,
        IDictionary<string, string> units,
        JobInfo job,
        ParameterizedModel model,
        string quantity,
        TransitionMobilityEntry entry,
        string ensemble,
        Vector3D? vector)
    {
        AddTrackerRow(rows, units, job, model, quantity, "x", vector?.X, entry, ensemble);
        AddTrackerRow(rows, units, job, model, quantity, "y", vector?.Y, entry, ensemble);
        AddTrackerRow(rows, units, job, model, quantity, "z", vector?.Z, entry, ensemble);
    }

    private static void MapCorrelation(
        List<EvaluationRow> rows,
        IDictionary<string, string> units,
        JobInfo job,
        ParameterizedModel model,
        CorrelationResult result)
    {
        var ensembles = result.Ensembles;
        for (var i = 0; i < ensembles.Length; i++)
        {
            var self = ensembles[i];
            var selfRow = Add(rows, units, job, "self_squared_sum");
            selfRow.Ensemble = $"species:{self.ParticleIndex}";
            selfRow.PairI = self.ParticleIndex;
            selfRow.Direction = "self";
            selfRow.Value = result.SelfSquaredSumsM2[i];
            SetSpecies(selfRow, model, self.ParticleIndex);
            var selfMean = Add(rows, units, job, "self_mean");
            selfMean.Ensemble = $"species:{self.ParticleIndex}";
            selfMean.PairI = self.ParticleIndex;
            selfMean.Direction = "self";
            selfMean.Value = result.SelfMeansM2[i];
            SetSpecies(selfMean, model, self.ParticleIndex);

            for (var j = 0; j < ensembles.Length; j++)
            {
                var pairSum = Add(rows, units, job, "pair_sum");
                pairSum.Ensemble = $"species:{self.ParticleIndex}";
                pairSum.PairI = self.ParticleIndex;
                pairSum.PairJ = ensembles[j].ParticleIndex;
                pairSum.Direction = "total";
                pairSum.Value = result.PairSumsM2[i][j];
                var pairMean = Add(rows, units, job, "pair_mean");
                pairMean.Ensemble = $"species:{self.ParticleIndex}";
                pairMean.PairI = self.ParticleIndex;
                pairMean.PairJ = ensembles[j].ParticleIndex;
                pairMean.Direction = "total";
                pairMean.Value = result.PairMeansM2[i][j];
            }
        }
    }

    private static void MapOnsager(
        List<EvaluationRow> rows,
        IDictionary<string, string> units,
        JobInfo job,
        ParameterizedModel model,
        OnsagerResult result)
    {
        _ = model;
        for (var i = 0; i < result.Ensembles.Length; i++)
        {
            for (var j = 0; j < result.Ensembles.Length; j++)
            {
                var row = Add(rows, units, job, "onsager_L");
                row.Ensemble = $"species:{result.Ensembles[i].ParticleIndex}";
                row.PairI = result.Ensembles[i].ParticleIndex;
                row.PairJ = result.Ensembles[j].ParticleIndex;
                row.Direction = "total";
                row.Value = result.L[i][j];
            }
        }
    }

    private static void MapStaticTracking(
        List<EvaluationRow> rows,
        IDictionary<string, string> units,
        JobInfo job,
        ParameterizedModel model,
        StaticTrackingResult result)
    {
        foreach (var entry in result.Entries)
        {
            void AddValue(string quantity, string direction, double? value)
            {
                var row = Add(rows, units, job, quantity);
                row.Tracker = entry.TrackerIndex;
                row.CellA = entry.CellA;
                row.CellB = entry.CellB;
                row.CellC = entry.CellC;
                row.Position = entry.Position;
                SetSpecies(row, model, entry.ParticleIndex);
                row.Direction = direction;
                row.Value = NormalizeZero(value);
            }

            AddValue("fractional_displacement", "x", entry.FractionalDisplacement.X);
            AddValue("fractional_displacement", "y", entry.FractionalDisplacement.Y);
            AddValue("fractional_displacement", "z", entry.FractionalDisplacement.Z);
            AddValue("velocity", "x", entry.VelocityMps?.X);
            AddValue("velocity", "y", entry.VelocityMps?.Y);
            AddValue("velocity", "z", entry.VelocityMps?.Z);
            AddValue("speed", "radial", entry.SpeedMps);
        }
    }

    private static void MapCoordination(
        List<EvaluationRow> rows,
        IDictionary<string, string> units,
        JobInfo job,
        ParameterizedModel model,
        CoordinationResult result)
    {
        foreach (var center in result.Centers)
        {
            void AddValue(string quantity, double? value)
            {
                var row = Add(rows, units, job, quantity);
                row.Site = center.SiteIndex;
                row.Position = center.Position;
                row.CellA = center.CellA;
                row.CellB = center.CellB;
                row.CellC = center.CellC;
                row.Particle = center.CenterParticleIndex;
                SetSpecies(row, model, center.CenterParticleIndex);
                row.Direction = "total";
                row.Value = value;
            }

            AddValue("center_count", center.NumberOfCenters);
            AddValue("coordination_number", center.CoordinationNumber);
            foreach (var species in center.SpeciesCounts)
            {
                var row = Add(rows, units, job, "coordination_species_count");
                CopyCenter(row, center, model);
                row.TargetParticle = species.ParticleIndex;
                row.TargetSymbol = species.Symbol;
                row.Direction = "total";
                row.Value = species.Count;
            }

            foreach (var shell in center.Shells)
            {
                var distance = Add(rows, units, job, "shell_distance");
                CopyCenter(distance, center, model);
                distance.Shell = shell.ShellIndex;
                distance.DistanceAngstrom = shell.DistanceAngstrom;
                distance.Direction = "total";
                distance.Value = shell.DistanceAngstrom;
                var count = Add(rows, units, job, "shell_count");
                CopyCenter(count, center, model);
                count.Shell = shell.ShellIndex;
                count.DistanceAngstrom = shell.DistanceAngstrom;
                count.Direction = "total";
                count.Value = shell.CountPerCenter;
                foreach (var species in shell.SpeciesCounts)
                {
                    var row = Add(rows, units, job, "shell_species_count");
                    CopyCenter(row, center, model);
                    row.Shell = shell.ShellIndex;
                    row.DistanceAngstrom = shell.DistanceAngstrom;
                    row.TargetParticle = species.ParticleIndex;
                    row.TargetSymbol = species.Symbol;
                    row.Direction = "total";
                    row.Value = species.Count;
                }
            }
        }
    }

    private static void CopyCenter(EvaluationRow row, CoordinationEntry center, ParameterizedModel model)
    {
        row.Site = center.SiteIndex;
        row.Position = center.Position;
        row.CellA = center.CellA;
        row.CellB = center.CellB;
        row.CellC = center.CellC;
        row.Particle = center.CenterParticleIndex;
        SetSpecies(row, model, center.CenterParticleIndex);
    }

    private static void MapMmcfe(
        List<EvaluationRow> rows,
        IDictionary<string, string> units,
        JobInfo job,
        ParameterizedModel model,
        MmcfeResult result)
    {
        _ = model;
        foreach (var variant in result.Variants)
        {
            void AddVariant(string quantity, double? value, double? energyEvPerCell = null)
            {
                var row = Add(rows, units, job, quantity);
                row.Variant = variant.Variant;
                row.TemperatureK = variant.TemperatureK;
                row.Direction = "total";
                row.Value = NormalizeZero(value);
                row.EnergyEvPerCell = NormalizeZero(energyEvPerCell);
            }

            AddVariant("unit_cell_count", variant.UnitCellCount);
            AddVariant("alpha_samples", variant.AlphaSamples);
            AddVariant("free_energy", variant.FreeEnergyEvPerCell);
            AddVariant("mean_energy", variant.MeanEnergyEvPerCell);
            AddVariant("entropy", variant.EntropyEvPerKPerCell);
            foreach (var point in variant.EnergyCurve)
            {
                AddVariant("log_dos_per_cell", point.LogDensityOfStatesPerCell, point.EnergyEvPerCell);
            }
        }
    }

    private static double? NormalizeZero(double? value) =>
        value is { } number && number == 0.0 ? 0.0 : value;

    private static EvaluationRow Add(
        List<EvaluationRow> rows,
        IDictionary<string, string> units,
        JobInfo job,
        string quantity)
    {
        var row = new EvaluationRow
        {
            JobId = job.JobId,
            Collection = job.CollectionName,
            Config = job.ConfigName,
            Kind = job.Kind == Mocassin.Core.Model.Simulations.SimulationKind.Mmc ? "mmc" : "kmc",
            TemperatureK = job.TemperatureK,
            ElectricFieldVm = job.ElectricFieldVm,
            Status = job.Result is { } result ? ResultStatusValues.ToWire(result.Status) : null,
            Quantity = quantity,
            Unit = EvaluationRowSchema.Units[quantity],
        };
        rows.Add(row);
        units[quantity] = row.Unit;
        return row;
    }

    private static void AddScalar(
        List<EvaluationRow> rows,
        IDictionary<string, string> units,
        JobInfo job,
        string quantity,
        string direction,
        double? value,
        string? ensemble = null)
    {
        var row = Add(rows, units, job, quantity);
        row.Direction = direction;
        row.Value = value;
        row.Ensemble = ensemble;
    }

    private static void AddVectorScalar(
        List<EvaluationRow> rows,
        IDictionary<string, string> units,
        JobInfo job,
        string quantity,
        Vector3D vector)
    {
        AddScalar(rows, units, job, quantity, "x", vector.X);
        AddScalar(rows, units, job, quantity, "y", vector.Y);
        AddScalar(rows, units, job, quantity, "z", vector.Z);
    }

    private static void AddSpeciesScalar(
        List<EvaluationRow> rows,
        IDictionary<string, string> units,
        JobInfo job,
        ParameterizedModel model,
        int particle,
        string ensemble,
        string quantity,
        string direction,
        double? value)
    {
        var row = Add(rows, units, job, quantity);
        row.Ensemble = ensemble;
        SetSpecies(row, model, particle);
        row.Direction = direction;
        row.Value = value;
    }

    private static void AddEnsembleScalar(
        List<EvaluationRow> rows,
        IDictionary<string, string> units,
        JobInfo job,
        ParameterizedModel model,
        EnsembleDisplacementEntry entry,
        string quantity,
        string direction,
        double? value) =>
        AddEnsembleScalar(rows, units, job, model, entry.Ensemble, entry.ParticleIndex, quantity, direction, value);

    private static void AddEnsembleScalar(
        List<EvaluationRow> rows,
        IDictionary<string, string> units,
        JobInfo job,
        ParameterizedModel model,
        EnsembleDisplacementEntry entry,
        string quantity,
        string direction,
        long value) =>
        AddEnsembleScalar(rows, units, job, model, entry, quantity, direction, (double)value);

    private static void AddEnsembleVector(
        List<EvaluationRow> rows,
        IDictionary<string, string> units,
        JobInfo job,
        ParameterizedModel model,
        EnsembleDisplacementEntry entry,
        string quantity,
        Vector3D? vector)
    {
        AddEnsembleValue(rows, units, job, model, entry.Ensemble, entry.ParticleIndex, quantity, "x", vector?.X);
        AddEnsembleValue(rows, units, job, model, entry.Ensemble, entry.ParticleIndex, quantity, "y", vector?.Y);
        AddEnsembleValue(rows, units, job, model, entry.Ensemble, entry.ParticleIndex, quantity, "z", vector?.Z);
    }

    private static void AddEnsembleScalar(
        List<EvaluationRow> rows,
        IDictionary<string, string> units,
        JobInfo job,
        ParameterizedModel model,
        SquaredDisplacementEntry entry,
        string quantity,
        string direction,
        double? value) =>
        AddEnsembleScalar(rows, units, job, model, entry.Ensemble, entry.ParticleIndex, quantity, direction, value);

    private static void AddEnsembleScalar(
        List<EvaluationRow> rows,
        IDictionary<string, string> units,
        JobInfo job,
        ParameterizedModel model,
        SquaredDisplacementEntry entry,
        string quantity,
        string direction,
        long value) =>
        AddEnsembleScalar(rows, units, job, model, entry.Ensemble, entry.ParticleIndex, quantity, direction, (double)value);

    private static void AddEnsembleVector(
        List<EvaluationRow> rows,
        IDictionary<string, string> units,
        JobInfo job,
        ParameterizedModel model,
        SquaredDisplacementEntry entry,
        string quantity,
        Vector3D? vector)
    {
        AddEnsembleValue(rows, units, job, model, entry.Ensemble, entry.ParticleIndex, quantity, "x", vector?.X);
        AddEnsembleValue(rows, units, job, model, entry.Ensemble, entry.ParticleIndex, quantity, "y", vector?.Y);
        AddEnsembleValue(rows, units, job, model, entry.Ensemble, entry.ParticleIndex, quantity, "z", vector?.Z);
    }

    private static void AddEnsembleScalar(
        List<EvaluationRow> rows,
        IDictionary<string, string> units,
        JobInfo job,
        ParameterizedModel model,
        DiffusionEntry entry,
        string quantity,
        string direction,
        long value) =>
        AddEnsembleValue(rows, units, job, model, entry.Ensemble, entry.ParticleIndex, quantity, direction, (double)value);

    private static void AddEnsembleValue(
        List<EvaluationRow> rows,
        IDictionary<string, string> units,
        JobInfo job,
        ParameterizedModel model,
        DiffusionEntry entry,
        string quantity,
        string direction,
        double? value) =>
        AddEnsembleValue(rows, units, job, model, entry.Ensemble, entry.ParticleIndex, quantity, direction, value);

    private static void AddEnsembleScalar(
        List<EvaluationRow> rows,
        IDictionary<string, string> units,
        JobInfo job,
        ParameterizedModel model,
        string ensemble,
        int? particle,
        string quantity,
        string direction,
        double? value) =>
        AddEnsembleValue(rows, units, job, model, ensemble, particle, quantity, direction, value);

    private static void AddEnsembleValue(
        List<EvaluationRow> rows,
        IDictionary<string, string> units,
        JobInfo job,
        ParameterizedModel model,
        string ensemble,
        int? particle,
        string quantity,
        string direction,
        double? value)
    {
        var row = Add(rows, units, job, quantity);
        row.Ensemble = ensemble;
        if (particle is { } index)
        {
            SetSpecies(row, model, index);
        }

        row.Direction = direction;
        row.Value = value;
    }

    private static void SetSpecies(EvaluationRow row, ParameterizedModel model, int particle)
    {
        row.Particle = particle;
        if (particle >= 0 && particle < model.ParticleCount)
        {
            row.ParticleSymbol = model.ParticleSymbols[particle];
            row.Charge = model.ParticleCharges[particle];
            row.Vacancy = model.ParticleVacancyFlags[particle];
        }
    }
}
