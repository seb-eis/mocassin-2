// SPDX-License-Identifier: MIT

using Mocassin.Core.Model.Simulations;
using Mocassin.Core.Model.Transitions;

namespace Mocassin.App.Tests.Editors.Simulations;

/// <summary>
/// The 25C ceria acceptance: author KMC/MMC simulations with all settings and transitions, inspect inline
/// validation, and match the shared preview service job counts.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class SimulationAcceptanceTests
{
    [Fact]
    public async Task CeriaKmcSimulationCanBeCreatedWithAllSettingsAndTransitionsAndUndone()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        var startUndo = entry.Session.Document.UndoStack.Length;
        using var editor = SimulationTestSupport.Editor(entry);
        var detail = SimulationTestSupport.NewForm(editor);
        var transition = entry.Project.KineticTransitions[0];
        detail.Name = "Ceria KMC";
        detail.TemperatureText = "773";
        detail.TargetMcspText = "2000";
        detail.WriteOutCountText = "25";
        detail.TimeLimitSecondsText = "7200";
        detail.MinSuccessRateText = "12";
        detail.JobCountText = "24";
        detail.RngSeed = "ceria-kmc-seed";
        detail.Instruction = "ceria acceptance";
        detail.FlagNoSaving = true;
        detail.FlagUseFastExp = true;
        detail.PreRunMcspText = "150";
        detail.UseFixedNormalization = true;
        detail.NormalizationEnergyText = "2.5";
        detail.MaxAttemptFrequencyText = "1e13";
        detail.ElectricFieldModulusText = "2e7";
        detail.SelectedDirectionPreset = "[110]";
        detail.DirectionAText = "2";
        detail.TransitionOptions.Single().IsChecked = true;

        Assert.True(detail.ApplyCommand.CanExecute(null));
        detail.ApplyCommand.Execute(null);

        var simulation = Assert.IsType<KineticSimulation>(Assert.Single(entry.Project.Model.Simulations));
        Assert.Equal("Ceria KMC", simulation.Name);
        Assert.Equal(773d, simulation.TemperatureK);
        Assert.Equal(2000, simulation.TargetMcsp);
        Assert.Equal(25, simulation.WriteOutCount);
        Assert.Equal(7200, simulation.TimeLimitSeconds);
        Assert.Equal(12d, simulation.MinSuccessRate);
        Assert.Equal(24, simulation.JobCount);
        Assert.Equal("ceria-kmc-seed", simulation.RngSeed);
        Assert.Equal("ceria acceptance", simulation.Instruction);
        Assert.Equal(ExecutionFlags.NoSaving | ExecutionFlags.UseFastExp, simulation.Flags);
        Assert.Equal(150, simulation.PreRunMcsp);
        Assert.Equal(2.5d, simulation.NormalizationEnergyEv);
        Assert.Equal(1e13, simulation.MaxAttemptFrequencyHz);
        Assert.Equal(2e7, simulation.ElectricFieldModulusVm);
        Assert.Equal(new Mocassin.Core.Geometry.Fractional3(2, 1, 0), simulation.ElectricFieldDirection);
        Assert.Equal([TransitionRef.From(transition.Id)], simulation.TransitionIds.ToArray());
        Assert.Equal(startUndo + 1, entry.Session.Document.UndoStack.Length);

        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Empty(entry.Project.Model.Simulations);
        Assert.Equal(startUndo, entry.Session.Document.UndoStack.Length);
    }

    [Fact]
    public async Task CeriaMmcSimulationCanBeCreatedWithAllSettingsAndTransitionsAndUndone()
    {
        var entry = await SimulationTestSupport.LoadMmcAsync();
        var startUndo = entry.Session.Document.UndoStack.Length;
        using var editor = SimulationTestSupport.Editor(entry);
        var detail = SimulationTestSupport.NewForm(editor);
        var transition = entry.Project.MetropolisTransitions[0];
        detail.Kind = SimulationKind.Mmc;
        detail.Name = "Ceria MMC";
        detail.TemperatureText = "973";
        detail.TargetMcspText = "3000";
        detail.WriteOutCountText = "20";
        detail.TimeLimitSecondsText = "3600";
        detail.MinSuccessRateText = "15";
        detail.JobCountText = "16";
        detail.RngSeed = "ceria-mmc-seed";
        detail.Instruction = "ceria mmc acceptance";
        detail.FlagNoJumpLogging = true;
        detail.FlagDeterministic = true;
        detail.BreakToleranceText = "0.05";
        detail.BreakSampleLengthText = "2500";
        detail.BreakSampleIntervalText = "150";
        detail.ResultSampleText = "300";
        detail.TransitionOptions.Single().IsChecked = true;

        Assert.True(detail.ApplyCommand.CanExecute(null));
        detail.ApplyCommand.Execute(null);

        var simulation = Assert.IsType<MetropolisSimulation>(Assert.Single(entry.Project.Model.Simulations));
        Assert.Equal("Ceria MMC", simulation.Name);
        Assert.Equal(973d, simulation.TemperatureK);
        Assert.Equal(3000, simulation.TargetMcsp);
        Assert.Equal(20, simulation.WriteOutCount);
        Assert.Equal(3600, simulation.TimeLimitSeconds);
        Assert.Equal(15d, simulation.MinSuccessRate);
        Assert.Equal(16, simulation.JobCount);
        Assert.Equal("ceria-mmc-seed", simulation.RngSeed);
        Assert.Equal("ceria mmc acceptance", simulation.Instruction);
        Assert.Equal(ExecutionFlags.NoJumpLogging | ExecutionFlags.Deterministic, simulation.Flags);
        Assert.Equal(0.05d, simulation.BreakTolerance);
        Assert.Equal(2500, simulation.BreakSampleLengthMcsp);
        Assert.Equal(150, simulation.BreakSampleIntervalMcsp);
        Assert.Equal(300, simulation.ResultSampleMcsp);
        Assert.Equal([TransitionRef.From(transition.Id)], simulation.TransitionIds.ToArray());
        Assert.Equal(startUndo + 1, entry.Session.Document.UndoStack.Length);

        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Empty(entry.Project.Model.Simulations);
        Assert.Equal(startUndo, entry.Session.Document.UndoStack.Length);
    }

    [Fact]
    public async Task CeriaZeroFieldMismatchAndMissingTransitionsAreCaughtInline()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        using var editor = SimulationTestSupport.Editor(entry);
        var detail = SimulationTestSupport.NewForm(editor);
        detail.Name = "Invalid ceria";
        detail.DirectionAText = "0";
        detail.DirectionBText = "0";
        detail.DirectionCText = "0";
        detail.ElectricFieldModulusText = "1e7";

        Assert.True(detail.HasDirectionError);
        Assert.Contains("SIM007", detail.DirectionError!, StringComparison.Ordinal);
        Assert.True(detail.HasNoTransitionsWarning);
        Assert.Contains("SIM003", detail.NoTransitionsWarning, StringComparison.Ordinal);
        Assert.False(detail.ApplyCommand.CanExecute(null));
        var result = detail.Commit();
        Assert.False(result.HasChange);
        Assert.Empty(entry.Project.Model.Simulations);
        Assert.Empty(entry.Session.Document.UndoStack);
    }

    [Fact]
    public async Task CeriaPreviewJobCountMatchesTheSharedServiceForTheJobSample()
    {
        var entry = await SimulationTestSupport.LoadJobSampleAsync();
        var simulation = entry.Project.Model.Simulations.Single();
        using var editor = SimulationTestSupport.Editor(entry);
        var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);
        var preview = detail.Preview;

        Assert.Equal(12, preview.JobCountDefault);
        Assert.Equal(6, preview.JobCountEffective);
        Assert.Equal(6, preview.JobCountTotal);
        await preview.CompileCommand.ExecuteAsync(null);
        Assert.True(preview.HasCompiled, preview.StatusText);
        Assert.NotNull(preview.Statistics);
        Assert.Equal("12", preview.JobCountDefaultText);
        Assert.Equal("6", preview.JobCountEffectiveText);
        Assert.Equal("6", preview.JobCountTotalText);
    }
}
