// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Results.Context;
using Mocassin.Results.Packages;

namespace Mocassin.Results.Evaluation;

/// <summary>Origin-based cumulative MSD diffusion evaluation.</summary>
public sealed class DiffusionEvaluation : JobEvaluation<DiffusionResult>
{
    /// <summary>Initializes the diffusion evaluation.</summary>
    public DiffusionEvaluation(ResultPackage package, JobQuery query, EvaluationOptions? options = null)
        : base(package, query, options)
    {
    }

    /// <inheritdoc />
    protected override DiffusionResult Evaluate(JobContext job)
    {
        var tracked = EvaluationPhysics.BuildTracked(job);
        var state = EvaluationPhysics.RequirePrimaryState(job);
        var time = state.Metadata.SimulatedTimeS;
        var selected = EvaluationPhysics.SelectedSpecies(job, tracked, Options);
        var species = ImmutableArray.CreateBuilder<DiffusionEntry>(selected.Count);
        foreach (var particle in selected)
        {
            species.Add(CreateEntry(
                job,
                EvaluationPhysics.SpeciesEnsemble(particle),
                particle,
                tracked.Counts[particle],
                tracked.SquaredSums[particle],
                tracked.RadialSquaredSums[particle],
                time));
        }

        var total = CreateEntry(
            job,
            "total",
            null,
            tracked.TotalCount,
            tracked.TotalSquaredSum,
            tracked.TotalRadialSquaredSum,
            time);
        return new DiffusionResult(job.Info.JobId, species.ToImmutable(), total);
    }

    private static DiffusionEntry CreateEntry(
        JobContext job,
        string ensemble,
        int? particle,
        int count,
        Vector3D squaredSum,
        double radialSquaredSum,
        double time) =>
        Compute(
            ensemble,
            particle,
            particle is { } p ? job.Model.ParticleSymbols[p] : null,
            particle is { } q ? job.Model.ParticleCharges[q] : null,
            particle is { } r ? job.Model.ParticleVacancyFlags[r] : null,
            count,
            squaredSum,
            radialSquaredSum,
            time);

    internal static DiffusionEntry Compute(
        string ensemble,
        int? particle,
        string? symbol,
        double? charge,
        bool? isVacancy,
        int count,
        Vector3D squaredSum,
        double radialSquaredSum,
        double time)
    {
        var valid = count > 0 && double.IsFinite(time) && time > 0;
        double? msdX = valid ? EvaluationPhysics.NormalizeZero(squaredSum.X / count) : null;
        double? msdY = valid ? EvaluationPhysics.NormalizeZero(squaredSum.Y / count) : null;
        double? msdZ = valid ? EvaluationPhysics.NormalizeZero(squaredSum.Z / count) : null;
        double? msdTotal = valid ? EvaluationPhysics.NormalizeZero(radialSquaredSum / count) : null;
        return new DiffusionEntry(
            ensemble,
            particle,
            symbol,
            charge,
            isVacancy,
            count,
            msdX,
            msdY,
            msdZ,
            msdTotal,
            EvaluationPhysics.SafeDivide(msdX, 2 * time),
            EvaluationPhysics.SafeDivide(msdY, 2 * time),
            EvaluationPhysics.SafeDivide(msdZ, 2 * time),
            EvaluationPhysics.SafeDivide(msdTotal, 6 * time));
    }
}
