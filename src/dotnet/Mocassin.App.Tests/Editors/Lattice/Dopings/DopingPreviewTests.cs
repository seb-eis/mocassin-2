// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.App.Tests.TestSupport;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Model.Jobs;
using Mocassin.Packages.Jobs;
using Mocassin.Packages.Jobs.Preview;
using Mocassin.App.ViewModels.Editors.Lattice.Preview;

namespace Mocassin.App.Tests.Editors.Lattice.Dopings;

/// <summary>
/// Pins the preview panel's compile/preview state, service projections, failure/partial clearing, staleness,
/// debounce, and job-count no-recompute evidence.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class DopingPreviewTests
{
    [Fact]
    public async Task CompileToPreviewShowsRequestedAppliedDependentPopulationsAndCharge()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var panel = DopingTestSupport.Preview(entry.Project);
        SetInputs(panel, "10", "10", "10", "0.01");

        await panel.CompileCommand.ExecuteAsync(null);

        Assert.True(panel.HasPreview, panel.StatusText);
        Assert.NotNull(panel.Report);
        Assert.Equal(36000, panel.Report!.TotalPositions);
        var application = Assert.Single(panel.Report.Applications);
        Assert.Equal(4000, application.AvailablePrimary);
        Assert.Equal(40, application.RequestedPrimary);
        Assert.Equal(40, application.AppliedPrimary);
        Assert.Equal(20, application.AppliedDependent);
        Assert.Equal(0.01, application.EffectiveFraction, 12);
        Assert.Equal(0, panel.Report.TotalChargeBefore);
        Assert.Equal(0, panel.Report.TotalChargeAfter);
        Assert.True(panel.Report.IsChargeNeutral);
        Assert.True(panel.IsChargeNeutral);
        Assert.Contains(panel.RemainingPopulations, row =>
            row.SiteName == "Ce" && row.ParticleName == "Ce4+" && row.Count == 3960);
        Assert.Contains(panel.RemainingPopulations, row =>
            row.SiteName == "Ce" && row.ParticleName == "Ce3+" && row.Count == 40);
        Assert.Contains(panel.RemainingPopulations, row =>
            row.SiteName == "O" && row.ParticleName == "O2-" && row.Count == 7980);
        Assert.Contains(panel.RemainingPopulations, row =>
            row.SiteName == "O" && row.ParticleName == "Vacancy" && row.Count == 20);
        Assert.False(panel.HasDiagnostics);
    }

    [Fact]
    public async Task CompileToPreviewShowsAnUnattainableFractionWarningFromTheService()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        var real = DopingTestSupport.RealSource();
        var fake = new FakeLatticePreviewSource(real);
        using var panel = DopingTestSupport.Preview(entry.Project, fake);
        SetInputs(panel, "10", "10", "10", "0.00075");

        await panel.CompileCommand.ExecuteAsync(null);

        Assert.True(panel.HasPreview, panel.StatusText);
        var application = Assert.Single(panel.Report!.Applications);
        Assert.Equal(3, application.RequestedPrimary);
        Assert.Equal(2, application.AppliedPrimary);
        Assert.Equal(1, application.AppliedDependent);
        Assert.Contains(panel.Diagnostics, row => row.Code == JobDiagnosticCodes.FractionMismatch);
        var direct = real.TryCreatePreview(
            entry.Project,
            fake.Compile(entry.Project, CancellationToken.None),
            new LatticeRequest(10, 10, 10),
            [new DopingValue(application.DopingId, 0.00075)],
            out _);
        Assert.NotNull(direct);
        Assert.Equal(direct!.Report.ToDopingInfo(), panel.Report.ToDopingInfo());
    }

    [Fact]
    public async Task PreviewFailureShowsDiagnosticsAndClearsEveryPartialResult()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        var fake = new FakeLatticePreviewSource(DopingTestSupport.RealSource());
        using var panel = DopingTestSupport.Preview(entry.Project, fake);
        SetInputs(panel, "10", "10", "10", "0.01");
        await panel.CompileCommand.ExecuteAsync(null);
        Assert.True(panel.HasPreview);

        SetInputs(panel, "10", "10", "10", "0.00025");
        await panel.PreviewCommand.ExecuteAsync(null);

        Assert.False(panel.HasPreview);
        Assert.Null(panel.Report);
        Assert.Empty(panel.Applications);
        Assert.Empty(panel.RemainingPopulations);
        Assert.Contains(panel.Diagnostics, row => row.Code == JobDiagnosticCodes.InvalidCompensation);
        Assert.Equal("Preview failed.", panel.StatusText);
    }

    [Fact]
    public async Task CompileFailureShowsDiagnosticsAndKeepsPreviewDisabled()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        var fake = new FakeLatticePreviewSource
        {
            CompileFactory = static (_, _) => LatticePreviewCompilation.Failed(
                [new Diagnostic("LAT007", DiagnosticSeverity.Error, "Unknown exchange.")]),
        };
        using var panel = DopingTestSupport.Preview(entry.Project, fake);

        await panel.CompileCommand.ExecuteAsync(null);

        Assert.False(panel.HasCompiled);
        Assert.False(panel.HasPreview);
        Assert.False(panel.PreviewCommand.CanExecute(null));
        Assert.Contains(panel.Diagnostics, row => row.Code == "LAT007");
        Assert.Equal("Compile failed.", panel.StatusText);
    }

    [Fact]
    public async Task ModelEditClearsAndMarksTheCompiledPreviewStale()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var panel = DopingTestSupport.Preview(entry.Project);
        SetInputs(panel, "10", "10", "10", "0.01");
        await panel.CompileCommand.ExecuteAsync(null);
        Assert.True(panel.HasPreview);

        var doping = entry.Project.Dopings.Single();
        var edited = entry.Project with
        {
            Model = entry.Project.Model with
            {
                Dopings = [doping with { Name = "Renamed" }],
            },
        };
        panel.RefreshProject(edited);

        Assert.False(panel.HasPreview);
        Assert.True(panel.IsStale);
        Assert.Contains("Model changed", panel.StatusText, StringComparison.Ordinal);
        Assert.False(panel.PreviewCommand.CanExecute(null));
    }

    [Fact]
    public async Task MetadataEditAndSaveDoNotInvalidateTheCompiledModel()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var panel = DopingTestSupport.Preview(entry.Project);
        SetInputs(panel, "10", "10", "10", "0.01");
        await panel.CompileCommand.ExecuteAsync(null);
        Assert.True(panel.HasPreview);

        var edited = entry.Project with
        {
            Metadata = entry.Project.Metadata with { Name = "Metadata only" },
        };
        panel.RefreshProject(edited);

        Assert.True(panel.HasPreview);
        Assert.False(panel.IsStale);
    }

    [Fact]
    public async Task SameModelAndInputsReuseTheCompiledModelAndServicePreview()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        var fake = new FakeLatticePreviewSource(DopingTestSupport.RealSource());
        using var panel = DopingTestSupport.Preview(entry.Project, fake);
        SetInputs(panel, "10", "10", "10", "0.01");
        await panel.CompileCommand.ExecuteAsync(null);
        var preview = panel.Preview;
        var compileCalls = fake.CompileCalls;
        var previewCalls = fake.PreviewCalls;

        await panel.PreviewCommand.ExecuteAsync(null);

        Assert.Equal(compileCalls, fake.CompileCalls);
        Assert.Equal(previewCalls + 1, fake.PreviewCalls);
        Assert.Same(preview, panel.Preview);
    }

    [Fact]
    public async Task InputChangeIsDebouncedAndSupersedesTheEarlierPreview()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        var clock = new ManualTimeProvider();
        var real = DopingTestSupport.RealSource();
        ImmutableArray<DopingValue> last = [];
        var fake = new FakeLatticePreviewSource(real)
        {
            PreviewFactory = (project, compilation, request, dopings) =>
            {
                last = dopings;
                var preview = real.TryCreatePreview(project, compilation, request, dopings, out var diagnostics);
                return (preview, diagnostics);
            },
        };
        using var panel = DopingTestSupport.Preview(entry.Project, fake, clock);
        SetInputs(panel, "10", "10", "10", "0.01");
        await panel.CompileCommand.ExecuteAsync(null);
        var calls = fake.PreviewCalls;

        var row = Assert.Single(panel.Fractions);
        row.FractionText = "0.02";
        clock.Advance(TimeSpan.FromMilliseconds(100));
        Assert.Equal(calls, fake.PreviewCalls);

        clock.Advance(TimeSpan.FromMilliseconds(150));
        Assert.Equal(calls + 1, fake.PreviewCalls);
        Assert.Equal(0.02, Assert.Single(last).Fraction, 12);
        Assert.True(panel.HasPreview);
    }

    [Fact]
    public async Task PreviewNeverRunsWithoutACompiledModel()
    {
        var project = (await LatticeTestSupport.LoadCeriaReductionAsync()).Project;
        using var panel = DopingTestSupport.Preview(project);

        Assert.True(panel.CompileCommand.CanExecute(null));
        Assert.False(panel.PreviewCommand.CanExecute(null));
        Assert.Contains("Not compiled", panel.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task JobCountPreviewMatchesTheRealServiceForTheSampleTemplate()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "jobs", "ceria-temperature-sweep.mocprj");
        using var panel = DopingTestSupport.Preview(entry.Project);

        Assert.NotNull(panel.SelectedTemplate);
        Assert.NotNull(panel.SelectedSimulation);
        Assert.Equal(12, panel.JobCountDefault);
        Assert.Equal(6, panel.JobCountEffective);
        Assert.Equal(6, panel.JobCountTotal);
        Assert.True(panel.HasJobCountPreview);
    }

    [Fact]
    public async Task JobCountPreviewDisplaysTheFakeSourceCountsWithoutRecomputing()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "jobs", "ceria-temperature-sweep.mocprj");
        var template = entry.Project.JobTemplates.Single();
        var simulationId = template.Collections!.Value[0].SimulationId;
        var fake = new FakeLatticePreviewSource
        {
            JobCountFactory = (_, _, _) => (new JobCountPreview(simulationId, 7, 3, 9), []),
        };
        using var panel = DopingTestSupport.Preview(entry.Project, fake);

        Assert.True(fake.JobCountCalls > 0);
        Assert.Equal(7, panel.JobCountDefault);
        Assert.Equal(3, panel.JobCountEffective);
        Assert.Equal(9, panel.JobCountTotal);
        Assert.True(panel.HasJobCountPreview);
    }

    [Fact]
    public async Task JobCountPreviewFailureShowsDiagnosticsAndNoCounts()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "jobs", "ceria-temperature-sweep.mocprj");
        var fake = new FakeLatticePreviewSource
        {
            JobCountFactory = static (_, _, _) => (null, [new Diagnostic("JOB008", DiagnosticSeverity.Error, "Invalid count.")]),
        };
        using var panel = DopingTestSupport.Preview(entry.Project, fake);

        Assert.False(panel.HasJobCountPreview);
        Assert.NotNull(panel.JobCountError);
        Assert.Contains(panel.JobCountDiagnostics, row => row.Code == "JOB008");
    }

    private static void SetInputs(
        DopingPreviewViewModel panel,
        string a,
        string b,
        string c,
        string fraction)
    {
        panel.SupercellA = a;
        panel.SupercellB = b;
        panel.SupercellC = c;
        Assert.Single(panel.Fractions).FractionText = fraction;
    }
}
