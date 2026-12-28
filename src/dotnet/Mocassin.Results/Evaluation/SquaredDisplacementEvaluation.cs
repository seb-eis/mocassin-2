// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Results.Context;
using Mocassin.Results.Packages;

namespace Mocassin.Results.Evaluation;

/// <summary>Origin-based squared displacement and mean squared displacement.</summary>
public sealed class SquaredDisplacementEvaluation : JobEvaluation<SquaredDisplacementResult>
{
    /// <summary>Initializes the squared-displacement/MSD evaluation.</summary>
    public SquaredDisplacementEvaluation(ResultPackage package, JobQuery query, EvaluationOptions? options = null)
        : base(package, query, options)
    {
    }

    /// <inheritdoc />
    protected override SquaredDisplacementResult Evaluate(JobContext job)
    {
        var tracked = EvaluationPhysics.BuildTracked(job);
        var selected = EvaluationPhysics.SelectedSpecies(job, tracked, Options);
        var species = ImmutableArray.CreateBuilder<SquaredDisplacementEntry>(selected.Count);
        foreach (var particle in selected)
        {
            species.Add(CreateEntry(
                job,
                EvaluationPhysics.SpeciesEnsemble(particle),
                particle,
                tracked.Counts[particle],
                tracked.SquaredSums[particle],
                tracked.RadialSquaredSums[particle]));
        }

        var total = CreateEntry(
            job,
            "total",
            null,
            tracked.TotalCount,
            tracked.TotalSquaredSum,
            tracked.TotalRadialSquaredSum);
        return new SquaredDisplacementResult(job.Info.JobId, species.ToImmutable(), total);
    }

    internal static SquaredDisplacementEntry CreateEntry(
        JobContext job,
        string ensemble,
        int? particle,
        int count,
        Vector3D squaredSum,
        double radialSquaredSum)
    {
        var hasCount = count > 0;
        return new SquaredDisplacementEntry(
            ensemble,
            particle,
            particle is { } p ? job.Model.ParticleSymbols[p] : null,
            particle is { } q ? job.Model.ParticleCharges[q] : null,
            particle is { } r ? job.Model.ParticleVacancyFlags[r] : null,
            count,
            hasCount ? EvaluationPhysics.SafeVector(squaredSum) : null,
            hasCount ? EvaluationPhysics.NormalizeZero(radialSquaredSum) : null,
            hasCount ? EvaluationPhysics.SafeMultiply(squaredSum, count) : null,
            hasCount ? EvaluationPhysics.NormalizeZero(radialSquaredSum / count) : null);
    }
}
