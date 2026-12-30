// SPDX-License-Identifier: MIT

using Mocassin.Contracts.Packages;
using Mocassin.Results.Context;
using Mocassin.Results.Evaluation;
using Mocassin.Results.Packages;
using Mocassin.Results.Tests.Evaluation.TestSupport;
using Mocassin.Results.Tests.Packages.TestSupport;

namespace Mocassin.Results.Tests.Evaluation;

/// <summary>
/// Verifies that ensemble displacement and mobility use global trackers summed over transitions per particle.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class GlobalTrackerDisplacementTests
{
    private const double elementaryCharge = 1.602176634e-19;
    private const double kb = 1.380649e-23;

    [Fact]
    public async Task MultipleGlobalTrackersPerParticleDriveDisplacementAndMobilityWhileMobileEvaluationsStayDistinct()
    {
        using var temp = new TemporaryDirectory();
        const double time = 2.0;
        const double field = 1000.0;
        const double temperature = 1000.0;
        var carrier = -1;
        int[] trackerIndexes = [];
        var g0 = new Vector3D(0.10, 0.20, 0.00);
        var g2 = new Vector3D(-0.05, 0.10, 0.15);
        var mobile1 = new Vector3D(0.90, 0.00, 0.00);
        var mobile2 = new Vector3D(-0.40, 0.20, 0.00);
        await using var sample = await EvaluationSample.CreateAsync(
            temp.Path,
            (doc, model, info) =>
            {
                carrier = FirstCarrier(model);
                trackerIndexes = EvaluationStateBuilder.GlobalTrackerIndexes(model, carrier);
                Assert.Equal(2, trackerIndexes.Length);
                EvaluationStateBuilder.SetParticles(
                    doc,
                    model,
                    info,
                    [
                        (carrier, mobile1, 3),
                        (carrier, mobile2, 5),
                    ]);
                EvaluationStateBuilder.SetGlobalTrackers(
                    doc,
                    [
                        (trackerIndexes[0], g0),
                        (trackerIndexes[1], g2),
                    ]);
            },
            temperatureK: temperature,
            electricFieldVm: field,
            simulatedTimeS: time,
            configureModel: payload => EvaluationModelBuilder.AddGlobalTrackerCollections(
                payload,
                [FirstCarrier(payload)]));
        Assert.True(carrier > 0);
        Assert.Equal(2, trackerIndexes.Length);

        var v0 = EvaluationStateBuilder.ToCartesian(sample.Model, g0) * 1e-10;
        var v2 = EvaluationStateBuilder.ToCartesian(sample.Model, g2) * 1e-10;
        var sum = v0 + v2;
        var radial = v0.Magnitude + v2.Magnitude;
        var m1 = EvaluationStateBuilder.ToCartesian(sample.Model, mobile1) * 1e-10;
        var m2 = EvaluationStateBuilder.ToCartesian(sample.Model, mobile2) * 1e-10;
        var mobileRadialSquared = (m1.Magnitude * m1.Magnitude) + (m2.Magnitude * m2.Magnitude);
        var volume = sample.Context.Geometry.SupercellVolumeM3!.Value;
        var density = 2.0 / volume;

        var displacement = Assert.Single(await new DisplacementEvaluation(sample.Package, JobQuery.All).RunAsync());
        var species = displacement.Species.Single(entry => entry.ParticleIndex == carrier);
        Assert.Equal(2, species.N_s);
        AssertVector(sum, species.SumM);
        AssertClose(radial, species.RadialSumM);
        AssertVector(sum * 0.5, species.MeanM);
        AssertClose(radial / 2.0, species.MeanRadialM);
        Assert.Equal(2, displacement.Total.N_s);
        AssertVector(sum, displacement.Total.SumM);
        AssertClose(radial, displacement.Total.RadialSumM);
        AssertVector(sum * 0.5, displacement.Total.MeanM);
        AssertClose(radial / 2.0, displacement.Total.MeanRadialM);

        var mobility = Assert.Single(await new MobilityEvaluation(sample.Package, JobQuery.All).RunAsync());
        var mobilitySpecies = mobility.Species.Single(entry => entry.ParticleIndex == carrier);
        var expectedMobility = (sum.X / 2.0) / (field * time);
        var charge = sample.Model.ParticleCharges[carrier];
        var conductivity = expectedMobility * charge * density * elementaryCharge;
        var dSigma = conductivity * kb * temperature / (density * Math.Pow(charge * elementaryCharge, 2));
        var tracer = (mobileRadialSquared / 2.0) / (6.0 * time);
        Assert.Equal(2, mobilitySpecies.N_s);
        AssertClose(density, mobilitySpecies.DensityM3);
        AssertClose(expectedMobility, mobilitySpecies.MobilityM2PerVs);
        AssertClose(conductivity, mobilitySpecies.ConductivitySPerM);
        AssertClose(dSigma, mobilitySpecies.DSigmaM2PerS);
        AssertClose(tracer / dSigma, mobilitySpecies.HavenRatio);
        AssertClose(5.0 / (time * 2.0), mobilitySpecies.MigrationRateHz);
        Assert.Equal(2, mobility.Total.N_s);
        AssertClose(expectedMobility, mobility.Total.MobilityM2PerVs);
        AssertClose(conductivity, mobility.Total.ConductivitySPerM);

        var transition = Assert.Single(await new TransitionMobilityEvaluation(sample.Package, JobQuery.All).RunAsync());
        var first = transition.Trackers.Single(entry => entry.GlobalTrackerIndex == trackerIndexes[0]);
        var second = transition.Trackers.Single(entry => entry.GlobalTrackerIndex == trackerIndexes[1]);
        Assert.Equal(carrier, first.ParticleIndex);
        Assert.Equal(2, first.N_s);
        AssertVector(v0, first.DisplacementM);
        AssertClose(v0.Magnitude, first.RadialDisplacementM);
        AssertVector(v0 * 0.5, first.MeanDisplacementM);
        AssertClose((v0.X / 2.0) / (field * time), first.MobilityM2PerVs);
        Assert.Equal(carrier, second.ParticleIndex);
        Assert.Equal(2, second.N_s);
        AssertVector(v2, second.DisplacementM);
        AssertClose(v2.Magnitude, second.RadialDisplacementM);
        AssertVector(v2 * 0.5, second.MeanDisplacementM);
        AssertClose((v2.X / 2.0) / (field * time), second.MobilityM2PerVs);

        var squared = Assert.Single(await new SquaredDisplacementEvaluation(sample.Package, JobQuery.All).RunAsync());
        var squaredSpecies = squared.Species.Single(entry => entry.ParticleIndex == carrier);
        Assert.Equal(2, squaredSpecies.N_s);
        AssertClose(m1.X * m1.X + m2.X * m2.X, squaredSpecies.SquaredSumM2!.Value.X);
        AssertClose(mobileRadialSquared, squaredSpecies.RadialSquaredSumM2);
        AssertClose(mobileRadialSquared / 2.0, squaredSpecies.MeanRadialSquaredM2);
        var diffusion = Assert.Single(await new DiffusionEvaluation(sample.Package, JobQuery.All).RunAsync());
        var diffusionSpecies = diffusion.Species.Single(entry => entry.ParticleIndex == carrier);
        Assert.Equal(2, diffusionSpecies.N_s);
        AssertClose(mobileRadialSquared / 2.0, diffusionSpecies.MsdTotal);
        AssertClose(tracer, diffusionSpecies.DTracer);
    }

    [Fact]
    public async Task EmptyGlobalTrackersYieldZeroDisplacementWithoutFallingBackToMobileTrackers()
    {
        using var temp = new TemporaryDirectory();
        const double time = 2.0;
        const double field = 1000.0;
        var carrier = -1;
        var mobile = new Vector3D(0.5, 0.0, 0.0);
        await using var sample = await EvaluationSample.CreateAsync(
            temp.Path,
            (doc, model, info) =>
            {
                carrier = FirstCarrier(model);
                EvaluationStateBuilder.SetSingleParticle(doc, model, info, carrier, mobile, 4);
                EvaluationStateBuilder.SetGlobalTrackers(doc, []);
            },
            electricFieldVm: field,
            simulatedTimeS: time);
        Assert.True(carrier > 0);

        var displacement = Assert.Single(await new DisplacementEvaluation(sample.Package, JobQuery.All).RunAsync());
        var species = displacement.Species.Single(entry => entry.ParticleIndex == carrier);
        Assert.Equal(1, species.N_s);
        AssertVector(default, species.SumM);
        AssertClose(0.0, species.RadialSumM);
        AssertVector(default, species.MeanM);
        AssertClose(0.0, species.MeanRadialM);
        Assert.Equal(1, displacement.Total.N_s);
        AssertVector(default, displacement.Total.SumM);

        var mobility = Assert.Single(await new MobilityEvaluation(sample.Package, JobQuery.All).RunAsync());
        var mobilitySpecies = mobility.Species.Single(entry => entry.ParticleIndex == carrier);
        Assert.Equal(1, mobilitySpecies.N_s);
        AssertClose(0.0, mobilitySpecies.MobilityM2PerVs);
        AssertClose(0.0, mobilitySpecies.ConductivitySPerM);

        var mobileDisplacement = EvaluationStateBuilder.ToCartesian(sample.Model, mobile) * 1e-10;
        var squared = Assert.Single(await new SquaredDisplacementEvaluation(sample.Package, JobQuery.All).RunAsync());
        var squaredSpecies = squared.Species.Single(entry => entry.ParticleIndex == carrier);
        AssertClose(mobileDisplacement.Magnitude * mobileDisplacement.Magnitude, squaredSpecies.RadialSquaredSumM2);
        var diffusion = Assert.Single(await new DiffusionEvaluation(sample.Package, JobQuery.All).RunAsync());
        var diffusionSpecies = diffusion.Species.Single(entry => entry.ParticleIndex == carrier);
        AssertClose(
            mobileDisplacement.Magnitude * mobileDisplacement.Magnitude / (6.0 * time),
            diffusionSpecies.DTracer);
    }

    [Fact]
    public async Task MissingMappedGlobalTrackerEntriesAreSkippedWithoutUsingMobileTrackers()
    {
        using var temp = new TemporaryDirectory();
        var carrier = -1;
        var other = -1;
        var present = new Vector3D(0.3, -0.1, 0.0);
        var mobile = new Vector3D(0.8, 0.4, 0.0);
        await using var sample = await EvaluationSample.CreateAsync(
            temp.Path,
            (doc, model, info) =>
            {
                carrier = FirstCarrier(model);
                other = Enumerable.Range(1, model.ParticleCount - 1).First(particle => particle != carrier);
                EvaluationStateBuilder.SetSingleParticle(doc, model, info, carrier, mobile, 2);
                var trackerIndex = EvaluationStateBuilder.GlobalTrackerIndex(model, carrier);
                EvaluationStateBuilder.SetGlobalTrackers(doc, [(trackerIndex, present)]);
            },
            simulatedTimeS: 2.0,
            configureModel: payload =>
            {
                var payloadCarrier = FirstCarrier(payload);
                var payloadOther = Enumerable.Range(1, payload.Particle.Charges.Length - 1)
                    .First(particle => particle != payloadCarrier);
                return EvaluationModelBuilder.AddGlobalTrackerCollections(
                    payload,
                    [payloadCarrier, payloadOther]);
            });
        Assert.True(carrier > 0);
        Assert.True(other > 0);
        Assert.Equal(2, EvaluationStateBuilder.GlobalTrackerIndexes(sample.Model, carrier).Length);
        Assert.NotEmpty(EvaluationStateBuilder.GlobalTrackerIndexes(sample.Model, other));

        var expected = EvaluationStateBuilder.ToCartesian(sample.Model, present) * 1e-10;
        var displacement = Assert.Single(await new DisplacementEvaluation(sample.Package, JobQuery.All).RunAsync());
        var species = displacement.Species.Single(entry => entry.ParticleIndex == carrier);
        Assert.Equal(1, species.N_s);
        AssertVector(expected, species.SumM);
        AssertClose(expected.Magnitude, species.RadialSumM);
        AssertVector(expected, species.MeanM);
        AssertClose(expected.Magnitude, species.MeanRadialM);
    }

    private static int FirstCarrier(ParameterizedModel model)
    {
        for (var index = 1; index < model.ParticleCount; index++)
        {
            if (!model.ParticleVacancyFlags[index] && model.ParticleCharges[index] != 0.0)
            {
                return index;
            }
        }

        throw new InvalidOperationException("The model has no non-vacancy charged particle.");
    }

    private static int FirstCarrier(ModelPayload payload)
    {
        for (var index = 1; index < payload.Particle.Charges.Length; index++)
        {
            if (!payload.Particle.IsVacancy[index] && payload.Particle.Charges[index] != 0.0)
            {
                return index;
            }
        }

        throw new InvalidOperationException("The model has no non-vacancy charged particle.");
    }

    private static void AssertVector(Vector3D expected, Vector3D? actual)
    {
        Assert.NotNull(actual);
        AssertClose(expected.X, actual!.Value.X);
        AssertClose(expected.Y, actual.Value.Y);
        AssertClose(expected.Z, actual.Value.Z);
    }

    private static void AssertClose(double expected, double? actual)
    {
        Assert.NotNull(actual);
        Assert.True(double.IsFinite(actual!.Value), $"Expected finite {expected}, got {actual}");
        var tolerance = 1e-12 * (1.0 + Math.Abs(expected));
        Assert.True(
            Math.Abs(expected - actual.Value) <= tolerance,
            $"Expected {expected:R}, got {actual.Value:R}");
    }
}
