// SPDX-License-Identifier: MIT

using FsCheck.Xunit;
using Mocassin.Results.Evaluation;
using Mocassin.Results.Packages;
using Mocassin.Results.Tests.Evaluation.TestSupport;
using Mocassin.Results.Tests.Packages.TestSupport;

namespace Mocassin.Results.Tests.Evaluation;

/// <summary>
/// Verifies full symmetric correlation and Onsager matrices and their guards.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class CorrelationOnsagerTests
{
    private const double kb = 1.380649e-23;

    [Fact]
    public async Task CorrelationAndOnsagerMatchOrderedPairAnalyticValues()
    {
        using var temp = new TemporaryDirectory();
        const double time = 2.0;
        const double temperature = 1000.0;
        var p = -1;
        var q = -1;
        await using var sample = await EvaluationSample.CreateAsync(
            temp.Path,
            (doc, model, info) =>
            {
                var carriers = Enumerable.Range(1, model.ParticleCount - 1)
                    .Where(index => !model.ParticleVacancyFlags[index] && model.ParticleCharges[index] != 0)
                    .Take(2)
                    .ToArray();
                p = carriers[0];
                q = carriers[1];
                EvaluationStateBuilder.SetParticles(
                    doc,
                    model,
                    info,
                    [
                        (p, new Vector3D(0.3, 0, 0), 1),
                        (p, new Vector3D(-0.1, 0.1, 0), 2),
                        (q, new Vector3D(0, 0.2, 0), 3),
                    ]);
            },
            temperatureK: temperature,
            simulatedTimeS: time);
        var d1 = EvaluationStateBuilder.ToCartesian(sample.Model, new Vector3D(0.3, 0, 0)) * 1e-10;
        var d2 = EvaluationStateBuilder.ToCartesian(sample.Model, new Vector3D(-0.1, 0.1, 0)) * 1e-10;
        var d3 = EvaluationStateBuilder.ToCartesian(sample.Model, new Vector3D(0, 0.2, 0)) * 1e-10;
        var selfP = Vector3D.Dot(d1, d1) + Vector3D.Dot(d2, d2);
        var distinctP = 2 * Vector3D.Dot(d1, d2);
        var sumP = d1 + d2;
        var selfQ = Vector3D.Dot(d3, d3);
        var cross = Vector3D.Dot(sumP, d3);

        var correlation = Assert.Single(await new CorrelationEvaluation(sample.Package, JobQuery.All).RunAsync());
        Assert.Equal(2, correlation.Ensembles.Length);
        var ip = IndexOf(correlation.Ensembles, p);
        var iq = IndexOf(correlation.Ensembles, q);
        Assert.Equal(2, correlation.Ensembles[ip].TrackedCount);
        Assert.Equal(1, correlation.Ensembles[iq].TrackedCount);
        Assert.Equal(selfP, correlation.SelfSquaredSumsM2[ip]!.Value, 15);
        Assert.Equal(selfP / 2, correlation.SelfMeansM2[ip]!.Value, 15);
        Assert.Equal(selfQ, correlation.SelfSquaredSumsM2[iq]!.Value, 15);
        Assert.Equal(selfQ, correlation.SelfMeansM2[iq]!.Value, 15);
        Assert.Equal(distinctP, correlation.PairSumsM2[ip][ip]!.Value, 15);
        Assert.Equal(distinctP / (2.0 * 1.0), correlation.PairMeansM2[ip][ip]!.Value, 15);
        Assert.Equal(cross, correlation.PairSumsM2[ip][iq]!.Value, 15);
        Assert.Equal(cross, correlation.PairSumsM2[iq][ip]!.Value, 15);
        Assert.Equal(cross / (2.0 * 1.0), correlation.PairMeansM2[ip][iq]!.Value, 15);
        Assert.Equal(cross / (2.0 * 1.0), correlation.PairMeansM2[iq][ip]!.Value, 15);
        Assert.Null(correlation.PairMeansM2[iq][iq]);
        Assert.Equal(correlation.PairSumsM2[ip][iq], correlation.PairSumsM2[iq][ip]);
        Assert.Equal(correlation.PairMeansM2[ip][iq], correlation.PairMeansM2[iq][ip]);

        var onsager = Assert.Single(await new OnsagerEvaluation(sample.Package, JobQuery.All).RunAsync());
        var volume = sample.Context.Geometry.SupercellVolumeM3!.Value;
        var denominator = 6.0 * time * volume * kb * temperature;
        Assert.Equal(2, onsager.L.Length);
        Assert.Equal(Vector3D.Dot(sumP, sumP) / denominator, onsager.L[ip][ip]!.Value, 15);
        Assert.Equal(selfQ / denominator, onsager.L[iq][iq]!.Value, 15);
        Assert.True(
            Math.Abs(onsager.L[ip][iq]!.Value - cross / denominator) <= Math.Abs(cross / denominator) * 1e-12,
            $"cross={cross:R} denom={denominator:R} L={onsager.L[ip][iq]!.Value:R} expected={cross / denominator:R}");
        Assert.Equal(onsager.L[ip][iq], onsager.L[iq][ip]);
        Assert.True(onsager.L[ip][ip] >= 0);
    }

    [Fact]
    public async Task OnsagerGuardsTimeVolumeAndKeepsEmptyOrCancellingEnsembles()
    {
        using var temp = new TemporaryDirectory();
        await using var sample = await EvaluationSample.CreateAsync(
            temp.Path,
            (doc, model, info) =>
            {
                var carrier = Enumerable.Range(1, model.ParticleCount - 1)
                    .First(index => !model.ParticleVacancyFlags[index] && model.ParticleCharges[index] != 0);
                EvaluationStateBuilder.SetParticles(
                    doc,
                    model,
                    info,
                    [
                        (carrier, new Vector3D(0.2, 0, 0), 1),
                        (carrier, new Vector3D(-0.2, 0, 0), 2),
                    ]);
            },
            simulatedTimeS: 0.0);
        var correlation = Assert.Single(await new CorrelationEvaluation(sample.Package, JobQuery.All).RunAsync());
        Assert.Single(correlation.Ensembles);
        Assert.Equal(0, correlation.PairSumsM2[0][0]!.Value, 15);
        var onsager = Assert.Single(await new OnsagerEvaluation(sample.Package, JobQuery.All).RunAsync());
        Assert.Single(onsager.L);
        Assert.Null(onsager.L[0][0]);

        using var immobileTemp = new TemporaryDirectory();
        await using var immobile = await EvaluationSample.CreateAsync(
            immobileTemp.Path,
            simulatedTimeS: 2.0);
        var selected = Enumerable.Range(1, immobile.Model.ParticleCount - 1)
            .Where(index => !immobile.Model.ParticleVacancyFlags[index])
            .ToArray();
        var yielded = Assert.Single(await new OnsagerEvaluation(immobile.Package, JobQuery.All, new EvaluationOptions
        {
            YieldImmobile = true,
        }).RunAsync());
        Assert.Equal(selected.Length, yielded.L.Length);
        Assert.All(yielded.L, row => Assert.All(row, static value =>
        {
            Assert.NotNull(value);
            Assert.Equal(0, value!.Value, 15);
        }));
        var defaultResult = Assert.Single(await new OnsagerEvaluation(immobile.Package, JobQuery.All).RunAsync());
        Assert.Empty(defaultResult.L);
    }

    [Property(MaxTest = 50)]
    public bool OnsagerMatrixIsSymmetricForGeneratedCumulativeSums(
        int ax, int ay, int az, int bx, int by, int bz, int crossRaw)
    {
        double Coordinate(int raw) => Math.Clamp(raw, -1000, 1000) / 100.0;
        var cross = new double[2, 2];
        var value = Math.Clamp(crossRaw, -100000, 100000) / 100.0;
        cross[0, 1] = value;
        cross[1, 0] = value;
        var data = new CorrelationMathData
        {
            Particles = [1, 2],
            Counts = [1, 1],
            Sums = [new Vector3D(Coordinate(ax), Coordinate(ay), Coordinate(az)),
                new Vector3D(Coordinate(bx), Coordinate(by), Coordinate(bz))],
            SelfSquared = [1.0, 1.0],
            Distinct = [0.0, 0.0],
            Cross = cross,
        };
        var matrix = OnsagerEvaluation.BuildMatrix(data, 2.0, 1000.0, 1.0);
        return matrix.Length == 2 &&
               matrix[0].Length == 2 &&
               matrix[1].Length == 2 &&
               matrix[0][0] >= 0 && matrix[1][1] >= 0 &&
               matrix[0][1] == matrix[1][0] &&
               matrix[0][0] is not null && matrix[1][1] is not null && matrix[0][1] is not null;
    }

    private static int IndexOf(IReadOnlyList<CorrelationEnsemble> ensembles, int particle)
    {
        for (var index = 0; index < ensembles.Count; index++)
        {
            if (ensembles[index].ParticleIndex == particle)
            {
                return index;
            }
        }

        throw new InvalidOperationException($"Particle {particle} is not present.");
    }
}
