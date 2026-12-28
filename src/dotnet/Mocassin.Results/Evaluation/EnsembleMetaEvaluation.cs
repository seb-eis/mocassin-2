// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Results.Context;
using Mocassin.Results.Packages;

namespace Mocassin.Results.Evaluation;

/// <summary>Reports lattice and tracked ensemble densities per species.</summary>
public sealed class EnsembleMetaEvaluation : JobEvaluation<EnsembleMetaResult>
{
    /// <summary>Initializes the ensemble-meta evaluation.</summary>
    public EnsembleMetaEvaluation(ResultPackage package, JobQuery query, EvaluationOptions? options = null)
        : base(package, query, options)
    {
    }

    /// <inheritdoc />
    protected override EnsembleMetaResult Evaluate(JobContext job)
    {
        var state = EvaluationPhysics.RequirePrimaryState(job);
        var tracked = EvaluationPhysics.BuildTracked(job);
        var latticeCounts = new long[job.Model.ParticleCount];
        foreach (var particle in state.Lattice.Span)
        {
            latticeCounts[particle]++;
        }

        var volume = job.Geometry.SupercellVolumeM3;
        var selected = EvaluationPhysics.SelectedSpecies(job, tracked, Options);
        var entries = ImmutableArray.CreateBuilder<EnsembleMetaEntry>(selected.Count);
        foreach (var particle in selected)
        {
            entries.Add(new EnsembleMetaEntry(
                particle,
                job.Model.ParticleSymbols[particle],
                job.Model.ParticleCharges[particle],
                job.Model.ParticleVacancyFlags[particle],
                latticeCounts[particle],
                EvaluationPhysics.Density(latticeCounts[particle], volume),
                tracked.Counts[particle],
                EvaluationPhysics.Density(tracked.Counts[particle], volume)));
        }

        return new EnsembleMetaResult(
            job.Info.JobId,
            EvaluationPhysics.NormalizeZero(volume),
            state.Lattice.Length,
            entries.ToImmutable());
    }
}
