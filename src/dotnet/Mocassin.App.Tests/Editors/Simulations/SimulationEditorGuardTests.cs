// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors.Simulations;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Simulations;
using Mocassin.Core.Model.Transitions;
using Mocassin.Core.Project;

namespace Mocassin.App.Tests.Editors.Simulations;

/// <summary>
/// Pins the local field guards, kind immutability, dependent delete, execution flags, and loaded-invalid
/// transition references.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class SimulationEditorGuardTests
{
    [Fact]
    public async Task DuplicateOrEmptyNameShowsSim009AndCannotReachTheCoordinator()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        var existing = SimulationTestSupport.Kinetic(entry.Project, "Simulation 1");
        var session = await SimulationTestSupport.RevalidatedSessionAsync(
            SimulationTestSupport.WithSimulation(entry.Project, existing),
            entry.Path);
        using var editor = SimulationTestSupport.Editor(session);
        var detail = SimulationTestSupport.NewForm(editor);
        var rejected = 0;
        session.EditCoordinator.EditRejected += (_, _) => rejected++;
        var undoDepth = session.Document.UndoStack.Length;

        Assert.Equal("Simulation 2", detail.Name);
        detail.Name = "simulation 1";
        Assert.Contains("SIM009", detail.NameError!, StringComparison.Ordinal);
        Assert.False(detail.ApplyCommand.CanExecute(null));
        detail.Name = "   ";
        Assert.Contains("SIM009", detail.NameError!, StringComparison.Ordinal);
        Assert.False(detail.ApplyCommand.CanExecute(null));
        var result = detail.Commit();
        Assert.False(result.HasChange);
        Assert.Equal(0, rejected);
        Assert.Equal(undoDepth, session.Document.UndoStack.Length);
        Assert.Single(session.Project.Model.Simulations);
    }

    [Fact]
    public async Task OutOfRangeSettingsShowSimCodesAndDisableApply()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        using var editor = SimulationTestSupport.Editor(entry);
        var detail = SimulationTestSupport.NewForm(editor);
        detail.Name = "Guard checks";

        detail.TemperatureText = "0";
        Assert.Contains("SIM004", detail.TemperatureError!, StringComparison.Ordinal);
        Assert.False(detail.ApplyCommand.CanExecute(null));
        detail.TemperatureText = "50";
        Assert.Contains("SIM024", detail.TemperatureWarning!, StringComparison.Ordinal);
        Assert.True(detail.ApplyCommand.CanExecute(null));
        detail.TemperatureText = "1000";

        detail.TargetMcspText = "0";
        Assert.Contains("SIM005", detail.TargetMcspError!, StringComparison.Ordinal);
        detail.TargetMcspText = "2000";
        Assert.Contains("SIM025", detail.TargetMcspWarning!, StringComparison.Ordinal);
        detail.TargetMcspText = "1000";

        detail.WriteOutCountText = "1001";
        Assert.Contains("SIM010", detail.WriteOutCountError!, StringComparison.Ordinal);
        detail.WriteOutCountText = "2";
        Assert.Contains("SIM028", detail.WriteOutCountWarning!, StringComparison.Ordinal);
        detail.WriteOutCountText = "100";

        detail.TimeLimitSecondsText = "0";
        Assert.Contains("SIM011", detail.TimeLimitError!, StringComparison.Ordinal);
        detail.TimeLimitSecondsText = "3600";

        detail.MinSuccessRateText = "-1";
        Assert.Contains("SIM012", detail.MinSuccessRateError!, StringComparison.Ordinal);
        detail.MinSuccessRateText = "5";
        Assert.Contains("SIM037", detail.MinSuccessRateWarning!, StringComparison.Ordinal);
        detail.MinSuccessRateText = string.Empty;

        detail.JobCountText = "0";
        Assert.Contains("SIM006", detail.JobCountError!, StringComparison.Ordinal);
        detail.JobCountText = "2";
        Assert.Contains("SIM026", detail.JobCountWarning!, StringComparison.Ordinal);
        detail.JobCountText = "12";

        detail.RngSeed = new string('a', 101);
        Assert.Contains("SIM020", detail.RngSeedError!, StringComparison.Ordinal);
        detail.RngSeed = string.Empty;

        detail.PreRunMcspText = "-1";
        Assert.Contains("SIM008", detail.PreRunError!, StringComparison.Ordinal);
        detail.PreRunMcspText = "2000";
        Assert.Contains("SIM027", detail.PreRunWarning!, StringComparison.Ordinal);
        detail.PreRunMcspText = "100";

        detail.UseFixedNormalization = true;
        detail.NormalizationEnergyText = "-1";
        Assert.Contains("SIM014", detail.NormalizationError!, StringComparison.Ordinal);
        detail.NormalizationEnergyText = "12";
        Assert.Contains("SIM034", detail.NormalizationWarning!, StringComparison.Ordinal);
        detail.NormalizationEnergyText = "1";
        detail.UseFixedNormalization = false;

        detail.MaxAttemptFrequencyText = "0";
        Assert.Contains("SIM015", detail.MaxAttemptFrequencyError!, StringComparison.Ordinal);
        detail.MaxAttemptFrequencyText = "1e12";

        detail.ElectricFieldModulusText = "-1";
        Assert.Contains("SIM013", detail.FieldModulusError!, StringComparison.Ordinal);
        detail.ElectricFieldModulusText = "1";
        Assert.Contains("SIM029", detail.FieldModulusWarning!, StringComparison.Ordinal);
        detail.ElectricFieldModulusText = "1e7";

        detail.Kind = SimulationKind.Mmc;
        detail.BreakToleranceText = "2";
        Assert.Contains("SIM016", detail.BreakToleranceError!, StringComparison.Ordinal);
        detail.BreakToleranceText = "0.2";
        Assert.Contains("SIM030", detail.BreakToleranceWarning!, StringComparison.Ordinal);
        detail.BreakToleranceText = "0";
        detail.BreakSampleLengthText = "-1";
        Assert.Contains("SIM017", detail.BreakSampleLengthError!, StringComparison.Ordinal);
        detail.BreakSampleLengthText = "20000";
        Assert.Contains("SIM031", detail.BreakSampleLengthWarning!, StringComparison.Ordinal);
        detail.BreakSampleLengthText = "1000";
        detail.BreakSampleIntervalText = "0";
        Assert.Contains("SIM018", detail.BreakSampleIntervalError!, StringComparison.Ordinal);
        detail.BreakSampleIntervalText = "200";
        Assert.Contains("SIM032", detail.BreakSampleIntervalWarning!, StringComparison.Ordinal);
        detail.BreakSampleIntervalText = "100";
        detail.ResultSampleText = "-1";
        Assert.Contains("SIM019", detail.ResultSampleError!, StringComparison.Ordinal);
        detail.ResultSampleText = "20000";
        Assert.Contains("SIM033", detail.ResultSampleWarning!, StringComparison.Ordinal);
        detail.ResultSampleText = "200";

        // Core agreement for the same invalid candidate.
        var simulation = new MetropolisSimulation
        {
            Id = SimulationId.New(),
            Name = "Core guard",
            BreakTolerance = 2,
        };
        var core = new ProjectEditor().AddSimulation(entry.Project, simulation);
        Assert.False(core.IsSuccess);
        Assert.Contains(core.Diagnostics, diagnostic => diagnostic.Code == "SIM016");
    }

    [Fact]
    public async Task NonFiniteAndNonIntegralExpressionsShowInlineErrorsAndDoNotRound()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        using var editor = SimulationTestSupport.Editor(entry);
        var detail = SimulationTestSupport.NewForm(editor);
        detail.Name = "Expression guard";
        detail.TargetMcspText = "1.5";
        Assert.Contains("whole number", detail.TargetMcspError!, StringComparison.OrdinalIgnoreCase);
        Assert.False(detail.ApplyCommand.CanExecute(null));
        detail.TargetMcspText = "sqrt(-1)";
        Assert.NotNull(detail.TargetMcspError);
        Assert.False(detail.ApplyCommand.CanExecute(null));
        var result = detail.Commit();
        Assert.False(result.HasChange);
        Assert.Empty(entry.Project.Model.Simulations);
    }

    [Fact]
    public async Task ExecutionFlagsOnlyExposeAuthoredBitsAndLoadedInvalidBitsNeedExplicitRepair()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        var simulation = SimulationTestSupport.Kinetic(entry.Project, "Invalid flags");
        var session = await SimulationTestSupport.RevalidatedSessionAsync(
            SimulationTestSupport.WithSimulation(entry.Project, simulation),
            entry.Path);
        using var editor = SimulationTestSupport.Editor(session);
        var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);
        var flagsField = typeof(SimulationDetailViewModel).GetField(
            "flags",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        flagsField.SetValue(detail, ExecutionFlags.NoSaving | (ExecutionFlags)16);
        detail.Instruction = "trigger validation";
        detail.Instruction = string.Empty;

        Assert.Contains("SIM035", detail.ExecutionFlagsError!, StringComparison.Ordinal);
        Assert.False(detail.ApplyCommand.CanExecute(null));
        Assert.True(detail.FlagNoSaving);
        Assert.True(detail.HasInvalidFlags);
        Assert.True(detail.ClearInvalidFlagsCommand.CanExecute(null));

        detail.ClearInvalidFlagsCommand.Execute(null);
        Assert.Null(detail.ExecutionFlagsError);
        Assert.False(detail.HasInvalidFlags);
        Assert.True(detail.FlagNoSaving);
        Assert.True(detail.ApplyCommand.CanExecute(null));
        detail.ApplyCommand.Execute(null);
        var updated = session.Project.Model.Simulations.Single();
        Assert.Equal(ExecutionFlags.NoSaving, updated.Flags);
    }

    [Fact]
    public async Task SimulationKindIsReadOnlyOnExistingRowsAndUpdateSimulationRejectsAKindChange()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        var simulation = SimulationTestSupport.Kinetic(entry.Project, "Kind fixed");
        var session = await SimulationTestSupport.RevalidatedSessionAsync(
            SimulationTestSupport.WithSimulation(entry.Project, simulation),
            entry.Path);
        using var editor = SimulationTestSupport.Editor(session);
        var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);

        detail.Kind = SimulationKind.Mmc;
        Assert.Equal(SimulationKind.Kmc, detail.Kind);
        Assert.Equal("KMC", detail.KindText);
        Assert.False(detail.IsNew);

        var replacement = new MetropolisSimulation
        {
            Id = simulation.Id,
            Name = simulation.Name,
        };
        var result = new ProjectEditor().UpdateSimulation(session.Project, replacement);
        Assert.False(result.IsSuccess);
        Assert.Contains(
            result.Diagnostics,
            diagnostic => diagnostic.Code == ProjectDiagnosticCodes.InvalidDocument
                && diagnostic.Path?.Property == "kind");
    }

    [Fact]
    public async Task SimulationDeleteIsBlockedByAJobTemplateAndNamesIt()
    {
        var entry = await SimulationTestSupport.LoadJobSampleAsync();
        var simulation = entry.Project.Model.Simulations.Single();
        using var editor = SimulationTestSupport.Editor(entry);
        SimulationTestSupport.SelectSimulation(editor, simulation.Id);
        var rejected = 0;
        entry.Session.EditCoordinator.EditRejected += (_, _) => rejected++;
        var undoDepth = entry.Session.Document.UndoStack.Length;

        Assert.False(editor.TryRemoveSelected());

        Assert.Equal(0, rejected);
        Assert.Contains(
            "Ceria temperature and doping sweep",
            editor.BlockedDeleteMessage!,
            StringComparison.Ordinal);
        Assert.Equal(undoDepth, entry.Session.Document.UndoStack.Length);
        Assert.Single(entry.Project.Model.Simulations);
    }

    [Fact]
    public async Task SimulationDeletePreCheckAgreesWithCoreJob002()
    {
        var entry = await SimulationTestSupport.LoadJobSampleAsync();
        var simulation = entry.Project.Model.Simulations.Single();
        using var editor = SimulationTestSupport.Editor(entry);
        SimulationTestSupport.SelectSimulation(editor, simulation.Id);
        Assert.False(editor.TryRemoveSelected());

        var core = new ProjectEditor().RemoveSimulation(entry.Project, simulation.Id);
        Assert.False(core.IsSuccess);
        Assert.Contains(core.Diagnostics, diagnostic => diagnostic.Code == "JOB002");
    }

    [Fact]
    public async Task TransitionSelectorFiltersWrongKindAndCannotAuthorMixedKind()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        var wrongKind = TransitionRef.From(MetropolisTransitionId.New());
        var simulation = SimulationTestSupport.Kinetic(entry.Project, "Wrong kind") with
        {
            TransitionIds = [wrongKind],
        };
        var session = await SimulationTestSupport.RevalidatedSessionAsync(
            SimulationTestSupport.WithSimulation(entry.Project, simulation),
            entry.Path);
        using var editor = SimulationTestSupport.Editor(session);
        var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);

        Assert.NotEmpty(detail.TransitionOptions);
        Assert.All(detail.TransitionOptions, option => Assert.True(option.Reference.IsKinetic));
        Assert.Contains(detail.InvalidTransitionReferences, row => row.Code == "SIM002");
        Assert.False(detail.ApplyCommand.CanExecute(null));

        detail.RemoveInvalidReferenceCommand.Execute(detail.InvalidTransitionReferences.Single(
            row => row.Code == "SIM002"));
        Assert.Empty(detail.InvalidTransitionReferences);
        Assert.Empty(detail.StagedTransitions);
        Assert.True(detail.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public async Task LoadedWrongKindUnknownAndDuplicateReferencesAreRepairedExplicitly()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        var valid = entry.Project.KineticTransitions[0];
        var validRef = TransitionRef.From(valid.Id);
        var simulation = SimulationTestSupport.Kinetic(entry.Project, "Loaded invalids") with
        {
            TransitionIds =
            [
                validRef,
                validRef,
                TransitionRef.From(KineticTransitionId.New()),
                TransitionRef.From(MetropolisTransitionId.New()),
            ],
        };
        var session = await SimulationTestSupport.RevalidatedSessionAsync(
            SimulationTestSupport.WithSimulation(entry.Project, simulation),
            entry.Path);
        using var editor = SimulationTestSupport.Editor(session);
        var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);

        Assert.Equal(4, detail.StagedTransitions.Count);
        Assert.Contains(detail.InvalidTransitionReferences, row => row.Code == "SIM022");
        Assert.Contains(detail.InvalidTransitionReferences, row => row.Code == "SIM001");
        Assert.Contains(detail.InvalidTransitionReferences, row => row.Code == "SIM002");
        Assert.True(detail.RemoveDuplicatesCommand.CanExecute(null));
        Assert.False(detail.ApplyCommand.CanExecute(null));

        detail.RemoveDuplicatesCommand.Execute(null);
        Assert.Equal(3, detail.StagedTransitions.Count);
        Assert.Equal(validRef, detail.StagedTransitions[0]);
        Assert.DoesNotContain(detail.InvalidTransitionReferences, row => row.Code == "SIM022");

        foreach (var row in detail.InvalidTransitionReferences.ToArray())
        {
            detail.RemoveInvalidReferenceCommand.Execute(row);
        }

        Assert.Empty(detail.InvalidTransitionReferences);
        Assert.Equal([validRef], detail.StagedTransitions);
        Assert.True(detail.ApplyCommand.CanExecute(null));
    }
}
