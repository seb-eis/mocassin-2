// SPDX-License-Identifier: MIT

using FsCheck.Xunit;
using Mocassin.Results.Evaluation;
using Mocassin.Results.Packages;
using Mocassin.Results.Tests.Evaluation.TestSupport;
using Mocassin.Results.Tests.Packages.TestSupport;

namespace Mocassin.Results.Tests.Evaluation;

/// <summary>
/// Verifies displacement, squared displacement/MSD, and diffusion formulas and guards.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class DisplacementDiffusionTests
{
    [Fact]
    public async Task SingleParticleDisplacementAndMeanSquaredDisplacementAreAnalytic()
    {
        using var temp = new TemporaryDirectory();
        const double time = 2.0;
        await using var sample = await EvaluationSample.CreateAsync(
            temp.Path,
            (doc, model, info) =>
            {
                var particle = EvaluationStateBuilder.FindParticle(model, static p => p >= 0);
                _ = particle;
                var carrier = model.ParticleCharges
                    .Select((charge, index) => (charge, index))
                    .First(item => item.index > 0 && item.charge != 0 && !model.ParticleVacancyFlags[item.index])
                    .index;
                EvaluationStateBuilder.SetSingleParticle(
                    doc,
                    model,
                    info,
                    carrier,
                    new Vector3D(0.5, 0.25, -0.1),
                    10);
                EvaluationStateBuilder.SetGlobalTrackers(
                    doc,
                    [
                        (EvaluationStateBuilder.GlobalTrackerIndex(model, carrier),
                            new Vector3D(0.5, 0.25, -0.1)),
                    ]);
            },
            simulatedTimeS: time);
        var particleIndex = CoordinatesOf(sample, new Vector3D(0.5, 0.25, -0.1));
        var expected = EvaluationStateBuilder.ToCartesian(sample.Model, new Vector3D(0.5, 0.25, -0.1)) * 1e-10;
        var radial = expected.Magnitude;

        var displacement = Assert.Single(await new DisplacementEvaluation(sample.Package, JobQuery.All).RunAsync());
        var species = displacement.Species.Single(entry => entry.ParticleIndex == particleIndex);
        Assert.Equal(1, species.N_s);
        Assert.Equal(expected.X, species.SumM!.Value.X, 12);
        Assert.Equal(expected.Y, species.SumM!.Value.Y, 12);
        Assert.Equal(expected.Z, species.SumM!.Value.Z, 12);
        Assert.Equal(radial, species.RadialSumM!.Value, 12);
        Assert.Equal(expected.X, species.MeanM!.Value.X, 12);
        Assert.Equal(radial, species.MeanRadialM!.Value, 12);
        Assert.Equal(1, displacement.Total.N_s);
        Assert.Equal(expected.X, displacement.Total.SumM!.Value.X, 12);

        var squared = Assert.Single(await new SquaredDisplacementEvaluation(sample.Package, JobQuery.All).RunAsync());
        var sq = squared.Species.Single(entry => entry.ParticleIndex == particleIndex);
        Assert.Equal(1, sq.N_s);
        Assert.Equal(expected.X * expected.X, sq.SquaredSumM2!.Value.X, 15);
        Assert.Equal(expected.Y * expected.Y, sq.SquaredSumM2!.Value.Y, 15);
        Assert.Equal(expected.Z * expected.Z, sq.SquaredSumM2!.Value.Z, 15);
        Assert.Equal(radial * radial, sq.RadialSquaredSumM2!.Value, 15);
        Assert.Equal(expected.X * expected.X, sq.MeanSquaredM2!.Value.X, 15);
        Assert.Equal(radial * radial, sq.MeanRadialSquaredM2!.Value, 15);

        var diffusion = Assert.Single(await new DiffusionEvaluation(sample.Package, JobQuery.All).RunAsync());
        var diff = diffusion.Species.Single(entry => entry.ParticleIndex == particleIndex);
        Assert.Equal(expected.X * expected.X, diff.MsdX!.Value, 15);
        Assert.Equal(expected.Y * expected.Y, diff.MsdY!.Value, 15);
        Assert.Equal(expected.Z * expected.Z, diff.MsdZ!.Value, 15);
        Assert.Equal(radial * radial, diff.MsdTotal!.Value, 15);
        Assert.Equal(expected.X * expected.X / (2 * time), diff.Dx!.Value, 15);
        Assert.Equal(expected.Y * expected.Y / (2 * time), diff.Dy!.Value, 15);
        Assert.Equal(expected.Z * expected.Z / (2 * time), diff.Dz!.Value, 15);
        Assert.Equal(radial * radial / (6 * time), diff.DTracer!.Value, 15);
    }

    [Fact]
    public async Task MultipleTrackersAggregateAndZeroTimeGuardsReturnNull()
    {
        using var temp = new TemporaryDirectory();
        const double time = 2.0;
        await using var sample = await EvaluationSample.CreateAsync(
            temp.Path,
            (doc, model, info) =>
            {
                var carrier = model.ParticleCharges
                    .Select((charge, index) => (charge, index))
                    .First(item => item.index > 0 && item.charge != 0 && !model.ParticleVacancyFlags[item.index])
                    .index;
                EvaluationStateBuilder.SetParticles(
                    doc,
                    model,
                    info,
                    [
                        (carrier, new Vector3D(0.2, 0, 0), 4),
                        (carrier, new Vector3D(-0.2, 0, 0), 6),
                    ]);
                EvaluationStateBuilder.SetGlobalTrackers(
                    doc,
                    [(EvaluationStateBuilder.GlobalTrackerIndex(model, carrier), new Vector3D(0, 0, 0))]);
            },
            simulatedTimeS: time);
        var carrierIndex = EvaluationStateBuilder.FindParticle(
            sample.Model,
            p => sample.Model.ParticleCharges[p] != 0 && !sample.Model.ParticleVacancyFlags[p]);
        var d = EvaluationStateBuilder.ToCartesian(sample.Model, new Vector3D(0.2, 0, 0)) * 1e-10;
        var result = Assert.Single(await new DisplacementEvaluation(sample.Package, JobQuery.All).RunAsync());
        var species = result.Species.Single(entry => entry.ParticleIndex == carrierIndex);
        Assert.Equal(2, species.N_s);
        Assert.Equal(0, species.SumM!.Value.X, 12);
        Assert.Equal(0, species.MeanM!.Value.X, 12);
        Assert.Equal(0, species.RadialSumM!.Value, 12);
        Assert.Equal(0, species.MeanRadialM!.Value, 12);

        var squared = Assert.Single(await new SquaredDisplacementEvaluation(sample.Package, JobQuery.All).RunAsync());
        var squaredSpecies = squared.Species.Single(entry => entry.ParticleIndex == carrierIndex);
        Assert.Equal(2, squaredSpecies.N_s);
        Assert.Equal(2 * d.X * d.X, squaredSpecies.SquaredSumM2!.Value.X, 15);
        Assert.Equal(2 * d.Magnitude * d.Magnitude, squaredSpecies.RadialSquaredSumM2!.Value, 15);
        Assert.Equal(d.Magnitude * d.Magnitude, squaredSpecies.MeanRadialSquaredM2!.Value, 15);
        var diffusionResult = Assert.Single(await new DiffusionEvaluation(sample.Package, JobQuery.All).RunAsync());
        var diffusionSpecies = diffusionResult.Species.Single(entry => entry.ParticleIndex == carrierIndex);
        Assert.Equal(2, diffusionSpecies.N_s);
        Assert.Equal(d.Magnitude * d.Magnitude, diffusionSpecies.MsdTotal!.Value, 15);
        Assert.Equal(d.Magnitude * d.Magnitude / (6 * time), diffusionSpecies.DTracer!.Value, 15);

        using var zeroTimeTemp = new TemporaryDirectory();
        await using var zeroTime = await EvaluationSample.CreateAsync(
            zeroTimeTemp.Path,
            (doc, model, info) =>
            {
                var particle = EvaluationStateBuilder.FindParticle(model, static p => true);
                EvaluationStateBuilder.SetSingleParticle(doc, model, info, particle, new Vector3D(0.3, 0, 0), 1);
            },
            simulatedTimeS: 0.0);
        var diffusion = Assert.Single(await new DiffusionEvaluation(zeroTime.Package, JobQuery.All).RunAsync());
        Assert.All(diffusion.Species, static entry =>
        {
            Assert.Null(entry.MsdX);
            Assert.Null(entry.MsdY);
            Assert.Null(entry.MsdZ);
            Assert.Null(entry.MsdTotal);
            Assert.Null(entry.Dx);
            Assert.Null(entry.Dy);
            Assert.Null(entry.Dz);
            Assert.Null(entry.DTracer);
        });
        Assert.Null(diffusion.Total.MsdTotal);
        Assert.Null(diffusion.Total.DTracer);
    }

    [Fact]
    public async Task YieldImmobileAndSkipVacanciesControlSpeciesRows()
    {
        using var temp = new TemporaryDirectory();
        await using var sample = await EvaluationSample.CreateAsync(temp.Path);
        var defaultResult = Assert.Single(await new DisplacementEvaluation(sample.Package, JobQuery.All).RunAsync());
        Assert.Empty(defaultResult.Species);

        var yielded = Assert.Single(await new DisplacementEvaluation(sample.Package, JobQuery.All, new EvaluationOptions
        {
            YieldImmobile = true,
        }).RunAsync());
        Assert.NotEmpty(yielded.Species);
        Assert.All(yielded.Species, static entry =>
        {
            Assert.Equal(0, entry.N_s);
            Assert.Null(entry.SumM);
            Assert.Null(entry.MeanM);
        });

        var vacancies = Enumerable.Range(1, sample.Model.ParticleCount - 1)
            .Where(index => sample.Model.ParticleVacancyFlags[index])
            .ToArray();
        if (vacancies.Length > 0)
        {
            var skipped = Assert.Single(await new DisplacementEvaluation(sample.Package, JobQuery.All, new EvaluationOptions
            {
                YieldImmobile = true,
                SkipVacancies = true,
            }).RunAsync());
            Assert.DoesNotContain(skipped.Species, entry => entry.IsVacancy == true);
            var included = Assert.Single(await new DisplacementEvaluation(sample.Package, JobQuery.All, new EvaluationOptions
            {
                YieldImmobile = true,
                SkipVacancies = false,
            }).RunAsync());
            Assert.Contains(included.Species, entry => entry.IsVacancy == true);
        }
    }

    [Property(MaxTest = 50)]
    public bool DiffusionIdentitiesConserveComponentsAndTimeOrder(int dx, int dy, int dz, int countRaw, int timeRaw)
    {
        var x = Math.Clamp(dx, -1000, 1000) / 1000.0;
        var y = Math.Clamp(dy, -1000, 1000) / 1000.0;
        var z = Math.Clamp(dz, -1000, 1000) / 1000.0;
        var count = 1 + Math.Abs(countRaw % 10);
        var time = (1 + Math.Abs(timeRaw % 20)) / 10.0;
        var mass = count * ((x * x) + (y * y) + (z * z));
        var entry = DiffusionEvaluation.Compute(
            "total",
            null,
            null,
            null,
            null,
            count,
            new Vector3D(x * x * count, y * y * count, z * z * count),
            mass,
            time);
        if (entry.MsdX is not { } msdX || entry.MsdY is not { } msdY || entry.MsdZ is not { } msdZ ||
            entry.MsdTotal is not { } msdTotal || entry.Dx is not { } dxValue || entry.Dy is not { } dyValue ||
            entry.Dz is not { } dzValue || entry.DTracer is not { } dTracer)
        {
            return false;
        }

        var doubledTime = DiffusionEvaluation.Compute(
            "total",
            null,
            null,
            null,
            null,
            count,
            new Vector3D(x * x * count, y * y * count, z * z * count),
            mass,
            2.0 * time);
        var tolerance = 1e-12;
        return Math.Abs(msdTotal - (msdX + msdY + msdZ)) <= tolerance &&
               Math.Abs(dxValue - msdX / (2.0 * time)) <= tolerance &&
               Math.Abs(dyValue - msdY / (2.0 * time)) <= tolerance &&
               Math.Abs(dzValue - msdZ / (2.0 * time)) <= tolerance &&
               Math.Abs(dTracer - msdTotal / (6.0 * time)) <= tolerance &&
               doubledTime.DTracer is { } doubled &&
               Math.Abs(doubled - dTracer / 2.0) <= tolerance &&
               msdX >= 0 && msdY >= 0 && msdZ >= 0 && msdTotal >= 0 &&
               DiffusionEvaluation.Compute("total", null, null, null, null, 0,
                   new Vector3D(1, 1, 1), 3, time).MsdTotal is null &&
               DiffusionEvaluation.Compute("total", null, null, null, null, count,
                   new Vector3D(1, 1, 1), 3, 0).DTracer is null;
    }

    [Property(MaxTest = 50)]
    public bool SquaredComponentSumsAreNonNegative(int dx, int dy, int dz)
    {
        var x = Math.Clamp(dx, -1000, 1000) / 1000.0;
        var y = Math.Clamp(dy, -1000, 1000) / 1000.0;
        var z = Math.Clamp(dz, -1000, 1000) / 1000.0;
        var squared = new Vector3D(x * x, y * y, z * z);
        var radial = x * x + y * y + z * z;
        return squared.X >= 0 && squared.Y >= 0 && squared.Z >= 0 && radial >= 0 &&
               Math.Abs(radial - (squared.X + squared.Y + squared.Z)) <= 1e-12;
    }

    private static int CoordinatesOf(EvaluationSample sample, Vector3D fractional)
    {
        _ = fractional;
        return EvaluationStateBuilder.FindParticle(
            sample.Model,
            p => sample.Model.ParticleCharges[p] != 0 && !sample.Model.ParticleVacancyFlags[p]);
    }
}
