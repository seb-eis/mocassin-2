// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Results.Context;
using Mocassin.Results.Packages;

namespace Mocassin.Results.Evaluation;

/// <summary>Counts every lattice particle index, including void.</summary>
public sealed class ParticleCountEvaluation : JobEvaluation<ParticleCountResult>
{
    /// <summary>Initializes the particle-count evaluation.</summary>
    public ParticleCountEvaluation(ResultPackage package, JobQuery query, EvaluationOptions? options = null)
        : base(package, query, options)
    {
    }

    /// <inheritdoc />
    protected override ParticleCountResult Evaluate(JobContext job)
    {
        var state = EvaluationPhysics.RequirePrimaryState(job);
        var counts = new long[job.Model.ParticleCount];
        foreach (var particle in state.Lattice.Span)
        {
            counts[particle]++;
        }

        var entries = ImmutableArray.CreateBuilder<ParticleCountEntry>(counts.Length);
        long total = 0;
        for (var particle = 0; particle < counts.Length; particle++)
        {
            total += counts[particle];
            entries.Add(new ParticleCountEntry(
                particle,
                job.Model.ParticleSymbols[particle],
                job.Model.ParticleCharges[particle],
                job.Model.ParticleVacancyFlags[particle],
                counts[particle]));
        }

        return new ParticleCountResult(job.Info.JobId, entries.ToImmutable(), total);
    }
}
