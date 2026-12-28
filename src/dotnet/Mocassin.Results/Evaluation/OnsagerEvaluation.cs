// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Results.Context;
using Mocassin.Results.Packages;

namespace Mocassin.Results.Evaluation;

/// <summary>Full symmetric Kubo-Green Onsager matrix over mobile-tracker ensembles.</summary>
public sealed class OnsagerEvaluation : JobEvaluation<OnsagerResult>
{
    /// <summary>Initializes the Onsager evaluation.</summary>
    public OnsagerEvaluation(ResultPackage package, JobQuery query, EvaluationOptions? options = null)
        : base(package, query, options)
    {
    }

    /// <inheritdoc />
    protected override OnsagerResult Evaluate(JobContext job)
    {
        var tracked = EvaluationPhysics.BuildTracked(job);
        var state = EvaluationPhysics.RequirePrimaryState(job);
        var selected = EvaluationPhysics.SelectedSpecies(job, tracked, Options);
        var data = CorrelationMath.Build(job, tracked, selected);
        var count = selected.Count;
        var time = state.Metadata.SimulatedTimeS;
        var temperature = state.Metadata.TemperatureK;
        var volume = job.Geometry.SupercellVolumeM3;
        var valid = double.IsFinite(time) && time > 0 &&
                    double.IsFinite(temperature) && temperature > 0 &&
                    volume is { } v && v > 0 && double.IsFinite(v);
        var matrix = BuildMatrix(data, time, temperature, volume);
        var ensembles = ImmutableArray.CreateBuilder<CorrelationEnsemble>(count);
        for (var index = 0; index < count; index++)
        {
            var particle = data.Particles[index];
            ensembles.Add(new CorrelationEnsemble(
                particle,
                job.Model.ParticleSymbols[particle],
                job.Model.ParticleCharges[particle],
                job.Model.ParticleVacancyFlags[particle],
                data.Counts[index]));
        }

        return new OnsagerResult(job.Info.JobId, ensembles.ToImmutable(), matrix);
    }

    internal static ImmutableArray<ImmutableArray<double?>> BuildMatrix(
        CorrelationMathData data,
        double time,
        double temperature,
        double? volume)
    {
        var count = data.Particles.Length;
        var valid = double.IsFinite(time) && time > 0 &&
                    double.IsFinite(temperature) && temperature > 0 &&
                    volume is { } v && v > 0 && double.IsFinite(v);
        var denominator = valid
            ? 6.0 * time * volume!.Value * EvaluationPhysics.BoltzmannJPerK * temperature
            : 0.0;
        if (!valid || !double.IsFinite(denominator) || denominator <= 0)
        {
            valid = false;
            denominator = 0.0;
        }

        var values = new double?[count, count];
        for (var i = 0; i < count; i++)
        {
            values[i, i] = valid
                ? EvaluationPhysics.SafeDivide(Vector3D.Dot(data.Sums[i], data.Sums[i]), denominator)
                : null;
            for (var j = i + 1; j < count; j++)
            {
                var value = valid ? EvaluationPhysics.SafeDivide(data.Cross[i, j], denominator) : null;
                values[i, j] = value;
                values[j, i] = value;
            }
        }

        var matrix = ImmutableArray.CreateBuilder<ImmutableArray<double?>>(count);
        for (var i = 0; i < count; i++)
        {
            var row = ImmutableArray.CreateBuilder<double?>(count);
            for (var j = 0; j < count; j++)
            {
                row.Add(values[i, j]);
            }

            matrix.Add(row.ToImmutable());
        }

        return matrix.ToImmutable();
    }
}
