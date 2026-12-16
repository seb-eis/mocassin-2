// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.Views.Editors;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Simulations;
using Mocassin.Core.Model.Transitions;
using Mocassin.Core.Project;
using Mocassin.Symmetry.Transitions;

namespace Mocassin.App.Tests.Editors.Simulations;

/// <summary>
/// Pins the transition checkbox list, kind filtering, order, duplicate repair, conditional search, expected rules,
/// and validation-driven missing-mobile notes.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class SimulationTransitionAssignmentTests
{
    [Fact]
    public async Task AssignmentListsMatchingKindWithMechanismPathLengthExpectedRulesAndUsage()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        var transition = entry.Project.KineticTransitions[0];
        var simulation = SimulationTestSupport.Kinetic(entry.Project, "Assignment");
        var session = await SimulationTestSupport.RevalidatedSessionAsync(
            SimulationTestSupport.WithSimulation(entry.Project, simulation),
            entry.Path);
        using var editor = SimulationTestSupport.Editor(session);
        var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);

        var option = Assert.Single(detail.TransitionOptions);
        Assert.Equal("O migration", option.Name);
        Assert.Contains("3-site migration", option.Mechanism, StringComparison.Ordinal);
        Assert.Contains("Migration3", option.Mechanism, StringComparison.Ordinal);
        Assert.Equal(transition.ReferencePath.Length.ToString(CultureInfo.InvariantCulture), option.PathLengthText);
        Assert.Equal($"Path length: {option.PathLengthText} points", option.PathLengthDisplayText);
        var preview = new TransitionPreviewService().TryCreatePreview(transition, entry.Project, 1, 1, 1, out _);
        Assert.Equal(preview!.ExpectedRuleCount.ToString(CultureInfo.InvariantCulture), option.ExpectedRulesText);
        Assert.Equal(
            $"Expected rules (before conservation filtering): {option.ExpectedRulesText}",
            option.ExpectedRulesDisplayText);
        Assert.Equal(1, option.UsageCount);
        Assert.Equal("Usage: 1 simulation", option.UsageDisplayText);
        Assert.True(option.IsChecked);
    }

    [Fact]
    public Task TransitionListRendersLabelledPathExpectedRulesAndUsage() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await SimulationTestSupport.LoadJobSampleAsync();
                var simulation = entry.Project.Model.Simulations.Single();
                using var editor = SimulationTestSupport.Editor(entry);
                SimulationTestSupport.SelectSimulation(editor, simulation.Id);
                var document = new ModelEditorDocumentViewModel(ModelEditorDomains.SimulationsEditor, editor);
                var view = new ModelEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1200, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var visibleText = window.GetVisualDescendants().OfType<TextBlock>()
                        .Where(static text => text.IsEffectivelyVisible && !string.IsNullOrWhiteSpace(text.Text))
                        .ToArray();
                    Assert.Contains(visibleText, text => text.Text!.Contains("Transition columns:", StringComparison.Ordinal));
                    Assert.Contains(visibleText, text => text.Text!.StartsWith("Path length:", StringComparison.Ordinal));
                    Assert.Contains(
                        visibleText,
                        text => text.Text!.StartsWith(
                            "Expected rules (before conservation filtering):",
                            StringComparison.Ordinal));
                    Assert.Contains(
                        visibleText,
                        text => text.Text!.StartsWith("Usage:", StringComparison.Ordinal));

                    var path = visibleText.Single(text => text.Text!.StartsWith("Path length:", StringComparison.Ordinal));
                    var rules = visibleText.Single(text => text.Text!.StartsWith(
                        "Expected rules (before conservation filtering):",
                        StringComparison.Ordinal));
                    var usage = visibleText.Single(text => text.Text!.StartsWith("Usage:", StringComparison.Ordinal));
                    Assert.Equal(path.Text, AutomationProperties.GetName(path));
                    Assert.Equal(rules.Text, AutomationProperties.GetName(rules));
                    Assert.Equal(usage.Text, AutomationProperties.GetName(usage));
                    var checkbox = window.GetVisualDescendants().OfType<CheckBox>()
                        .Single(box => (AutomationProperties.GetName(box) ?? string.Empty).Contains("O migration", StringComparison.Ordinal));
                    Assert.StartsWith("Assign transition", AutomationProperties.GetName(checkbox) ?? string.Empty, StringComparison.Ordinal);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public async Task CheckingAndUncheckingTransitionsPreservesExistingAuthoredOrderAndAppendsNewOnes()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        var project = SimulationTestSupport.WithKineticTransitions(entry.Project, 2);
        var transitions = project.KineticTransitions;
        var simulation = new KineticSimulation
        {
            Id = SimulationId.New(),
            Name = "Order",
            TransitionIds = [TransitionRef.From(transitions[1].Id)],
        };
        var session = await SimulationTestSupport.RevalidatedSessionAsync(
            SimulationTestSupport.WithSimulation(project, simulation),
            entry.Path);
        using var editor = SimulationTestSupport.Editor(session);
        var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);

        var first = detail.TransitionOptions[0];
        var second = detail.TransitionOptions[1];
        Assert.False(first.IsChecked);
        Assert.True(second.IsChecked);
        first.IsChecked = true;
        Assert.Equal([TransitionRef.From(transitions[1].Id), TransitionRef.From(transitions[0].Id)], detail.StagedTransitions);

        second.IsChecked = false;
        Assert.Equal([TransitionRef.From(transitions[0].Id)], detail.StagedTransitions);
        second.IsChecked = true;
        Assert.Equal([TransitionRef.From(transitions[0].Id), TransitionRef.From(transitions[1].Id)], detail.StagedTransitions);
        Assert.True(detail.ApplyCommand.CanExecute(null));
        detail.ApplyCommand.Execute(null);
        Assert.Equal(
            [TransitionRef.From(transitions[0].Id), TransitionRef.From(transitions[1].Id)],
            session.Project.Model.Simulations.Single().TransitionIds.ToArray());
    }

    [Fact]
    public async Task UncheckingADuplicatedTransitionRemovesAllOccurrencesAndRepairPreservesFirstOrder()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        var project = SimulationTestSupport.WithKineticTransitions(entry.Project, 2);
        var transitions = project.KineticTransitions;
        var t0 = TransitionRef.From(transitions[0].Id);
        var t1 = TransitionRef.From(transitions[1].Id);
        var simulation = new KineticSimulation
        {
            Id = SimulationId.New(),
            Name = "Duplicates",
            TransitionIds = [t0, t1, t0],
        };
        var session = await SimulationTestSupport.RevalidatedSessionAsync(
            SimulationTestSupport.WithSimulation(project, simulation),
            entry.Path);
        using var editor = SimulationTestSupport.Editor(session);
        var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);

        Assert.Equal([t0, t1, t0], detail.StagedTransitions);
        Assert.True(detail.HasDuplicateReferences);
        var firstOption = Assert.Single(detail.TransitionOptions, option => option.Reference == t0);
        Assert.True(firstOption.IsChecked);
        firstOption.IsChecked = false;
        Assert.Equal([t1], detail.StagedTransitions);
        Assert.False(detail.HasDuplicateReferences);

        firstOption.IsChecked = true;
        Assert.Equal([t1, t0], detail.StagedTransitions);

        // Reload the duplicate snapshot and use the explicit repair action instead of toggling.
        using var repairEditor = SimulationTestSupport.Editor(session);
        detail = SimulationTestSupport.SelectSimulation(repairEditor, simulation.Id);
        Assert.True(detail.RemoveDuplicatesCommand.CanExecute(null));
        detail.RemoveDuplicatesCommand.Execute(null);
        Assert.Equal([t0, t1], detail.StagedTransitions);
        Assert.False(detail.HasDuplicateReferences);
    }

    [Fact]
    public async Task SelectAllAndSelectNoneOperateOnVisibleRows()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        var project = SimulationTestSupport.WithKineticTransitions(entry.Project, 3);
        var simulation = new KineticSimulation
        {
            Id = SimulationId.New(),
            Name = "Select visible",
            TransitionIds = [TransitionRef.From(project.KineticTransitions[1].Id)],
        };
        var session = await SimulationTestSupport.RevalidatedSessionAsync(
            SimulationTestSupport.WithSimulation(project, simulation),
            entry.Path);
        using var editor = SimulationTestSupport.Editor(session);
        var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);

        detail.TransitionSearchText = "Transition 2";
        Assert.Single(detail.VisibleTransitions);
        detail.SelectAllTransitionsCommand.Execute(null);
        Assert.Single(detail.StagedTransitions);
        Assert.Equal(TransitionRef.From(project.KineticTransitions[1].Id), detail.StagedTransitions[0]);

        detail.TransitionSearchText = "Transition 3";
        detail.SelectAllTransitionsCommand.Execute(null);
        Assert.Equal(2, detail.StagedTransitions.Count);
        detail.SelectNoneTransitionsCommand.Execute(null);
        Assert.Single(detail.StagedTransitions);
        detail.TransitionSearchText = string.Empty;
        Assert.Equal(3, detail.VisibleTransitions.Count);
    }

    [Fact]
    public async Task SearchAppearsOnlyAboveTenTransitionsAndFiltersByNameChainAndPattern()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        var tenProject = SimulationTestSupport.WithKineticTransitions(entry.Project, 10);
        var tenSimulation = SimulationTestSupport.Kinetic(tenProject, "Ten");
        var tenSession = await SimulationTestSupport.RevalidatedSessionAsync(
            SimulationTestSupport.WithSimulation(tenProject, tenSimulation),
            entry.Path);
        using (var tenEditor = SimulationTestSupport.Editor(tenSession))
        {
            var detail = SimulationTestSupport.SelectSimulation(tenEditor, tenSimulation.Id);
            Assert.False(detail.HasTransitionSearch);
            Assert.Equal(10, detail.VisibleTransitions.Count);
        }

        var elevenProject = SimulationTestSupport.WithKineticTransitions(entry.Project, 11);
        var elevenSimulation = SimulationTestSupport.Kinetic(elevenProject, "Eleven");
        var elevenSession = await SimulationTestSupport.RevalidatedSessionAsync(
            SimulationTestSupport.WithSimulation(elevenProject, elevenSimulation),
            entry.Path);
        using (var elevenEditor = SimulationTestSupport.Editor(elevenSession))
        {
            var detail = SimulationTestSupport.SelectSimulation(elevenEditor, elevenSimulation.Id);
            Assert.True(detail.HasTransitionSearch);
            detail.TransitionSearchText = "Transition 11";
            Assert.Single(detail.VisibleTransitions);
            Assert.Contains("1 of 11", detail.TransitionMatchCountText, StringComparison.Ordinal);
            detail.TransitionSearchText = "3-site";
            Assert.Equal(11, detail.VisibleTransitions.Count);
            detail.TransitionSearchText = "Migration3";
            Assert.Equal(11, detail.VisibleTransitions.Count);
        }
    }

    [Fact]
    public async Task NoTransitionsShowsSim003WarningWithoutBlockingApply()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        using var editor = SimulationTestSupport.Editor(entry);
        var detail = SimulationTestSupport.NewForm(editor);
        detail.Name = "No transitions";

        Assert.True(detail.HasNoTransitionsWarning);
        Assert.Contains("SIM003", detail.NoTransitionsWarning, StringComparison.Ordinal);
        Assert.True(detail.ApplyCommand.CanExecute(null));
        detail.ApplyCommand.Execute(null);
        var simulation = Assert.Single(entry.Project.Model.Simulations);
        Assert.Empty(simulation.TransitionIds);
        Assert.Contains(
            ProjectValidator.Validate(entry.Project),
            diagnostic => diagnostic.Code == "SIM003" && diagnostic.Severity == DiagnosticSeverity.Warning);
    }

    [Fact]
    public async Task ExpectedRulesComeFromSharedTransitionPreviewAtOneCell()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        var transition = entry.Project.KineticTransitions[0];
        var simulation = SimulationTestSupport.Kinetic(entry.Project, "Expected rules");
        var session = await SimulationTestSupport.RevalidatedSessionAsync(
            SimulationTestSupport.WithSimulation(entry.Project, simulation),
            entry.Path);
        using var editor = SimulationTestSupport.Editor(session);
        var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);
        var option = Assert.Single(detail.TransitionOptions);

        var expected = new TransitionPreviewService()
            .TryCreatePreview(transition, entry.Project, 1, 1, 1, out _)!
            .ExpectedRuleCount;
        Assert.Equal(expected.ToString(CultureInfo.InvariantCulture), option.ExpectedRulesText);
    }

    [Fact]
    public async Task MissingMobileSpeciesSim038AndSim039ComeFromValidationWithoutLocalRule()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        var stateChange = entry.Project.StateChanges[0];
        var modifiedStateChanges = entry.Project.StateChanges
            .Select(candidate => candidate.Id == stateChange.Id
                ? candidate with { DonorParticleId = ParticleId.Void }
                : candidate)
            .ToImmutableArray();
        var project = entry.Project with
        {
            Model = entry.Project.Model with { StateChanges = modifiedStateChanges },
        };
        var simulation = SimulationTestSupport.Kinetic(project, "No mobile");
        project = SimulationTestSupport.WithSimulation(project, simulation);
        var session = await SimulationTestSupport.RevalidatedSessionAsync(project, entry.Path);
        using var editor = SimulationTestSupport.Editor(session);
        var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);

        Assert.Contains(
            session.ValidationCoordinator.Diagnostics,
            diagnostic => diagnostic.Code == "SIM039" && diagnostic.Path?.Domain == "model");
        Assert.Contains("SIM039", detail.Sim039Message, StringComparison.Ordinal);
        Assert.True(detail.HasSim039Message);
        Assert.Empty(detail.Sim038Message);

        detail.RefreshValidationNotes(
        [
            new Diagnostic(
                "SIM038",
                DiagnosticSeverity.Warning,
                "No mobile start particle.",
                new ModelPath("simulation", simulation.Id.Value, "transitionIds")),
            new Diagnostic(
                "SIM039",
                DiagnosticSeverity.Warning,
                "No KMC simulation has a mobile particle.",
                new ModelPath("model", Guid.Empty, "simulations")),
        ]);
        Assert.Contains("SIM038", detail.Sim038Message, StringComparison.Ordinal);
        Assert.Contains("SIM039", detail.Sim039Message, StringComparison.Ordinal);
    }
}
