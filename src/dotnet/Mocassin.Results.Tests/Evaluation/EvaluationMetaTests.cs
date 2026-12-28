// SPDX-License-Identifier: MIT

using Mocassin.Core.Model.Simulations;
using Mocassin.Results.Evaluation;
using Mocassin.Results.Packages;
using Mocassin.Results.Tests.Evaluation.TestSupport;
using Mocassin.Results.Tests.Packages.TestSupport;

namespace Mocassin.Results.Tests.Evaluation;

/// <summary>
/// Verifies particle-count, lattice-meta, and ensemble-meta evaluations.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class EvaluationMetaTests
{
    [Fact]
    public async Task ParticleCountIncludesVoidAndSelectedParticle()
    {
        using var temp = new TemporaryDirectory();
        await using var sample = await EvaluationSample.CreateAsync(temp.Path, (doc, model, info) =>
        {
            var particle = EvaluationStateBuilder.FindParticle(model, static p => true);
            EvaluationStateBuilder.SetSingleParticle(doc, model, info, particle, new Vector3D(0, 0, 0));
        });
        var result = await new ParticleCountEvaluation(sample.Package, JobQuery.All).RunAsync();
        var count = Assert.Single(result);
        Assert.Equal(sample.Info.JobId, count.JobId);
        Assert.Equal(sample.Model.ParticleCount, count.Particles.Length);
        var total = checked(sample.Info.LatticeA * sample.Info.LatticeB * sample.Info.LatticeC * sample.Model.PositionCount);
        Assert.Equal(total, count.Total);
        Assert.Equal(total - 1, count.Particles[0].Count);
        var particle = EvaluationStateBuilder.FindParticle(sample.Model, static p => true);
        Assert.Equal(1, count.Particles[particle].Count);
        Assert.Equal(sample.Model.ParticleSymbols[particle], count.Particles[particle].Symbol);
        Assert.Equal(sample.Model.ParticleCharges[particle], count.Particles[particle].Charge);
        Assert.Equal(total, count.Particles.Sum(static entry => entry.Count));
    }

    [Fact]
    public async Task LatticeMetaUsesProductOfCellCountsAndVolumes()
    {
        using var temp = new TemporaryDirectory();
        await using var sample = await EvaluationSample.CreateAsync(temp.Path);
        var result = await new LatticeMetaEvaluation(sample.Package, JobQuery.All).RunAsync();
        var meta = Assert.Single(result);
        Assert.Equal(sample.Info.LatticeA, meta.A);
        Assert.Equal(sample.Info.LatticeB, meta.B);
        Assert.Equal(sample.Info.LatticeC, meta.C);
        Assert.Equal(sample.Model.PositionCount, meta.P);
        var cells = checked(sample.Info.LatticeA * sample.Info.LatticeB * sample.Info.LatticeC);
        Assert.Equal(cells, meta.UnitCellCount);
        Assert.NotEqual(sample.Info.LatticeA + sample.Info.LatticeB + sample.Info.LatticeC, meta.UnitCellCount);
        Assert.NotNull(meta.UnitCellVolumeM3);
        Assert.NotNull(meta.SupercellVolumeM3);
        Assert.NotNull(meta.UnitCellVolumeAngstrom3);
        Assert.Equal(meta.UnitCellVolumeM3!.Value * cells, meta.SupercellVolumeM3!.Value, 12);
        Assert.Equal(meta.UnitCellVolumeAngstrom3!.Value * 1e-30, meta.UnitCellVolumeM3.Value, 15);
        Assert.Equal(sample.Info.TemperatureK, meta.TemperatureK);
        Assert.Equal(sample.Info.ElectricFieldVm, meta.ElectricFieldVm);
        Assert.Equal(SimulationKind.Kmc, meta.Kind);
        Assert.Equal(2.0, meta.SimulatedTimeS);
    }

    [Fact]
    public async Task LatticeMetaUsesNonCubicTwoByThreeByFourCellProduct()
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path, 1);
        await using (var connection = await PackageTestSupport.OpenReadWriteAsync(built.Path))
        {
            await PackageTestSupport.ExecuteAsync(
                connection,
                "UPDATE jobs SET lattice_a = 2, lattice_b = 3, lattice_c = 4 WHERE job_id = 1;");
        }

        var resultsPath = Path.Combine(temp.Path, "noncubic.msr");
        await ResultsTestSupport.CreateStoreAsync(
            resultsPath,
            ResultsTestSupport.HexSha256(await File.ReadAllBytesAsync(built.Path)),
            rows: [StoreRow.Completed(1)]);
        await using var package = await ResultPackage.OpenAsync(built.Path, resultsPath);
        var meta = Assert.Single(await new LatticeMetaEvaluation(package, JobQuery.All).RunAsync());
        Assert.Equal(2, meta.A);
        Assert.Equal(3, meta.B);
        Assert.Equal(4, meta.C);
        Assert.Equal(24, meta.UnitCellCount);
        Assert.NotEqual(meta.A + meta.B + meta.C, meta.UnitCellCount);
        Assert.Equal(meta.UnitCellVolumeM3!.Value * 24, meta.SupercellVolumeM3!.Value, 12);
    }

    [Fact]
    public async Task LatticeMetaIsStateFreeAndReportsNullTimeWithoutState()
    {
        using var temp = new TemporaryDirectory();
        await using var sample = await EvaluationSample.CreateAsync(temp.Path, state: false);
        var result = await new LatticeMetaEvaluation(sample.Package, JobQuery.All).RunAsync();
        var meta = Assert.Single(result);
        Assert.Null(meta.SimulatedTimeS);
        Assert.NotNull(meta.SupercellVolumeM3);
        Assert.Equal(sample.Info.LatticeA * sample.Info.LatticeB * sample.Info.LatticeC, meta.UnitCellCount);
    }

    [Fact]
    public async Task EnsembleMetaReportsLatticeAndTrackedDensities()
    {
        using var temp = new TemporaryDirectory();
        await using var sample = await EvaluationSample.CreateAsync(temp.Path, (doc, model, info) =>
        {
            var particle = EvaluationStateBuilder.FindParticle(model, static p => true);
            EvaluationStateBuilder.SetSingleParticle(doc, model, info, particle, new Vector3D(0.5, 0, 0));
        });
        var result = await new EnsembleMetaEvaluation(sample.Package, JobQuery.All).RunAsync();
        var meta = Assert.Single(result);
        var volume = sample.Context.Geometry.SupercellVolumeM3!.Value;
        Assert.Equal(volume, meta.VolumeM3!.Value, 12);
        var total = checked(sample.Info.LatticeA * sample.Info.LatticeB * sample.Info.LatticeC * sample.Model.PositionCount);
        Assert.Equal(total, meta.TotalParticles);
        var particle = EvaluationStateBuilder.FindParticle(sample.Model, static p => true);
        var entry = meta.Species.Single(item => item.ParticleIndex == particle);
        Assert.Equal(1, entry.TrackedCount);
        Assert.Equal(1.0 / volume, entry.TrackedDensityM3!.Value, 12);
        Assert.Equal(1, entry.LatticeCount);
        Assert.Equal(1.0 / volume, entry.LatticeDensityM3!.Value, 12);
        var voidEntry = meta.Species.FirstOrDefault(item => item.ParticleIndex == 0);
        Assert.Null(voidEntry);
    }

    [Fact]
    public async Task OptionsFilterVacanciesAndImmobileSpecies()
    {
        using var temp = new TemporaryDirectory();
        await using var sample = await EvaluationSample.CreateAsync(temp.Path);
        var vacancies = Enumerable.Range(1, sample.Model.ParticleCount - 1)
            .Where(index => sample.Model.ParticleVacancyFlags[index])
            .ToArray();
        var nonVacancies = Enumerable.Range(1, sample.Model.ParticleCount - 1)
            .Where(index => !sample.Model.ParticleVacancyFlags[index])
            .ToArray();
        var defaultResult = Assert.Single(await new EnsembleMetaEvaluation(sample.Package, JobQuery.All).RunAsync());
        Assert.DoesNotContain(defaultResult.Species, entry => entry.IsVacancy);
        Assert.DoesNotContain(defaultResult.Species, entry => entry.TrackedCount == 0);

        if (vacancies.Length > 0)
        {
            var withVacancies = Assert.Single(await new EnsembleMetaEvaluation(sample.Package, JobQuery.All, new EvaluationOptions
            {
                SkipVacancies = false,
                YieldImmobile = true,
            }).RunAsync());
            Assert.Contains(withVacancies.Species, entry => entry.IsVacancy);
        }

        if (nonVacancies.Length > 0)
        {
            var yielded = Assert.Single(await new EnsembleMetaEvaluation(sample.Package, JobQuery.All, new EvaluationOptions
            {
                YieldImmobile = true,
            }).RunAsync());
            Assert.Contains(yielded.Species, entry => entry.TrackedCount == 0 && entry.TrackedDensityM3 == 0);
        }
    }
}
