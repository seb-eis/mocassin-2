// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Results.Context;
using Mocassin.Results.Packages;

namespace Mocassin.Results.Evaluation;

/// <summary>Origin-based ensemble displacement.</summary>
public sealed class DisplacementEvaluation : JobEvaluation<DisplacementResult>
{
    /// <summary>Initializes the displacement evaluation.</summary>
    public DisplacementEvaluation(ResultPackage package, JobQuery query, EvaluationOptions? options = null)
        : base(package, query, options)
    {
    }

    /// <inheritdoc />
    protected override DisplacementResult Evaluate(JobContext job)
    {
        var tracked = EvaluationPhysics.BuildTracked(job);
        var selected = EvaluationPhysics.SelectedSpecies(job, tracked, Options);
        var species = ImmutableArray.CreateBuilder<EnsembleDisplacementEntry>(selected.Count);
        foreach (var particle in selected)
        {
            species.Add(CreateEntry(
                job,
                EvaluationPhysics.SpeciesEnsemble(particle),
                particle,
                tracked.Counts[particle],
                tracked.Sums[particle],
                tracked.RadialSums[particle]));
        }

        var total = CreateEntry(
            job,
            "total",
            null,
            tracked.TotalCount,
            tracked.TotalSum,
            tracked.TotalRadialSum);
        return new DisplacementResult(job.Info.JobId, species.ToImmutable(), total);
    }

    private static EnsembleDisplacementEntry CreateEntry(
        JobContext job,
        string ensemble,
        int? particle,
        int count,
        Vector3D sum,
        double radialSum)
    {
        var hasCount = count > 0;
        return new EnsembleDisplacementEntry(
            ensemble,
            particle,
            particle is { } p ? job.Model.ParticleSymbols[p] : null,
            particle is { } q ? job.Model.ParticleCharges[q] : null,
            particle is { } r ? job.Model.ParticleVacancyFlags[r] : null,
            count,
            hasCount ? EvaluationPhysics.SafeVector(sum) : null,
            hasCount ? EvaluationPhysics.NormalizeZero(radialSum) : null,
            hasCount ? EvaluationPhysics.SafeMultiply(sum, count) : null,
            hasCount ? EvaluationPhysics.NormalizeZero(radialSum / count) : null);
    }
}
