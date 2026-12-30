// SPDX-License-Identifier: MIT

using FsCheck.Xunit;
using Mocassin.Contracts.Packages;
using Mocassin.Contracts.State;
using Mocassin.Results.Evaluation;
using Mocassin.Results.Packages;
using Mocassin.Results.Tests.Evaluation.TestSupport;
using Mocassin.Results.Tests.Packages.TestSupport;

namespace Mocassin.Results.Tests.Evaluation;

/// <summary>
/// Verifies mobility, conductivity, Nernst-Einstein, Haven, sigma_norm, and migration formulas.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class TransportTests
{
    private const double elementaryCharge = 1.602176634e-19;
    private const double kb = 1.380649e-23;

    [Fact]
    public async Task SingleCarrierMatchesHandCalculatedTransportValues()
    {
        using var temp = new TemporaryDirectory();
        const double time = 2.0;
        const double field = 1000.0;
        const double temperature = 1000.0;
        await using var sample = await EvaluationSample.CreateAsync(
            temp.Path,
            (doc, model, info) =>
            {
                var carrier = Carrier(model, static charge => charge != 0);
                EvaluationStateBuilder.SetSingleParticle(doc, model, info, carrier, new Vector3D(0.5, 0, 0), 10);
                EvaluationStateBuilder.SetGlobalTrackers(
                    doc,
                    [(EvaluationStateBuilder.GlobalTrackerIndex(model, carrier), new Vector3D(0.5, 0, 0))]);
            },
            temperatureK: temperature,
            electricFieldVm: field,
            simulatedTimeS: time);
        var particleIndex = Carrier(sample.Model, static charge => charge != 0);
        var charge = sample.Model.ParticleCharges[particleIndex];
        var volume = sample.Context.Geometry.SupercellVolumeM3!.Value;
        var d = EvaluationStateBuilder.ToCartesian(sample.Model, new Vector3D(0.5, 0, 0)) * 1e-10;
        var density = 1.0 / volume;
        var mobility = d.X / (field * time);
        var conductivity = mobility * charge * density * elementaryCharge;
        var dSigma = conductivity * kb * temperature / (density * Math.Pow(charge * elementaryCharge, 2));
        var dTracer = (d.X * d.X + d.Y * d.Y + d.Z * d.Z) / (6 * time);
        var sigmaNorm = mobility * density * elementaryCharge;

        var result = Assert.Single(await new MobilityEvaluation(sample.Package, JobQuery.All).RunAsync());
        var species = result.Species.Single(entry => entry.ParticleIndex == particleIndex);
        Assert.Equal(1, species.N_s);
        AssertApproximately(density, species.DensityM3);
        AssertApproximately(mobility, species.MobilityM2PerVs);
        AssertApproximately(conductivity, species.ConductivitySPerM);
        AssertApproximately(dSigma, species.DSigmaM2PerS);
        AssertApproximately(dTracer / dSigma, species.HavenRatio);
        AssertApproximately(sigmaNorm, species.SigmaNormSPerM);
        AssertApproximately(10.0 / (time * 1.0), species.MigrationRateHz);
        Assert.Equal(conductivity, density * Math.Pow(charge * elementaryCharge, 2) * species.DSigmaM2PerS!.Value / (kb * temperature), 15);
        Assert.Equal(charge, species.Charge);
        Assert.Equal(sample.Model.ParticleSymbols[particleIndex], species.Symbol);

        AssertTotal(result.Total, 1, density, mobility, conductivity, dSigma, dTracer, sigmaNorm, 10.0 / time);
    }

    [Fact]
    public async Task MixedSignTotalSumsSignedContributionsAndUsesCarrierOnlyDensity()
    {
        using var temp = new TemporaryDirectory();
        var positive = -1;
        var negative = -1;
        await using var sample = await EvaluationSample.CreateAsync(
            temp.Path,
            (doc, model, info) =>
            {
                positive = model.ParticleCharges
                    .Select((charge, index) => (charge, index))
                    .First(item => item.index > 0 && item.charge > 0 && !model.ParticleVacancyFlags[item.index])
                    .index;
                negative = model.ParticleCharges
                    .Select((charge, index) => (charge, index))
                    .First(item => item.index > 0 && item.charge < 0 && !model.ParticleVacancyFlags[item.index])
                    .index;
                if (positive == negative)
                {
                    return;
                }

                EvaluationStateBuilder.SetParticles(
                    doc,
                    model,
                    info,
                    [
                        (positive, new Vector3D(0.4, 0, 0), 4),
                        (negative, new Vector3D(-0.2, 0, 0), 6),
                    ]);
                EvaluationStateBuilder.SetGlobalTrackers(
                    doc,
                    [
                        (EvaluationStateBuilder.GlobalTrackerIndex(model, positive), new Vector3D(0.4, 0, 0)),
                        (EvaluationStateBuilder.GlobalTrackerIndex(model, negative), new Vector3D(-0.2, 0, 0)),
                    ]);
            },
            temperatureK: 1000.0,
            electricFieldVm: 1000.0,
            simulatedTimeS: 2.0,
            configureModel: payload => EvaluationModelBuilder.AddGlobalTrackerCollections(
                payload,
                [FindPositiveParticle(payload)]));
        if (positive < 0 || negative < 0)
        {
            return;
        }

        var volume = sample.Context.Geometry.SupercellVolumeM3!.Value;
        var dPos = EvaluationStateBuilder.ToCartesian(sample.Model, new Vector3D(0.4, 0, 0)) * 1e-10;
        var dNeg = EvaluationStateBuilder.ToCartesian(sample.Model, new Vector3D(-0.2, 0, 0)) * 1e-10;
        var result = Assert.Single(await new MobilityEvaluation(sample.Package, JobQuery.All).RunAsync());
        var pos = result.Species.Single(entry => entry.ParticleIndex == positive);
        var neg = result.Species.Single(entry => entry.ParticleIndex == negative);
        Assert.Equal(
            result.Species.Select(static entry => entry.ParticleIndex),
            result.Species.Select(static entry => entry.ParticleIndex).Order());
        Assert.True(pos.SigmaNormSPerM > 0);
        Assert.True(neg.SigmaNormSPerM < 0);
        var expectedSigma = pos.ConductivitySPerM!.Value + neg.ConductivitySPerM!.Value;
        var expectedNorm = pos.SigmaNormSPerM!.Value + neg.SigmaNormSPerM!.Value;
        AssertApproximately(expectedSigma, result.Total.ConductivitySPerM);
        AssertApproximately(expectedNorm, result.Total.SigmaNormSPerM);
        Assert.Equal(2, result.Total.N_s);
        AssertApproximately(2.0 / volume, result.Total.DensityM3);
        var mean = new Vector3D((dPos.X + dNeg.X) / 2, 0, 0);
        AssertApproximately(mean.X / (1000.0 * 2.0), result.Total.MobilityM2PerVs);
        AssertApproximately((4.0 + 6.0) / (2.0 * 2.0), result.Total.MigrationRateHz);
    }

    [Fact]
    public async Task MigrationRatesUsePerParticleSuccessCountersNotGlobalAcceptedCount()
    {
        using var temp = new TemporaryDirectory();
        const double time = 2.0;
        int[] carriers = [];
        await using var sample = await EvaluationSample.CreateAsync(
            temp.Path,
            (doc, model, info) =>
            {
                carriers = [.. Enumerable.Range(1, model.ParticleCount - 1)
                    .Where(index => !model.ParticleVacancyFlags[index] && model.ParticleCharges[index] != 0.0)
                    .Take(2)];
                Assert.Equal(2, carriers.Length);
                EvaluationStateBuilder.SetParticles(
                    doc,
                    model,
                    info,
                    [
                        (carriers[0], new Vector3D(0.2, 0, 0), 7),
                        (carriers[1], new Vector3D(-0.1, 0, 0), 11),
                    ]);
                var histogram = EvaluationStateBuilder.Histogram(0.0, 1.0, 0, 0, 1);
                doc.GlobalTrackers = [new McsVector3(0, 0, 0)];
                doc.Metadata.TrackerCounts.Global = 1;
                doc.JumpStatistics =
                [
                    new McsJumpStatistics
                    {
                        GlobalTrackerIndex = 0,
                        ParticleIndex = (uint)carriers[0],
                        AcceptedCount = 999,
                        Edge = histogram,
                        PositiveConfiguration = histogram,
                        NegativeConfiguration = histogram,
                        Total = histogram,
                    },
                ];
            },
            electricFieldVm: 1000.0,
            simulatedTimeS: time);
        var result = Assert.Single(await new MobilityEvaluation(sample.Package, JobQuery.All).RunAsync());
        var first = result.Species.Single(entry => entry.ParticleIndex == carriers[0]);
        var second = result.Species.Single(entry => entry.ParticleIndex == carriers[1]);
        AssertApproximately(7.0 / time, first.MigrationRateHz);
        AssertApproximately(11.0 / time, second.MigrationRateHz);
        AssertApproximately(18.0 / (time * 2.0), result.Total.MigrationRateHz);
        Assert.NotEqual(999.0 / time, result.Total.MigrationRateHz);
    }

    [Property(MaxTest = 50)]
    public bool TransportIdentitiesConserveChargeAndNernstEinstein(
        int mobilitySeed, int chargeSeed, int densitySeed, int temperatureSeed)
    {
        var mobility = 1e-10 * (1 + Math.Abs(mobilitySeed % 1000));
        var charge = (chargeSeed & 3) switch { 0 => 1.0, 1 => -1.0, 2 => 2.0, _ => -2.0 };
        var density = 1e20 * (1 + Math.Abs(densitySeed % 1000));
        var temperature = 300.0 + Math.Abs(temperatureSeed % 1200);
        var conductivity = MobilityEvaluation.Conductivity(mobility, charge, density);
        var dSigma = MobilityEvaluation.NernstEinstein(conductivity, charge, density, temperature);
        var normalized = MobilityEvaluation.NormalizedConductivity(mobility, density);
        if (conductivity is not { } sigma || dSigma is not { } diffusion || normalized is not { } sigmaNorm)
        {
            return false;
        }

        var reconstructed = diffusion * density * Math.Pow(charge * elementaryCharge, 2) / (kb * temperature);
        var normalizedFromCharge = sigmaNorm * charge;
        var sigmaTolerance = 1e-9 * (1.0 + Math.Abs(sigma));
        var normTolerance = 1e-9 * (1.0 + Math.Abs(sigmaNorm));
        return Math.Abs(reconstructed - sigma) <= sigmaTolerance &&
               Math.Abs(normalizedFromCharge - sigma) <= sigmaTolerance &&
               Math.Abs(sigmaNorm - (mobility * density * elementaryCharge)) <= normTolerance &&
               MobilityEvaluation.Conductivity(mobility, 0.0, density) is null &&
               MobilityEvaluation.Conductivity(mobility, charge, 0.0) is null;
    }

    [Fact]
    public void SignedNormalizedConductivityMatchesOriginalParityForUnitAndMultipleCharges()
    {
        const double mobility = 2.0e-9;
        const double density = 3.0e25;
        var sigmaPos = MobilityEvaluation.Conductivity(mobility, 1, density)!.Value;
        var sigmaNeg1 = MobilityEvaluation.Conductivity(mobility, -1, density)!.Value;
        var sigmaNeg2 = MobilityEvaluation.Conductivity(mobility, -2, density)!.Value;
        var sigmaNorm = MobilityEvaluation.NormalizedConductivity(mobility, density)!.Value;
        AssertApproximately(mobility * density * elementaryCharge, sigmaNorm);
        AssertApproximately(sigmaPos, sigmaNorm);
        AssertApproximately(-sigmaNorm, sigmaNeg1);
        AssertApproximately(-2.0 * sigmaNorm, sigmaNeg2);
        AssertApproximately(sigmaNeg2 / -2.0, MobilityEvaluation.NormalizedConductivity(mobility, density)!.Value);
        Assert.True(sigmaNorm > 0);
        Assert.True(MobilityEvaluation.NormalizedConductivity(-mobility, density) < 0);
        Assert.Null(MobilityEvaluation.NormalizedConductivity(0, 0));
        Assert.Null(MobilityEvaluation.Conductivity(null, 1, density));
        Assert.Null(MobilityEvaluation.Conductivity(mobility, 0, density));
        Assert.Null(MobilityEvaluation.Conductivity(mobility, 1, 0));
    }

    [Fact]
    public async Task ZeroFieldZeroTimeAndVacanciesGuardTransportWithoutNaNs()
    {
        using var temp = new TemporaryDirectory();
        await using var sample = await EvaluationSample.CreateAsync(
            temp.Path,
            (doc, model, info) =>
            {
                var carrier = Carrier(model, static charge => charge != 0);
                EvaluationStateBuilder.SetSingleParticle(doc, model, info, carrier, new Vector3D(0.5, 0, 0), 4);
            },
            electricFieldVm: 0.0,
            simulatedTimeS: 2.0);
        var result = Assert.Single(await new MobilityEvaluation(sample.Package, JobQuery.All).RunAsync());
        var species = result.Species[0];
        Assert.Null(species.MobilityM2PerVs);
        Assert.Null(species.ConductivitySPerM);
        Assert.Null(species.DSigmaM2PerS);
        Assert.Null(species.HavenRatio);
        Assert.Null(species.SigmaNormSPerM);
        AssertApproximately(4.0 / 2.0, species.MigrationRateHz);
        Assert.Null(result.Total.ConductivitySPerM);
        Assert.Null(result.Total.DSigmaM2PerS);
        Assert.Null(result.Total.SigmaNormSPerM);

        using var zeroTemp = new TemporaryDirectory();
        await using var zeroTime = await EvaluationSample.CreateAsync(
            zeroTemp.Path,
            (doc, model, info) =>
            {
                var carrier = Carrier(model, static charge => charge != 0);
                EvaluationStateBuilder.SetSingleParticle(doc, model, info, carrier, new Vector3D(0.5, 0, 0), 4);
            },
            electricFieldVm: 1000.0,
            simulatedTimeS: 0.0);
        var zero = Assert.Single(await new MobilityEvaluation(zeroTime.Package, JobQuery.All).RunAsync());
        Assert.All(zero.Species, static entry =>
        {
            Assert.Null(entry.MobilityM2PerVs);
            Assert.Null(entry.ConductivitySPerM);
            Assert.Null(entry.DSigmaM2PerS);
            Assert.Null(entry.HavenRatio);
            Assert.Null(entry.SigmaNormSPerM);
            Assert.Null(entry.MigrationRateHz);
        });
        Assert.Null(zero.Total.MobilityM2PerVs);
        Assert.Null(zero.Total.MigrationRateHz);

        using var vacancyTemp = new TemporaryDirectory();
        await using var vacancySample = await EvaluationSample.CreateAsync(
            vacancyTemp.Path,
            (doc, model, info) =>
            {
                var vacancies = Enumerable.Range(1, model.ParticleCount - 1)
                    .Where(index => model.ParticleVacancyFlags[index])
                    .ToArray();
                if (vacancies.Length == 0)
                {
                    return;
                }

                EvaluationStateBuilder.SetSingleParticle(doc, model, info, vacancies[0], new Vector3D(0.3, 0, 0), 7);
            },
            electricFieldVm: 1000.0,
            simulatedTimeS: 2.0);
        var vacancies = Enumerable.Range(1, vacancySample.Model.ParticleCount - 1)
            .Where(index => vacancySample.Model.ParticleVacancyFlags[index])
            .ToArray();
        if (vacancies.Length > 0)
        {
            var excluded = Assert.Single(await new MobilityEvaluation(vacancySample.Package, JobQuery.All).RunAsync());
            Assert.DoesNotContain(excluded.Species, entry => entry.ParticleIndex == vacancies[0]);
            var included = Assert.Single(await new MobilityEvaluation(vacancySample.Package, JobQuery.All, new EvaluationOptions
            {
                SkipVacancies = false,
            }).RunAsync());
            var entry = included.Species.Single(item => item.ParticleIndex == vacancies[0]);
            Assert.True(entry.IsVacancy);
            Assert.Null(entry.MobilityM2PerVs);
            Assert.Null(entry.ConductivitySPerM);
            Assert.Null(entry.DSigmaM2PerS);
            Assert.Null(entry.SigmaNormSPerM);
            Assert.Equal(1, entry.N_s);
            Assert.Equal(0, included.Total.N_s);
        }
    }

    [Fact]
    public async Task CancellingEnsembleIsRetainedWithZeroMean()
    {
        using var temp = new TemporaryDirectory();
        await using var sample = await EvaluationSample.CreateAsync(
            temp.Path,
            (doc, model, info) =>
            {
                var carrier = Carrier(model, static charge => charge != 0);
                EvaluationStateBuilder.SetParticles(
                    doc,
                    model,
                    info,
                    [
                        (carrier, new Vector3D(0.2, 0, 0), 1),
                        (carrier, new Vector3D(-0.2, 0, 0), 2),
                    ]);
                EvaluationStateBuilder.SetGlobalTrackers(
                    doc,
                    [(EvaluationStateBuilder.GlobalTrackerIndex(model, carrier), new Vector3D(0, 0, 0))]);
            },
            electricFieldVm: 1000.0,
            simulatedTimeS: 2.0);
        var result = Assert.Single(await new MobilityEvaluation(sample.Package, JobQuery.All).RunAsync());
        var species = Assert.Single(result.Species);
        Assert.Equal(2, species.N_s);
        Assert.Equal(0, species.MobilityM2PerVs!.Value, 15);
        Assert.Equal(0, species.ConductivitySPerM!.Value, 15);
        Assert.Equal(0, species.SigmaNormSPerM!.Value, 15);
    }

    private static int Carrier(Mocassin.Results.Context.ParameterizedModel model, Func<double, bool> predicate) =>
        Enumerable.Range(1, model.ParticleCount - 1)
            .First(index => !model.ParticleVacancyFlags[index] && predicate(model.ParticleCharges[index]));

    private static int FindPositiveParticle(ModelPayload payload)
    {
        for (var index = 1; index < payload.Particle.Charges.Length; index++)
        {
            if (!payload.Particle.IsVacancy[index] && payload.Particle.Charges[index] > 0)
            {
                return index;
            }
        }

        throw new InvalidOperationException("The model has no positive non-vacancy particle.");
    }

    private static void AssertTotal(
        MobilityEntry total,
        long n,
        double density,
        double mobility,
        double conductivity,
        double dSigma,
        double dTracer,
        double sigmaNorm,
        double migration)
    {
        Assert.Equal(n, total.N_s);
        AssertApproximately(density, total.DensityM3);
        AssertApproximately(mobility, total.MobilityM2PerVs);
        AssertApproximately(conductivity, total.ConductivitySPerM);
        AssertApproximately(dSigma, total.DSigmaM2PerS);
        AssertApproximately(dTracer / dSigma, total.HavenRatio);
        AssertApproximately(sigmaNorm, total.SigmaNormSPerM);
        AssertApproximately(migration, total.MigrationRateHz);
    }

    private static void AssertApproximately(double? expected, double? actual)
    {
        Assert.NotNull(expected);
        Assert.NotNull(actual);
        Assert.True(double.IsFinite(actual!.Value), $"Expected finite {expected}, got {actual}");
        var tolerance = 1e-9 * (1.0 + Math.Abs(expected!.Value));
        Assert.True(
            Math.Abs(expected.Value - actual.Value) <= tolerance,
            $"Expected {expected.Value:R}, got {actual.Value:R}");
    }
}
