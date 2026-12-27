// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Model.Jobs;
using Mocassin.Core.Model.Simulations;
using Mocassin.Packages.Jobs;
using Mocassin.Packages.Jobs.Preview;
using Mocassin.Packages.Projects.Validation;
using Mocassin.Symmetry.Energy;
using Mocassin.Symmetry.Structure;
using Mocassin.Symmetry.Transitions;

namespace Mocassin.App.Tests.Editors.Simulations;

/// <summary>
/// Pins the simulation preview panel: shared compile/statistics, job-count projection, runtime/memory projections,
/// staleness/cancellation, shortcut, and readiness gating.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class SimulationPreviewTests
{
    [Fact]
    public async Task CompileToPreviewUsesSharedCompilerAndShowsStatisticsForTheSelectedTemplateCells()
    {
        var entry = await SimulationTestSupport.LoadJobSampleAsync();
        var simulation = entry.Project.Model.Simulations.Single();
        ValidationOptions? seen = null;
        var fake = new FakeSimulationPreviewSource(SimulationTestSupport.RealSource())
        {
            StatisticsFactory = (project, options) =>
            {
                seen = options;
                var statistics = SimulationTestSupport.RealSource()
                    .TryCreateStatistics(project, options, out var diagnostics);
                return (statistics, diagnostics);
            },
        };
        using var editor = SimulationTestSupport.Editor(entry, fake);
        var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);
        var preview = detail.Preview;

        Assert.NotNull(preview.SelectedTemplate);
        await preview.CompileCommand.ExecuteAsync(null);

        Assert.True(preview.HasCompiled, preview.StatusText);
        Assert.Equal("Compiled.", preview.StatusText);
        Assert.NotNull(preview.Statistics);
        Assert.NotNull(seen);
        Assert.Equal(6, seen!.CellCountA);
        Assert.Equal(6, seen.CellCountB);
        Assert.Equal(6, seen.CellCountC);
        Assert.Equal("6 × 6 × 6", preview.CellCountsText);
        Assert.Contains("Estimated energy-table memory (advisory)", preview.MemoryEstimateText, StringComparison.Ordinal);
        Assert.Equal("Recompile", preview.CompileLabel);
    }

    [Fact]
    public async Task JobCountPreviewProjectsTheServiceDefaultEffectiveAndTotalCounts()
    {
        var entry = await SimulationTestSupport.LoadJobSampleAsync();
        var simulation = entry.Project.Model.Simulations.Single();
        using var editor = SimulationTestSupport.Editor(entry);
        var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);
        var preview = detail.Preview;

        Assert.Equal(12, preview.JobCountDefault);
        Assert.Equal(6, preview.JobCountEffective);
        Assert.Equal(6, preview.JobCountTotal);
        Assert.Equal("12", preview.JobCountDefaultText);
        Assert.Equal("6", preview.JobCountEffectiveText);
        Assert.Equal("6", preview.JobCountTotalText);
    }

    [Fact]
    public async Task JobCountPreviewUsesDiscriminatingFakeValuesWithoutRecomputing()
    {
        var entry = await SimulationTestSupport.LoadJobSampleAsync();
        var simulation = entry.Project.Model.Simulations.Single();
        var fake = new FakeSimulationPreviewSource(SimulationTestSupport.RealSource())
        {
            JobCountFactory = (_, template, simulationId) =>
                (new JobCountPreview(simulationId, 7, 3, 9), ImmutableArray<Diagnostic>.Empty),
        };
        using var editor = SimulationTestSupport.Editor(entry, fake);
        var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);
        var preview = detail.Preview;

        Assert.Equal(7, preview.JobCountDefault);
        Assert.Equal(3, preview.JobCountEffective);
        Assert.Equal(9, preview.JobCountTotal);
        Assert.Equal("7", preview.JobCountDefaultText);
        Assert.Equal("3", preview.JobCountEffectiveText);
        Assert.Equal("9", preview.JobCountTotalText);
        Assert.True(fake.JobCountCalls >= 1);
        Assert.NotEqual(simulation.JobCount, preview.JobCountDefault);
    }

    [Fact]
    public async Task JobCountPreviewFailureShowsDiagnosticsAndNoCounts()
    {
        var entry = await SimulationTestSupport.LoadJobSampleAsync();
        var simulation = entry.Project.Model.Simulations.Single();
        var fake = new FakeSimulationPreviewSource(SimulationTestSupport.RealSource())
        {
            JobCountFactory = (_, _, _) => (
                null,
                [new Diagnostic("JOB008", DiagnosticSeverity.Error, "Invalid job count.")]),
        };
        using var editor = SimulationTestSupport.Editor(entry, fake);
        var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);
        var preview = detail.Preview;

        Assert.True(preview.HasJobCountError);
        Assert.Contains("JOB008", preview.JobCountError!, StringComparison.Ordinal);
        Assert.Null(preview.JobCountDefault);
        Assert.Null(preview.JobCountEffective);
        Assert.Null(preview.JobCountTotal);
        Assert.Contains(preview.JobCountDiagnostics, row => row.Code == "JOB008");
        Assert.False(preview.HasJobCountPreview);
    }

    [Fact]
    public async Task CompileFailureShowsDiagnosticsAndClearsEveryPartialEstimate()
    {
        var entry = await SimulationTestSupport.LoadJobSampleAsync();
        var simulation = entry.Project.Model.Simulations.Single();
        var fake = new FakeSimulationPreviewSource(SimulationTestSupport.RealSource());
        using var editor = SimulationTestSupport.Editor(entry, fake);
        var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);
        var preview = detail.Preview;
        await preview.CompileCommand.ExecuteAsync(null);
        Assert.True(preview.HasCompiled);

        fake.CompileFactory = static (_, _) => LatticePreviewCompilation.Failed(
            [new Diagnostic("CMP001", DiagnosticSeverity.Error, "Compile failed.")]);
        await preview.CompileCommand.ExecuteAsync(null);

        Assert.False(preview.HasCompiled);
        Assert.Null(preview.Statistics);
        Assert.False(preview.HasStatistics);
        Assert.Equal("—", preview.MemoryEstimateText);
        Assert.Equal("—", preview.PositionsEstimateText);
        Assert.Contains(preview.Diagnostics, row => row.Code == "CMP001");
        Assert.Equal("Compile failed.", preview.StatusText);
    }

    [Fact]
    public async Task RuntimeHintUsesEffectiveJobsAndTargetMcsp()
    {
        var entry = await SimulationTestSupport.LoadJobSampleAsync();
        var simulation = entry.Project.Model.Simulations.Single();
        using var editor = SimulationTestSupport.Editor(entry);
        var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);
        var preview = detail.Preview;

        var total = simulation.TargetMcsp * 6;
        Assert.Contains(
            string.Create(
                CultureInfo.InvariantCulture,
                $"Target {simulation.TargetMcsp} MCSP per mobile particle × 6 job(s) = {total} MCSP total"),
            preview.RuntimeHintText,
            StringComparison.Ordinal);
        Assert.Contains(
            $"{((KineticSimulation)simulation).PreRunMcsp} MCSP pre-run",
            preview.RuntimeHintText,
            StringComparison.Ordinal);
        Assert.Contains("time limit", preview.RuntimeHintText, StringComparison.Ordinal);
        Assert.Equal("Advisory load hint; no wall-clock estimate.", preview.RuntimeHintLabel);
    }

    [Fact]
    public async Task MemoryEstimateMatchesTheSharedStatisticsServiceAtTemplateCells()
    {
        var entry = await SimulationTestSupport.LoadJobSampleAsync();
        var simulation = entry.Project.Model.Simulations.Single();
        using var editor = SimulationTestSupport.Editor(entry);
        var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);
        var preview = detail.Preview;
        await preview.CompileCommand.ExecuteAsync(null);

        var service = new ModelStatisticsService(
            new StructurePreviewService(),
            new EnergyPreviewService(),
            new TransitionPreviewService());
        var expected = service.TryCreate(
            entry.Project,
            new ValidationOptions
            {
                IncludeStatistics = true,
                CellCountA = 6,
                CellCountB = 6,
                CellCountC = 6,
            },
            out _);
        Assert.NotNull(expected);
        Assert.NotNull(preview.Statistics);
        Assert.Equal(expected!.EstimatedMemoryBytes, preview.Statistics!.EstimatedMemoryBytes);
        Assert.Equal(expected.EstimatedPositions, preview.Statistics.EstimatedPositions);
        Assert.Contains(
            expected.EstimatedMemoryBytes.ToString("N0", CultureInfo.InvariantCulture),
            preview.MemoryEstimateText,
            StringComparison.Ordinal);
        Assert.Contains("P1 × A×B×C", preview.PositionsEstimateText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ModelEditClearsCompiledPreviewAndMarksItStale()
    {
        var entry = await SimulationTestSupport.LoadJobSampleAsync();
        var simulation = entry.Project.Model.Simulations.Single();
        using var editor = SimulationTestSupport.Editor(entry);
        var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);
        var preview = detail.Preview;
        await preview.CompileCommand.ExecuteAsync(null);
        Assert.True(preview.HasCompiled);

        var result = entry.Session.EditCoordinator.Apply(
            "Edit simulation",
            (core, project) => core.UpdateSimulation(
                project,
                simulation with { TemperatureK = 900d }));
        Assert.Equal(Mocassin.App.ViewModels.Editing.EditApplyOutcome.Applied, result.Outcome);

        Assert.False(preview.HasCompiled);
        Assert.True(preview.IsStale);
        Assert.Null(preview.Statistics);
        Assert.Equal("Model changed — compile to preview again.", preview.StatusText);
        Assert.Equal("—", preview.MemoryEstimateText);
    }

    [Fact]
    public async Task MetadataEditAndSaveDoNotInvalidateCompiledPreview()
    {
        var entry = await SimulationTestSupport.LoadJobSampleAsync();
        var simulation = entry.Project.Model.Simulations.Single();
        using var editor = SimulationTestSupport.Editor(entry);
        var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);
        var preview = detail.Preview;
        await preview.CompileCommand.ExecuteAsync(null);
        Assert.True(preview.HasCompiled);

        var result = entry.Session.EditCoordinator.Apply(
            "Metadata",
            project => project with { Metadata = project.Metadata with { Name = "Metadata only" } });
        Assert.Equal(Mocassin.App.ViewModels.Editing.EditApplyOutcome.Applied, result.Outcome);
        Assert.True(preview.HasCompiled);
        Assert.False(preview.IsStale);

        entry.Session.Document.MarkSaved();
        entry.Session.EditCoordinator.NotifySaved();
        Assert.True(preview.HasCompiled);
        Assert.False(preview.IsStale);
    }

    [Fact]
    public async Task CompileCancellationDiscardsTheInFlightResultAndReenablesActions()
    {
        var entry = await SimulationTestSupport.LoadJobSampleAsync();
        var simulation = entry.Project.Model.Simulations.Single();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fake = new FakeSimulationPreviewSource(SimulationTestSupport.RealSource())
        {
            CompileFactory = (project, token) =>
            {
                started.TrySetResult();
                token.WaitHandle.WaitOne();
                token.ThrowIfCancellationRequested();
                return SimulationTestSupport.RealSource().Compile(project, token);
            },
        };
        using var editor = SimulationTestSupport.Editor(entry, fake);
        var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);
        var preview = detail.Preview;

        var task = preview.CompileCommand.ExecuteAsync(null);
        await started.Task;
        Assert.True(preview.IsCompiling);
        Assert.False(preview.CompileCommand.CanExecute(null));
        preview.CancelCommand.Execute(null);
        await task;

        Assert.False(preview.IsCompiling);
        Assert.Equal("Cancelled.", preview.StatusText);
        Assert.False(preview.HasCompiled);
        Assert.Null(preview.Statistics);
        Assert.True(preview.CompileCommand.CanExecute(null));
    }

    [Fact]
    public async Task DisposeCancelsInFlightCompileAndReleasesPreview()
    {
        var entry = await SimulationTestSupport.LoadJobSampleAsync();
        var simulation = entry.Project.Model.Simulations.Single();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tokenSeen = CancellationToken.None;
        var fake = new FakeSimulationPreviewSource(SimulationTestSupport.RealSource())
        {
            CompileFactory = (project, token) =>
            {
                tokenSeen = token;
                started.TrySetResult();
                token.WaitHandle.WaitOne();
                token.ThrowIfCancellationRequested();
                return SimulationTestSupport.RealSource().Compile(project, token);
            },
        };
        var editor = SimulationTestSupport.Editor(entry, fake);
        var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);
        var task = detail.Preview.CompileCommand.ExecuteAsync(null);
        await started.Task;
        Assert.True(detail.Preview.IsCompiling);

        editor.Dispose();
        await task;

        Assert.True(tokenSeen.IsCancellationRequested);
        Assert.False(detail.Preview.IsCompiling);
    }

    [Fact]
    public async Task ModelChangeDuringCompileEndsWithStaleMessageAndDiscardsResult()
    {
        var entry = await SimulationTestSupport.LoadJobSampleAsync();
        var simulation = entry.Project.Model.Simulations.Single();
        var jobReal = SimulationTestSupport.RealSource();
        var okCompilation = jobReal.Compile(entry.Project, CancellationToken.None);
        Assert.True(okCompilation.IsSuccess);
        var okStatistics = jobReal.TryCreateStatistics(
            entry.Project,
            new ValidationOptions { IncludeStatistics = true },
            out var statisticsDiagnostics);
        Assert.NotNull(okStatistics);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim(false);
        var fake = new FakeSimulationPreviewSource(jobReal)
        {
            CompileFactory = (_, _) =>
            {
                started.TrySetResult();
                release.Wait(CancellationToken.None);
                return okCompilation;
            },
            StatisticsFactory = (_, _) => (okStatistics, statisticsDiagnostics),
        };
        using var editor = SimulationTestSupport.Editor(entry, fake);
        var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);
        var preview = detail.Preview;
        var task = preview.CompileCommand.ExecuteAsync(null);
        await started.Task;
        Assert.True(preview.IsCompiling);

        var result = entry.Session.EditCoordinator.Apply(
            "Edit simulation during compile",
            (core, project) => core.UpdateSimulation(project, simulation with { TemperatureK = 900d }));
        Assert.Equal(Mocassin.App.ViewModels.Editing.EditApplyOutcome.Applied, result.Outcome);
        Assert.Equal("Model changed — compile to preview again.", preview.StatusText);
        Assert.True(preview.IsStale);
        Assert.False(preview.IsCompiling);

        release.Set();
        await task;

        Assert.Equal("Model changed — compile to preview again.", preview.StatusText);
        Assert.True(preview.IsStale);
        Assert.False(preview.HasCompiled);
        Assert.False(preview.IsCompiling);
        Assert.True(preview.CompileCommand.CanExecute(null));
    }

    [Fact]
    public async Task FilterHiddenRowKeepsDetailAndPreviewAcrossSecondApplyAndUndo()
    {
        var entry = await SimulationTestSupport.LoadJobSampleAsync();
        var simulation = entry.Project.Model.Simulations.Single();
        var originalTemperature = simulation.TemperatureK;
        var fake = new FakeSimulationPreviewSource(SimulationTestSupport.RealSource());
        using var editor = SimulationTestSupport.Editor(entry, fake);
        editor.Table.SearchText = simulation.Name;
        var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);
        var preview = detail.Preview;
        await preview.CompileCommand.ExecuteAsync(null);
        Assert.True(preview.HasCompiled);
        var startUndo = entry.Session.Document.UndoStack.Length;

        detail.Name = "Hidden rename";
        Assert.True(detail.ApplyCommand.CanExecute(null));
        detail.ApplyCommand.Execute(null);
        Assert.Equal(startUndo + 1, entry.Session.Document.UndoStack.Length);
        Assert.Equal(simulation.Name, editor.Table.SearchText);
        Assert.Equal(0, editor.Table.MatchCount);
        Assert.Null(editor.Table.SelectedRow);
        Assert.Same(detail, editor.Detail);
        Assert.Same(preview, detail.Preview);
        Assert.True(preview.CompileCommand.CanExecute(null));
        Assert.True(preview.IsStale);
        Assert.Equal("Hidden rename", detail.Name);

        detail.TemperatureText = "900";
        Assert.True(detail.ApplyCommand.CanExecute(null));
        detail.ApplyCommand.Execute(null);
        Assert.Equal(startUndo + 2, entry.Session.Document.UndoStack.Length);
        Assert.Equal(900d, entry.Project.Model.Simulations.Single().TemperatureK);
        Assert.Equal(0, editor.Table.MatchCount);
        Assert.Null(editor.Table.SelectedRow);
        Assert.Same(detail, editor.Detail);
        Assert.Same(preview, detail.Preview);
        Assert.True(preview.CompileCommand.CanExecute(null));
        Assert.True(preview.IsStale);
        Assert.Equal("Hidden rename", detail.Name);

        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal(originalTemperature, entry.Project.Model.Simulations.Single().TemperatureK);
        Assert.Equal(0, editor.Table.MatchCount);
        Assert.Same(detail, editor.Detail);
        Assert.Same(preview, detail.Preview);

        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal(simulation.Name, entry.Project.Model.Simulations.Single().Name);
        Assert.Equal(1, editor.Table.MatchCount);
        Assert.Equal(simulation.Id.Value, editor.Table.SelectedRow?.ObjectId);
        Assert.Same(detail, editor.Detail);
        Assert.Same(preview, detail.Preview);
        Assert.True(preview.CompileCommand.CanExecute(null));
        Assert.True(preview.IsStale);

        fake.CompileFactory = null;
        await preview.CompileCommand.ExecuteAsync(null);
        Assert.True(preview.HasCompiled, preview.StatusText);
    }

    [Fact]
    public async Task RemovingFilterHiddenSimulationDisposesOpenDetailAndPreview()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        var simulation = SimulationTestSupport.Kinetic(entry.Project, "Delete while hidden");
        var session = await SimulationTestSupport.RevalidatedSessionAsync(
            SimulationTestSupport.WithSimulation(entry.Project, simulation),
            entry.Path);
        var fake = new FakeSimulationPreviewSource(SimulationTestSupport.RealSource());
        using var editor = SimulationTestSupport.Editor(session, fake);
        editor.Table.SearchText = simulation.Name;
        var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);
        var preview = detail.Preview;

        detail.Name = "Deleted hidden name";
        Assert.True(detail.ApplyCommand.CanExecute(null));
        detail.ApplyCommand.Execute(null);
        Assert.Equal(0, editor.Table.MatchCount);
        Assert.Null(editor.Table.SelectedRow);
        Assert.Same(detail, editor.Detail);
        Assert.True(preview.CompileCommand.CanExecute(null));

        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tokenSeen = CancellationToken.None;
        fake.CompileFactory = (project, token) =>
        {
            tokenSeen = token;
            started.TrySetResult();
            token.WaitHandle.WaitOne(TimeSpan.FromSeconds(5));
            token.ThrowIfCancellationRequested();
            return SimulationTestSupport.RealSource().Compile(project, token);
        };
        var compileTask = preview.CompileCommand.ExecuteAsync(null);
        await started.Task;
        Assert.True(preview.IsCompiling);

        var result = session.EditCoordinator.Apply(
            "Remove hidden simulation",
            (core, project) => core.RemoveSimulation(project, simulation.Id));
        Assert.Equal(Mocassin.App.ViewModels.Editing.EditApplyOutcome.Applied, result.Outcome);
        await compileTask.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(tokenSeen.IsCancellationRequested);
        Assert.False(preview.IsCompiling);
        Assert.Null(editor.Detail);
        Assert.False(preview.CompileCommand.CanExecute(null));
    }

    [Fact]
    public async Task CreateJobTemplateShortcutCreatesOneMinimalTemplateAndSelectsIt()
    {
        var entry = await SimulationTestSupport.LoadJobSampleAsync();
        var simulation = entry.Project.Model.Simulations.Single();
        using var editor = SimulationTestSupport.Editor(entry);
        var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);
        var preview = detail.Preview;
        ModelPath? navigated = null;
        editor.NavigationRequested += (_, path) => navigated = path;
        var startUndo = entry.Session.Document.UndoStack.Length;
        var startCount = entry.Project.JobTemplates.Length;

        Assert.True(preview.CreateJobTemplateCommand.CanExecute(null));
        await preview.CreateJobTemplateCommand.ExecuteAsync(null);

        Assert.Equal(startCount + 1, entry.Project.JobTemplates.Length);
        var created = entry.Project.JobTemplates.Single(template => template.Name.StartsWith(
            simulation.Name + " jobs",
            StringComparison.Ordinal));
        Assert.Equal(created.Id, preview.SelectedTemplate?.Id);
        Assert.NotNull(navigated);
        Assert.Equal("jobTemplate", navigated!.Domain);
        Assert.Equal(created.Id.Value, navigated.ObjectId);
        var collection = Assert.Single(created.Collections!.Value);
        Assert.Equal("Default", collection.Name);
        Assert.Equal(simulation.Id, collection.SimulationId);
        Assert.Null(collection.BaseSettings);
        Assert.Null(collection.JobCountPerConfig);
        Assert.Null(collection.RngSeed);
        Assert.Empty(collection.Optimizers ?? []);
        var config = Assert.Single(collection.Configs!.Value);
        Assert.Equal("Default", config.Name);
        Assert.Equal(new LatticeRequest(10, 10, 10), config.Lattice);
        Assert.Null(config.Overrides);
        Assert.Empty(config.Dopings ?? []);
        Assert.Equal(startUndo + 1, entry.Session.Document.UndoStack.Length);

        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal(startCount, entry.Project.JobTemplates.Length);
    }

    [Fact]
    public async Task CreateJobTemplateShortcutRefusalShowsDiagnosticsAndLeavesUndoStackUnchanged()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        var simulation = SimulationTestSupport.Kinetic(entry.Project, "Capped");
        var templates = Enumerable.Range(0, 100)
            .Select(index => SimulationTestSupport.MinimalTemplate(simulation, $"Template {index + 1}"))
            .ToImmutableArray();
        var project = SimulationTestSupport.WithSimulation(entry.Project, simulation) with
        {
            JobTemplates = templates,
        };
        var session = await SimulationTestSupport.RevalidatedSessionAsync(project, entry.Path);
        using var editor = SimulationTestSupport.Editor(session);
        var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);
        var preview = detail.Preview;
        var undoDepth = session.Document.UndoStack.Length;

        await preview.CreateJobTemplateCommand.ExecuteAsync(null);

        Assert.Equal(100, session.Project.JobTemplates.Length);
        Assert.Equal(undoDepth, session.Document.UndoStack.Length);
        Assert.Contains(preview.Diagnostics, row => row.Code == "JOB020");
        Assert.Contains("refused", preview.ShortcutMessage ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CreateJobTemplateShortcutIsDisabledForANewFormAndInReadOnly()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        using (var editor = SimulationTestSupport.Editor(entry))
        {
            var newDetail = SimulationTestSupport.NewForm(editor);
            Assert.Equal("Save the simulation to preview.", newDetail.Preview.StatusText);
            Assert.False(newDetail.Preview.CreateJobTemplateCommand.CanExecute(null));
            Assert.False(newDetail.CreateJobTemplateCommand.CanExecute(null));
        }

        var simulation = SimulationTestSupport.Kinetic(entry.Project, "Read-only");
        var project = SimulationTestSupport.WithSimulation(entry.Project, simulation);
        var session = Mocassin.App.ViewModels.Projects.ProjectSession.CreateStandalone(
            project,
            entry.Path,
            isReadOnly: true);
        using var readOnlyEditor = SimulationTestSupport.Editor(session);
        var detail = SimulationTestSupport.SelectSimulation(readOnlyEditor, simulation.Id);
        Assert.False(detail.Preview.CreateJobTemplateCommand.CanExecute(null));
        Assert.False(detail.CreateJobTemplateCommand.CanExecute(null));
    }

    [Fact]
    public async Task ProductionPreviewSourceDelegatesToLatticePreviewHostAndModelStatisticsService()
    {
        var entry = await SimulationTestSupport.LoadJobSampleAsync();
        var simulation = entry.Project.Model.Simulations.Single();
        var template = entry.Project.JobTemplates[0];
        var source = SimulationTestSupport.RealSource();

        var compilation = source.Compile(entry.Project, CancellationToken.None);
        Assert.True(compilation.IsSuccess);
        var jobCount = source.TryCreateJobCountPreview(entry.Project, template, simulation.Id, out var jobDiagnostics);
        Assert.NotNull(jobCount);
        Assert.DoesNotContain(jobDiagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        Assert.Equal(12, jobCount!.DefaultJobCount);
        Assert.Equal(6, jobCount.EffectiveJobCount);
        Assert.Equal(6, jobCount.TotalJobs);
        var statistics = source.TryCreateStatistics(
            entry.Project,
            new ValidationOptions { IncludeStatistics = true, CellCountA = 6, CellCountB = 6, CellCountC = 6 },
            out var statsDiagnostics);
        Assert.NotNull(statistics);
        Assert.DoesNotContain(statsDiagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        Assert.Equal(6, statistics!.CellCountA);
    }
}
