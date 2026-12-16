// SPDX-License-Identifier: MIT

using System.Globalization;
using Mocassin.App.ViewModels.Editing;
using Mocassin.Core.Geometry;
using Mocassin.Core.Model.Simulations;
using Mocassin.Symmetry.Geometry;

namespace Mocassin.App.Tests.Editors.Simulations;

/// <summary>
/// Pins the simulation add form, common/KMC/MMC settings, defaults, canonicalization, and the field preview.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class SimulationFormTests
{
    [Fact]
    public async Task AddFormChoosesKmcOrMmcKindAndAppliesDefaultsAsOneUndoEntry()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        using var editor = SimulationTestSupport.Editor(entry);
        var startUndo = entry.Session.Document.UndoStack.Length;
        var detail = SimulationTestSupport.NewForm(editor);

        Assert.True(detail.IsNew);
        Assert.True(detail.IsNewDetail);
        Assert.Equal(SimulationKind.Kmc, detail.Kind);
        Assert.Equal("Simulation 1", detail.Name);
        Assert.Equal(1000d, Parse(detail.TemperatureText));
        Assert.Equal(1000, long.Parse(detail.TargetMcspText, CultureInfo.InvariantCulture));
        Assert.Equal(100, int.Parse(detail.WriteOutCountText, CultureInfo.InvariantCulture));
        Assert.Equal(31536000, long.Parse(detail.TimeLimitSecondsText, CultureInfo.InvariantCulture));
        Assert.Equal(string.Empty, detail.MinSuccessRateText);
        Assert.Equal(12, int.Parse(detail.JobCountText, CultureInfo.InvariantCulture));
        Assert.Equal(100, long.Parse(detail.PreRunMcspText, CultureInfo.InvariantCulture));
        Assert.False(detail.UseFixedNormalization);
        Assert.Equal(1e7, Parse(detail.ElectricFieldModulusText));
        Assert.Equal("[100]", detail.SelectedDirectionPreset);
        Assert.Empty(detail.StagedTransitions);

        detail.Kind = SimulationKind.Mmc;
        Assert.True(detail.IsMmc);
        Assert.False(detail.IsKmc);
        Assert.Equal("0", detail.BreakToleranceText);
        Assert.Equal("1000", detail.BreakSampleLengthText);
        Assert.Equal("100", detail.BreakSampleIntervalText);
        Assert.Equal("200", detail.ResultSampleText);
        detail.Name = "MMC run";
        Assert.True(detail.ApplyCommand.CanExecute(null));
        detail.ApplyCommand.Execute(null);

        var added = Assert.Single(entry.Project.Model.Simulations);
        Assert.Equal(SimulationKind.Mmc, added.Kind);
        Assert.Equal("MMC run", added.Name);
        Assert.Equal(1000d, added.TemperatureK);
        Assert.Equal(1000, added.TargetMcsp);
        Assert.Equal(12, added.JobCount);
        Assert.Equal(0d, ((MetropolisSimulation)added).BreakTolerance);
        Assert.Equal(1000, ((MetropolisSimulation)added).BreakSampleLengthMcsp);
        Assert.Equal(startUndo + 1, entry.Session.Document.UndoStack.Length);
        Assert.Equal(added.Id.Value, editor.Table.SelectedRow?.ObjectId);

        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Empty(entry.Project.Model.Simulations);
        Assert.Equal(startUndo, entry.Session.Document.UndoStack.Length);

        var kmc = SimulationTestSupport.NewForm(editor);
        kmc.Name = "KMC run";
        Assert.True(kmc.ApplyCommand.CanExecute(null));
        kmc.ApplyCommand.Execute(null);
        var kinetic = Assert.IsType<KineticSimulation>(Assert.Single(entry.Project.Model.Simulations));
        Assert.Equal(100, kinetic.PreRunMcsp);
        Assert.Null(kinetic.NormalizationEnergyEv);
    }

    [Fact]
    public async Task CommonSettingsAcceptExpressionsAndUnitsAndFormatsRoundTrip()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        using var editor = SimulationTestSupport.Editor(entry);
        var detail = SimulationTestSupport.NewForm(editor);
        detail.Name = "Expression run";
        detail.TemperatureText = "2 * 500";
        detail.TargetMcspText = "2^10";
        detail.WriteOutCountText = "10 / 2";
        detail.TimeLimitSecondsText = "60 * 60";
        detail.MinSuccessRateText = "5";
        detail.JobCountText = "24";
        detail.RngSeed = "seed-1";
        detail.Instruction = "line one\nline two";
        detail.FlagNoSaving = true;
        detail.FlagUseFastExp = true;

        Assert.Contains("SIM037", detail.MinSuccessRateWarning!, StringComparison.Ordinal);
        Assert.True(detail.ApplyCommand.CanExecute(null));
        detail.ApplyCommand.Execute(null);

        var simulation = Assert.Single(entry.Project.Model.Simulations);
        Assert.Equal(1000d, simulation.TemperatureK);
        Assert.Equal(1024, simulation.TargetMcsp);
        Assert.Equal(5, simulation.WriteOutCount);
        Assert.Equal(3600, simulation.TimeLimitSeconds);
        Assert.Equal(5d, simulation.MinSuccessRate);
        Assert.Equal(24, simulation.JobCount);
        Assert.Equal("seed-1", simulation.RngSeed);
        Assert.Equal("line one\nline two", simulation.Instruction);
        Assert.True(simulation.Flags.HasFlag(ExecutionFlags.NoSaving));
        Assert.True(simulation.Flags.HasFlag(ExecutionFlags.UseFastExp));
        Assert.False(simulation.Flags.HasFlag(ExecutionFlags.Deterministic));

        var reopened = SimulationTestSupport.SelectSimulation(editor, simulation.Id);
        Assert.Equal("1000", reopened.TemperatureText);
        Assert.Equal("1024", reopened.TargetMcspText);
        Assert.Equal("5", reopened.WriteOutCountText);
        Assert.Equal("3600", reopened.TimeLimitSecondsText);
        Assert.Equal("5", reopened.MinSuccessRateText);
        Assert.Equal("24", reopened.JobCountText);
        Assert.Equal("seed-1", reopened.RngSeed);
        Assert.Equal("line one\nline two", reopened.Instruction);
    }

    [Fact]
    public async Task OptionalFieldsEmptyOrZeroCanonicalizeToNull()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        using var editor = SimulationTestSupport.Editor(entry);
        var detail = SimulationTestSupport.NewForm(editor);
        detail.Name = "Canonical";
        detail.TimeLimitSecondsText = string.Empty;
        detail.MinSuccessRateText = "0";
        detail.RngSeed = string.Empty;
        detail.Instruction = string.Empty;
        detail.UseFixedNormalization = true;
        detail.NormalizationEnergyText = "0";

        Assert.True(detail.ApplyCommand.CanExecute(null));
        detail.ApplyCommand.Execute(null);

        var simulation = Assert.IsType<KineticSimulation>(Assert.Single(entry.Project.Model.Simulations));
        Assert.Null(simulation.TimeLimitSeconds);
        Assert.Null(simulation.MinSuccessRate);
        Assert.Null(simulation.RngSeed);
        Assert.Null(simulation.Instruction);
        Assert.Null(simulation.NormalizationEnergyEv);
    }

    [Fact]
    public async Task KmcSettingsDefaultsPresetsAndAutoOrFixedNormalization()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        using var editor = SimulationTestSupport.Editor(entry);
        var detail = SimulationTestSupport.NewForm(editor);
        detail.Name = "KMC preset";

        Assert.Equal("100", detail.PreRunMcspText);
        Assert.False(detail.UseFixedNormalization);
        Assert.Null(detail.NormalizationError);
        detail.SelectedDirectionPreset = "[110]";
        Assert.Equal("1", detail.DirectionAText);
        Assert.Equal("1", detail.DirectionBText);
        Assert.Equal("0", detail.DirectionCText);
        detail.DirectionAText = "2";
        Assert.Equal("Custom", detail.SelectedDirectionPreset);

        detail.UseFixedNormalization = true;
        detail.NormalizationEnergyText = string.Empty;
        Assert.Contains("Enter a normalization energy", detail.NormalizationError!, StringComparison.Ordinal);
        Assert.False(detail.ApplyCommand.CanExecute(null));
        detail.NormalizationEnergyText = "-1";
        Assert.Contains("SIM014", detail.NormalizationError!, StringComparison.Ordinal);
        Assert.False(detail.ApplyCommand.CanExecute(null));
        detail.NormalizationEnergyText = "12";
        Assert.Contains("SIM034", detail.NormalizationWarning!, StringComparison.Ordinal);
        Assert.True(detail.ApplyCommand.CanExecute(null));
        detail.ApplyCommand.Execute(null);
        var simulation = Assert.IsType<KineticSimulation>(Assert.Single(entry.Project.Model.Simulations));
        Assert.Equal(12d, simulation.NormalizationEnergyEv);
        Assert.Equal(new Fractional3(2, 1, 0), simulation.ElectricFieldDirection);

        var reopened = SimulationTestSupport.SelectSimulation(editor, simulation.Id);
        reopened.UseFixedNormalization = false;
        Assert.Equal(string.Empty, reopened.NormalizationEnergyText);
        Assert.Null(reopened.NormalizationError);
        reopened.ApplyCommand.Execute(null);
        Assert.Null(entry.Project.Find(simulation.Id) is KineticSimulation k ? k.NormalizationEnergyEv : 1d);
    }

    [Fact]
    public async Task FixedZeroNormalizationCanonicalizesToNullAndReopensAutomatic()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        using var editor = SimulationTestSupport.Editor(entry);
        var detail = SimulationTestSupport.NewForm(editor);
        detail.Name = "Zero normalization";
        detail.UseFixedNormalization = true;
        detail.NormalizationEnergyText = "0";

        Assert.Null(detail.NormalizationError);
        Assert.True(detail.ApplyCommand.CanExecute(null));
        detail.ApplyCommand.Execute(null);

        var simulation = Assert.IsType<KineticSimulation>(Assert.Single(entry.Project.Model.Simulations));
        Assert.Null(simulation.NormalizationEnergyEv);
        Assert.False(detail.UseFixedNormalization);
        Assert.Equal(string.Empty, detail.NormalizationEnergyText);
    }

    [Fact]
    public async Task KmcFieldPreviewShowsNormalizedCartesianDirectionAndFieldVector()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        using var editor = SimulationTestSupport.Editor(entry);
        var detail = SimulationTestSupport.NewForm(editor);
        detail.ElectricFieldModulusText = "1000";
        detail.SelectedDirectionPreset = "[111]";

        Assert.True(CellGeometry.TryCreate(entry.Project.Structure.Cell, out var geometry, out _));
        var cartesian = geometry!.ToCartesian(new Fractional3(1, 1, 1));
        var expectedUnit = cartesian / cartesian.Length;
        Assert.NotNull(detail.NormalizedDirection);
        Assert.NotNull(detail.FieldVector);
        Assert.Equal(expectedUnit.X, detail.NormalizedDirection!.Value.X, 9);
        Assert.Equal(expectedUnit.Y, detail.NormalizedDirection.Value.Y, 9);
        Assert.Equal(expectedUnit.Z, detail.NormalizedDirection.Value.Z, 9);
        Assert.Equal(expectedUnit.X * 1000, detail.FieldVector!.Value.X, 9);
        Assert.Contains("Normalized Cartesian direction", detail.FieldPreviewText, StringComparison.Ordinal);
        Assert.Contains("V/m", detail.FieldVectorText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ZeroDirectionWithNonZeroModulusShowsSim007AndClearsUnitVector()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        using var editor = SimulationTestSupport.Editor(entry);
        var detail = SimulationTestSupport.NewForm(editor);
        detail.Name = "Zero direction";
        detail.DirectionAText = "0";
        detail.DirectionBText = "0";
        detail.DirectionCText = "0";
        detail.ElectricFieldModulusText = "1e7";
        var rejected = 0;
        entry.Session.EditCoordinator.EditRejected += (_, _) => rejected++;

        Assert.Contains("SIM007", detail.DirectionError!, StringComparison.Ordinal);
        Assert.False(detail.ApplyCommand.CanExecute(null));
        Assert.Null(detail.NormalizedDirection);
        Assert.Null(detail.FieldVector);
        Assert.Contains("Direction is zero", detail.FieldPreviewText, StringComparison.Ordinal);
        var result = detail.Commit();
        Assert.False(result.HasChange);
        Assert.Equal(0, rejected);
        Assert.Empty(entry.Project.Model.Simulations);
    }

    [Fact]
    public async Task ZeroModulusWithZeroDirectionIsValidAndShowsZeroField()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        using var editor = SimulationTestSupport.Editor(entry);
        var detail = SimulationTestSupport.NewForm(editor);
        detail.Name = "Zero field";
        detail.DirectionAText = "0";
        detail.DirectionBText = "0";
        detail.DirectionCText = "0";
        detail.ElectricFieldModulusText = "0";

        Assert.Null(detail.DirectionError);
        Assert.True(detail.IsFormValid);
        Assert.True(detail.ApplyCommand.CanExecute(null));
        Assert.Null(detail.NormalizedDirection);
        Assert.Equal(new Cartesian3(0, 0, 0), detail.FieldVector);
        Assert.Contains("(0, 0, 0) V/m", detail.FieldPreviewText, StringComparison.Ordinal);
        detail.ApplyCommand.Execute(null);
        var simulation = Assert.IsType<KineticSimulation>(Assert.Single(entry.Project.Model.Simulations));
        Assert.Equal(0d, simulation.ElectricFieldModulusVm);
        Assert.Equal(Fractional3.Zero, simulation.ElectricFieldDirection);
    }

    [Fact]
    public async Task MmcSettingsDefaultsAndEquilibriumExplanationMentionsZeroDisables()
    {
        var entry = await SimulationTestSupport.LoadMmcAsync();
        using var editor = SimulationTestSupport.Editor(entry);
        var detail = SimulationTestSupport.NewForm(editor);
        detail.Kind = SimulationKind.Mmc;
        detail.Name = "MMC settings";

        Assert.Equal("0", detail.BreakToleranceText);
        Assert.Equal("1000", detail.BreakSampleLengthText);
        Assert.Equal("100", detail.BreakSampleIntervalText);
        Assert.Equal("200", detail.ResultSampleText);
        Assert.Contains("break tolerance of 0 disables", detail.MmcEquilibriumExplanation, StringComparison.Ordinal);
        detail.BreakToleranceText = "1.5";
        Assert.Contains("SIM016", detail.BreakToleranceError!, StringComparison.Ordinal);
        Assert.False(detail.ApplyCommand.CanExecute(null));
        detail.BreakToleranceText = "0.5";
        Assert.Contains("SIM030", detail.BreakToleranceWarning!, StringComparison.Ordinal);
        Assert.True(detail.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public async Task RestoreDefaultsStagesSettingsOnlyAndAppliesAsOneUndoEntry()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        var original = SimulationTestSupport.Kinetic(entry.Project, "Custom name") with
        {
            TemperatureK = 450,
            JobCount = 44,
            PreRunMcsp = 99,
            Flags = ExecutionFlags.Deterministic,
        };
        var session = await SimulationTestSupport.RevalidatedSessionAsync(
            SimulationTestSupport.WithSimulation(entry.Project, original),
            entry.Path);
        using var editor = SimulationTestSupport.Editor(session);
        var detail = SimulationTestSupport.SelectSimulation(editor, original.Id);
        var startUndo = session.Document.UndoStack.Length;
        var transitions = detail.StagedTransitions.ToArray();

        detail.RestoreDefaultsCommand.Execute(null);

        Assert.True(detail.HasUncommittedChanges);
        Assert.Equal("1000", detail.TemperatureText);
        Assert.Equal("12", detail.JobCountText);
        Assert.Equal("100", detail.PreRunMcspText);
        Assert.False(detail.FlagDeterministic);
        Assert.Equal("Custom name", detail.Name);
        Assert.Equal(transitions, detail.StagedTransitions);
        Assert.Equal(450d, session.Project.Model.Simulations.Single().TemperatureK);
        Assert.True(detail.ApplyCommand.CanExecute(null));
        detail.ApplyCommand.Execute(null);
        var updated = Assert.IsType<KineticSimulation>(session.Project.Model.Simulations.Single());
        Assert.Equal(1000d, updated.TemperatureK);
        Assert.Equal(12, updated.JobCount);
        Assert.Equal(100, updated.PreRunMcsp);
        Assert.Equal("Custom name", updated.Name);
        Assert.Equal(startUndo + 1, session.Document.UndoStack.Length);
    }

    [Fact]
    public async Task ExistingSimulationCanonicalNoOpApplyRefreshesCanonicalDisplay()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        var simulation = SimulationTestSupport.Kinetic(entry.Project, "Canonical no-op") with
        {
            NormalizationEnergyEv = null,
            MinSuccessRate = null,
        };
        var session = await SimulationTestSupport.RevalidatedSessionAsync(
            SimulationTestSupport.WithSimulation(entry.Project, simulation),
            entry.Path);
        using var editor = SimulationTestSupport.Editor(session);
        var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);
        var undoDepth = session.Document.UndoStack.Length;
        detail.UseFixedNormalization = true;
        detail.NormalizationEnergyText = "0";
        detail.MinSuccessRateText = "0";

        Assert.True(detail.ApplyCommand.CanExecute(null));
        var result = detail.Commit();

        Assert.Equal(EditApplyOutcome.Applied, result.Outcome);
        Assert.False(result.HasChange);
        Assert.Equal(undoDepth, session.Document.UndoStack.Length);
        Assert.False(detail.UseFixedNormalization);
        Assert.Equal(string.Empty, detail.NormalizationEnergyText);
        Assert.Equal(string.Empty, detail.MinSuccessRateText);
    }

    [Fact]
    public async Task MultilineInstructionKeepsEnterForNewlineAndCommitsOnCtrlEnter()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        using var editor = SimulationTestSupport.Editor(entry);
        var detail = SimulationTestSupport.NewForm(editor);
        detail.Name = "Multiline";
        detail.Instruction = "first line\nsecond line";

        Assert.Equal("first line\nsecond line", detail.Instruction);
        Assert.True(detail.ApplyCommand.CanExecute(null));
        detail.ApplyCommand.Execute(null);
        Assert.Equal(
            "first line\nsecond line",
            Assert.Single(entry.Project.Model.Simulations).Instruction);
    }

    private static double Parse(string text) =>
        double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
}
