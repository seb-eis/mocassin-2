// SPDX-License-Identifier: MIT

using Mocassin.Contracts.State;
using Mocassin.Core.Geometry;
using Mocassin.Results.Evaluation;
using Mocassin.Results.Packages;
using Mocassin.Results.Tests.Evaluation.TestSupport;
using Mocassin.Results.Tests.Packages.TestSupport;

namespace Mocassin.Results.Tests.Evaluation;

/// <summary>
/// Verifies coordination shells, modes, vacancy options, limits, and old-package failure.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class CoordinationTests
{
    [Fact]
    public async Task CellAndLocalModesReportKnownShellDistanceAndCenterFields()
    {
        using var temp = new TemporaryDirectory();
        var setup = await CreateTwoPositionSampleAsync(temp.Path);
        await using var sample = setup.Sample;
        var center = setup.Center;
        var target = setup.Target;
        var distance = setup.Distance;
        var radius = distance + 0.2;

        var cellResult = Assert.Single(await new CellSiteCoordinationEvaluation(
            sample.Package,
            JobQuery.All,
            new EvaluationOptions { Coordination = new CoordinationOptions { MaxDistanceAngstrom = radius } })
            .RunAsync());
        Assert.Equal(2, cellResult.Centers.Length);
        var cellEntry = cellResult.Centers.Single(entry => entry.CenterParticleIndex == center.Particle);
        Assert.Equal(sample.Model.Positions[center.Position].SiteIndex, cellEntry.SiteIndex);
        Assert.Null(cellEntry.CellA);
        Assert.Null(cellEntry.Position);
        Assert.Equal(center.Particle, cellEntry.CenterParticleIndex);
        Assert.Equal(1, cellEntry.NumberOfCenters);
        Assert.Equal(1, cellEntry.CoordinationNumber, 12);
        var cellShell = Assert.Single(cellEntry.Shells);
        Assert.Equal(0, cellShell.ShellIndex);
        Assert.Equal(distance, cellShell.DistanceAngstrom, 12);
        Assert.Equal(1, cellShell.CountPerCenter, 12);
        var cellSpecies = Assert.Single(cellShell.SpeciesCounts);
        Assert.Equal(target.Particle, cellSpecies.ParticleIndex);
        Assert.Equal(1, cellSpecies.Count, 12);

        var localResult = Assert.Single(await new LocalSiteCoordinationEvaluation(
            sample.Package,
            JobQuery.All,
            new EvaluationOptions { Coordination = new CoordinationOptions { MaxDistanceAngstrom = radius } })
            .RunAsync());
        Assert.Equal(2, localResult.Centers.Length);
        var localEntry = localResult.Centers.Single(entry => entry.Position == center.Position && entry.CenterParticleIndex == center.Particle);
        Assert.Null(localEntry.SiteIndex);
        Assert.Equal(0, localEntry.CellA);
        Assert.Equal(0, localEntry.CellB);
        Assert.Equal(0, localEntry.CellC);
        Assert.Equal(center.Position, localEntry.Position);
        Assert.Equal(center.Particle, localEntry.CenterParticleIndex);
        Assert.Equal(1, localEntry.NumberOfCenters);
        Assert.Equal(distance, Assert.Single(localEntry.Shells).DistanceAngstrom, 12);
    }

    [Fact]
    public async Task ShellToleranceUsesAnchorGroupingNotTransitiveChaining()
    {
        using var temp = new TemporaryDirectory();
        await using var sample = await EvaluationSample.CreateAsync(temp.Path, (doc, model, info) =>
        {
            var nonVacancy = Enumerable.Range(1, model.ParticleCount - 1)
                .Where(index => !model.ParticleVacancyFlags[index])
                .Take(2)
                .ToArray();
            var center = nonVacancy[0];
            var target = nonVacancy.Length > 1 ? nonVacancy[1] : nonVacancy[0];
            var p0 = Fractional(model, 0);
            var p1 = Fractional(model, 1);
            var p2 = Fractional(model, 2);
            _ = p0;
            _ = p1;
            _ = p2;
            EvaluationStateBuilder.SetLatticeEntries(
                doc,
                model,
                info,
                [
                    (0, 0, 0, 0, center),
                    (0, 0, 0, 1, target),
                    (0, 0, 0, 2, target),
                ]);
        });
        var geometry = sample.Context.Geometry;
        var p0Fraction = Fractional(sample.Model, 0);
        var d1 = Distance(geometry, p0Fraction, Fractional(sample.Model, 1));
        var d2 = Distance(geometry, p0Fraction, Fractional(sample.Model, 2));
        var max = Math.Max(d1, d2) + 0.2;
        var split = Assert.Single(await new LocalSiteCoordinationEvaluation(
            sample.Package,
            JobQuery.All,
            new EvaluationOptions
            {
                Coordination = new CoordinationOptions
                {
                    MaxDistanceAngstrom = max,
                    DistanceToleranceAngstrom = 0.0,
                },
            }).RunAsync());
        var splitEntry = split.Centers.Single(entry => entry.Position == 0);
        Assert.Equal(2, splitEntry.Shells.Length);

        var merged = Assert.Single(await new LocalSiteCoordinationEvaluation(
            sample.Package,
            JobQuery.All,
            new EvaluationOptions
            {
                Coordination = new CoordinationOptions
                {
                    MaxDistanceAngstrom = max,
                    DistanceToleranceAngstrom = 100.0,
                },
            }).RunAsync());
        var mergedEntry = merged.Centers.Single(entry => entry.Position == 0);
        var shell = Assert.Single(mergedEntry.Shells);
        Assert.Equal(2, shell.CountPerCenter, 12);
        Assert.Equal(2, Assert.Single(shell.SpeciesCounts).Count, 12);
    }

    [Fact]
    public async Task VacancyAndVoidRulesFollowSkipVacanciesOption()
    {
        using var temp = new TemporaryDirectory();
        var vacancy = -1;
        await using var sample = await EvaluationSample.CreateAsync(temp.Path, (doc, model, info) =>
        {
            var nonVacancy = Enumerable.Range(1, model.ParticleCount - 1)
                .First(index => !model.ParticleVacancyFlags[index]);
            vacancy = Enumerable.Range(1, model.ParticleCount - 1)
                .FirstOrDefault(index => model.ParticleVacancyFlags[index], -1);
            if (vacancy < 0)
            {
                return;
            }

            EvaluationStateBuilder.SetLatticeEntries(
                doc,
                model,
                info,
                [
                    (0, 0, 0, 0, nonVacancy),
                    (0, 0, 0, 1, vacancy),
                ]);
        });
        if (vacancy < 0)
        {
            return;
        }

        var radius = Distance(sample.Context.Geometry, Fractional(sample.Model, 0), Fractional(sample.Model, 1)) + 0.2;
        var defaultResult = Assert.Single(await new CellSiteCoordinationEvaluation(
            sample.Package,
            JobQuery.All,
            new EvaluationOptions { Coordination = new CoordinationOptions { MaxDistanceAngstrom = radius } })
            .RunAsync());
        var defaultEntry = Assert.Single(defaultResult.Centers);
        Assert.Equal(0, defaultEntry.CoordinationNumber);
        Assert.Empty(defaultEntry.Shells);

        var included = Assert.Single(await new CellSiteCoordinationEvaluation(
            sample.Package,
            JobQuery.All,
            new EvaluationOptions
            {
                SkipVacancies = false,
                Coordination = new CoordinationOptions { MaxDistanceAngstrom = radius },
            }).RunAsync());
        Assert.Equal(2, included.Centers.Length);
        var includedEntry = included.Centers.Single(entry => entry.CenterParticleIndex != vacancy);
        Assert.Equal(1, includedEntry.CoordinationNumber, 12);
        Assert.Equal(vacancy, Assert.Single(Assert.Single(includedEntry.Shells).SpeciesCounts).ParticleIndex);

        using var vacancyCenterTemp = new TemporaryDirectory();
        await using var vacancyCenter = await EvaluationSample.CreateAsync(vacancyCenterTemp.Path, (doc, model, info) =>
        {
            var nonVacancy = Enumerable.Range(1, model.ParticleCount - 1)
                .First(index => !model.ParticleVacancyFlags[index]);
            var vacancyIndex = Enumerable.Range(1, model.ParticleCount - 1)
                .First(index => model.ParticleVacancyFlags[index]);
            EvaluationStateBuilder.SetLatticeEntries(
                doc,
                model,
                info,
                [
                    (0, 0, 0, 0, vacancyIndex),
                    (0, 0, 0, 1, nonVacancy),
                ]);
        });
        var skippedCenter = Assert.Single(await new CellSiteCoordinationEvaluation(
            vacancyCenter.Package,
            JobQuery.All,
            new EvaluationOptions { Coordination = new CoordinationOptions { MaxDistanceAngstrom = radius } })
            .RunAsync());
        var skippedEntry = Assert.Single(skippedCenter.Centers);
        Assert.False(vacancyCenter.Model.ParticleVacancyFlags[skippedEntry.CenterParticleIndex]);
        Assert.Equal(0, skippedEntry.CoordinationNumber);
        var includedCenter = Assert.Single(await new CellSiteCoordinationEvaluation(
            vacancyCenter.Package,
            JobQuery.All,
            new EvaluationOptions
            {
                SkipVacancies = false,
                Coordination = new CoordinationOptions { MaxDistanceAngstrom = radius },
            }).RunAsync());
        Assert.Equal(2, includedCenter.Centers.Length);
        var vacancyIndex = Enumerable.Range(1, vacancyCenter.Model.ParticleCount - 1)
            .First(index => vacancyCenter.Model.ParticleVacancyFlags[index]);
        Assert.Contains(includedCenter.Centers, entry => entry.CenterParticleIndex == vacancyIndex);
    }

    [Fact]
    public async Task LocalEntryLimitFailsClosedWithRes011()
    {
        using var temp = new TemporaryDirectory();
        await using var sample = await EvaluationSample.CreateAsync(temp.Path, (doc, model, info) =>
        {
            var particle = Enumerable.Range(1, model.ParticleCount - 1)
                .First(index => !model.ParticleVacancyFlags[index]);
            EvaluationStateBuilder.SetLatticeEntries(
                doc,
                model,
                info,
                [
                    (0, 0, 0, 0, particle),
                    (0, 0, 0, 1, particle),
                ]);
        });
        var run = await new LocalSiteCoordinationEvaluation(
            sample.Package,
            JobQuery.All,
            new EvaluationOptions { MaxEntriesPerJob = 1 }).RunWithOutcomesAsync();
        var failure = Assert.Single(run.Failures);
        Assert.Equal("RES011", failure.Error.Code);
    }

    [Fact]
    public async Task OldPackageWithoutFractionalFailsClosedWithRes012()
    {
        using var temp = new TemporaryDirectory();
        var packagePath = RepositoryPaths.Combine(
            "tests",
            "contracts",
            "packages",
            "amend-1-net10",
            "ceria-temperature-sweep.msl");
        var contextPath = Path.Combine(temp.Path, "old-context.msr");
        var (model, jobs) = await ResultsTestSupport.ReadPackageContextAsync(packagePath, contextPath);
        var info = jobs[0];
        var state = ResultsTestSupport.MakeKmcState(info, model);
        var stateBytes = ResultsTestSupport.SerializeDocument(state);
        var resultsPath = Path.Combine(temp.Path, "old-results.msr");
        await ResultsTestSupport.CreateStoreAsync(
            resultsPath,
            ResultsTestSupport.HexSha256(await File.ReadAllBytesAsync(packagePath)),
            rows:
            [
                new StoreRow(
                    info.JobId,
                    RunState: stateBytes,
                    RunStateSha256: ResultsTestSupport.HexSha256(stateBytes)),
            ]);
        await using var package = await ResultPackage.OpenAsync(packagePath, resultsPath);
        var run = await new CellSiteCoordinationEvaluation(package, new JobQuery { JobIds = [info.JobId] }).RunWithOutcomesAsync();
        var failure = Assert.Single(run.Failures);
        Assert.Equal("RES012", failure.Error.Code);
    }

    private static async Task<TwoPositionSample> CreateTwoPositionSampleAsync(string directory)
    {
        var centerHolder = new CenterPosition();
        var targetHolder = new TargetPosition();
        var sample = await EvaluationSample.CreateAsync(directory, (doc, model, info) =>
        {
            var nonVacancy = Enumerable.Range(1, model.ParticleCount - 1)
                .Where(index => !model.ParticleVacancyFlags[index])
                .Take(2)
                .ToArray();
            centerHolder.Position = 0;
            centerHolder.Particle = nonVacancy[0];
            targetHolder.Particle = nonVacancy.Length > 1 ? nonVacancy[1] : nonVacancy[0];
            EvaluationStateBuilder.SetLatticeEntries(
                doc,
                model,
                info,
                [
                    (0, 0, 0, centerHolder.Position, centerHolder.Particle),
                    (0, 0, 0, 1, targetHolder.Particle),
                ]);
        });
        var distance = Distance(sample.Context.Geometry, Fractional(sample.Model, 0), Fractional(sample.Model, 1));
        return new TwoPositionSample(sample, centerHolder, targetHolder, distance);
    }

    private static Vector3D Fractional(Mocassin.Results.Context.ParameterizedModel model, int position) =>
        model.Positions[position].Fractional!.Value;

    private static double Distance(
        Mocassin.Results.Context.LatticeGeometry geometry,
        Vector3D from,
        Vector3D to)
    {
        var delta = new Fractional3(to.X - from.X, to.Y - from.Y, to.Z - from.Z);
        return geometry.ToCartesianAngstrom(delta).Magnitude;
    }

    private sealed class CenterPosition
    {
        public int Position { get; set; }
        public int Particle { get; set; }
    }

    private sealed class TargetPosition
    {
        public int Position { get; set; }
        public int Particle { get; set; }
    }

    private sealed class TwoPositionSample(
        EvaluationSample sample,
        CenterPosition center,
        TargetPosition target,
        double distance) : IAsyncDisposable
    {
        public EvaluationSample Sample { get; } = sample;

        public CenterPosition Center { get; } = center;

        public TargetPosition Target { get; } = target;

        public double Distance { get; } = distance;

        public ValueTask DisposeAsync() => Sample.DisposeAsync();
    }
}
