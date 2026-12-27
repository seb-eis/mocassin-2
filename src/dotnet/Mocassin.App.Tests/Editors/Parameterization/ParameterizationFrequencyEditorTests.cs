using System.Collections.Immutable;
// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.Parameterization;
using Mocassin.App.ViewModels.Projects;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Simulations;
using Mocassin.Core.Model.Transitions;
using Mocassin.Core.Units;
using Mocassin.Packages.Parameterization;

namespace Mocassin.App.Tests.Editors.Parameterization;

/// <summary>
/// Pins the transition rule-frequency editor: transition/rule grouping and columns, filters, validated expression
/// edits, bulk default/scale/copy semantics, distribution/histogram, and explicit-column CSV exchange.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ParameterizationFrequencyEditorTests
{
    [Fact]
    public async Task RulesGroupByTransitionAndShowIdS0S1S2DirectionFrequencyFlagsDependentCount()
    {
        var (entry, workspace, detail, template) = await CreateCompiledKmcAsync();
        var editor = detail.Frequencies;
        Assert.True(detail.IsCurrentTemplate);
        Assert.NotEmpty(editor.Transitions);
        editor.SelectedTransition = editor.Transitions[0];
        Assert.NotEmpty(editor.Rows);
        Assert.All(editor.Rows, row =>
        {
            Assert.Equal(editor.Transitions[0].Entry.TransitionId, row.TransitionId);
            Assert.Equal(64, row.Entry.RuleGeometryId.Length);
            Assert.NotEmpty(row.State0Text);
            Assert.NotEmpty(row.State1Text);
            Assert.NotEmpty(row.State2Text);
            Assert.True(row.Direction >= 0);
            Assert.True(row.DependentCount >= 0);
            Assert.True(row.Entry.EffectiveFrequencyHz > 0);
            Assert.False(string.IsNullOrWhiteSpace(row.StatusText));
            Assert.NotNull(row.FlagsText);
        });
        Assert.Contains(editor.Rows, row => row.FlagsText == "—" || row.FlagsText.Contains("inverse", StringComparison.Ordinal) || row.FlagsText.Contains("merged", StringComparison.Ordinal));
        _ = entry;
        _ = workspace;
        _ = template;
    }

    [Fact]
    public async Task FiltersByTransitionUnsetAndNonDefault()
    {
        var (entry, workspace, detail, _) = await CreateCompiledKmcAsync();
        var editor = detail.Frequencies;
        editor.SelectedTransition = editor.Transitions[0];
        var first = editor.Rows[0];
        var candidate = detail.Template!;
        var kineticTransitionId = editor.SelectedTransition.Entry.TransitionId;
        var updated = ParameterizationTemplateEditor.SetRuleFrequency(
            candidate,
            TransitionKind.Kinetic,
            kineticTransitionId,
            first.Entry.RuleGeometryId,
            new FrequencyHz(2.0e13));
        Assert.True(updated.IsSuccess);
        Assert.Equal(EditApplyOutcome.Applied, detail.Workspace.CommitTemplate(updated.Template, "Frequency override", 4096).Outcome);
        editor.SelectedTransition = editor.Transitions[0];

        editor.ValueFilter = ParameterizationValueFilter.Unset;
        Assert.All(editor.Rows, row => Assert.False(row.Entry.IsExplicit));
        editor.ValueFilter = ParameterizationValueFilter.NonZero;
        Assert.All(editor.Rows, row => Assert.True(row.Entry.IsExplicit && row.Entry.IsNonDefault));
        Assert.Contains(editor.Rows, row => row.Entry.RuleGeometryId == first.Entry.RuleGeometryId);
        editor.ValueFilter = ParameterizationValueFilter.All;
        Assert.NotEmpty(editor.Rows);
        _ = entry;
        _ = workspace;
    }

    [Fact]
    public async Task EditingValidatesFrequencyAndPreservesSelection()
    {
        var (entry, workspace, detail, template) = await CreateCompiledKmcAsync();
        var editor = detail.Frequencies;
        editor.SelectedTransition = editor.Transitions[0];
        var row = editor.Rows[0];
        editor.SelectedRule = row;
        var undo = entry.Session.Document.UndoStack.Length;

        Assert.False(editor.SetFrequency(row, "not-a-number"));
        Assert.NotNull(editor.StatusMessage);
        Assert.False(editor.SetFrequency(row, "-1"));
        Assert.False(editor.SetFrequency(row, "0"));
        Assert.Equal(undo, entry.Session.Document.UndoStack.Length);

        editor.SelectedFrequencyText = "2.5e13";
        editor.ApplyFrequencyCommand.Execute(null);
        Assert.Equal(undo + 1, entry.Session.Document.UndoStack.Length);
        Assert.Equal(TransitionKind.Kinetic, editor.SelectedTransition!.Entry.TransitionKind);
        Assert.NotNull(editor.SelectedRule);
        var updated = workspace.FindTemplate(template.Id)!;
        var set = updated.TransitionRuleSets.Single(candidate =>
            candidate.TransitionKind == TransitionKind.Kinetic &&
            candidate.TransitionId == editor.SelectedTransition.Entry.TransitionId);
        Assert.Contains(set.Rules, rule =>
            rule.RuleGeometryId == row.Entry.RuleGeometryId && rule.Frequency.Value == 2.5e13);

        editor.ClearFrequencyCommand.Execute(null);
        Assert.Equal(undo + 2, entry.Session.Document.UndoStack.Length);
        var cleared = workspace.FindTemplate(template.Id)!.TransitionRuleSets.Single(candidate =>
            candidate.TransitionKind == TransitionKind.Kinetic &&
            candidate.TransitionId == editor.SelectedTransition.Entry.TransitionId);
        Assert.DoesNotContain(cleared.Rules, rule => rule.RuleGeometryId == row.Entry.RuleGeometryId);
    }

    [Fact]
    public async Task BulkFillDefaultScaleAndCopyTransitionSetFollowRulesAndUndoOnceEach()
    {
        var loaded = await ProjectFixtures.LoadAsync("samples", "step-13-populated", "step-13-populated.mocprj");
        var transitions = loaded.Project.Model.KineticTransitions.Select(static transition => TransitionRef.From(transition.Id)).ToImmutableArray();
        var simulations = loaded.Project.Model.Simulations
            .Select(simulation => simulation is KineticSimulation ? simulation with { TransitionIds = transitions } : simulation)
            .ToImmutableArray();
        var entry = ParameterizationTestSupport.Standalone(
            loaded.Project with { Model = loaded.Project.Model with { Simulations = simulations } });
        using var workspace = ParameterizationTestSupport.Create(entry);
        await ParameterizationTestSupport.CompileAsync(workspace);
        workspace.AddCommand.Execute(null);
        var template = workspace.SelectedTemplate!;
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
        var editor = detail.Frequencies;
        Assert.True(editor.Transitions.Count >= 2, $"count={editor.Transitions.Count}");
        var undo = entry.Session.Document.UndoStack.Length;

        await editor.FillDefaultCommand.ExecuteAsync(null);
        Assert.Equal(undo + 1, entry.Session.Document.UndoStack.Length);
        var afterFill = workspace.FindTemplate(template.Id)!;
        Assert.All(afterFill.TransitionRuleSets, set =>
        {
            if (set.TransitionKind != TransitionKind.Kinetic)
            {
                return;
            }

            Assert.NotEmpty(set.Rules);
            Assert.All(set.Rules, rule => Assert.Equal(1e13, rule.Frequency.Value, 0));
        });

        editor.ScaleFactorText = "2";
        var undoBeforeScale = entry.Session.Document.UndoStack.Length;
        await editor.ScaleCommand.ExecuteAsync(null);
        Assert.Equal(undoBeforeScale + 1, entry.Session.Document.UndoStack.Length);
        var afterScale = workspace.FindTemplate(template.Id)!;
        Assert.All(afterScale.TransitionRuleSets, set =>
        {
            if (set.TransitionKind != TransitionKind.Kinetic)
            {
                return;
            }

            Assert.All(set.Rules, rule => Assert.Equal(2e13, rule.Frequency.Value, 0));
        });

        editor.SelectedTransition = editor.Transitions[1];
        editor.ScaleFactorText = "-2";
        var undoBeforeInvalidScale = entry.Session.Document.UndoStack.Length;
        await editor.ScaleCommand.ExecuteAsync(null);
        Assert.Equal(undoBeforeInvalidScale, entry.Session.Document.UndoStack.Length);
        Assert.NotNull(editor.StatusMessage);
        editor.ScaleFactorText = "2";
        Assert.True(editor.SetFrequency(editor.Rows[0], "3e13"));
        var undoBeforeCopy = entry.Session.Document.UndoStack.Length;
        editor.CopySourceTransition = editor.Transitions[0];
        editor.SelectedTransition = editor.Transitions[1];
        await editor.CopyTransitionSetCommand.ExecuteAsync(null);
        Assert.Equal(undoBeforeCopy + 1, entry.Session.Document.UndoStack.Length);
        Assert.NotNull(editor.StatusMessage);
        Assert.Contains("Copied", editor.StatusMessage!, StringComparison.OrdinalIgnoreCase);

        var undoBeforeClear = entry.Session.Document.UndoStack.Length;
        await editor.ClearEntriesCommand.ExecuteAsync(null);
        Assert.Equal(undoBeforeClear + 1, entry.Session.Document.UndoStack.Length);
    }

    [Fact]
    public async Task DistributionMinMedianMaxAndHistogramMatchTheHostBuckets()
    {
        var (entry, workspace, detail, _) = await CreateCompiledKmcAsync();
        _ = entry;
        _ = workspace;
        var editor = detail.Frequencies;
        var distribution = detail.CurrentReport!.FrequencyDistribution;

        Assert.Equal(
            distribution.MinimumHz is null ? "—" : $"{distribution.MinimumHz.Value:G} Hz",
            editor.MinimumFrequencyText);
        Assert.Equal(
            distribution.MedianHz is null ? "—" : $"{distribution.MedianHz.Value:G} Hz",
            editor.MedianFrequencyText);
        Assert.Equal(
            distribution.MaximumHz is null ? "—" : $"{distribution.MaximumHz.Value:G} Hz",
            editor.MaximumFrequencyText);
        Assert.Equal(distribution.Histogram.Length, editor.HistogramRows.Count);
        Assert.All(distribution.Histogram.Zip(editor.HistogramRows), pair =>
        {
            Assert.Equal(pair.First.Label, pair.Second.Label);
            Assert.Equal(pair.First.Count, pair.Second.Count);
        });
        Assert.True(editor.HistogramRows.Sum(static row => row.Count) > 0);
    }

    [Fact]
    public async Task FrequencyCsvRoundTripsExplicitColumnsAndRejectsInvalidRows()
    {
        var (entry, workspace, detail, template) = await CreateCompiledKmcAsync();
        var storage = new FakeStorageService();
        using var workspaceWithStorage = ParameterizationTestSupport.Create(entry, storage: storage);
        await ParameterizationTestSupport.CompileAsync(workspaceWithStorage);
        var templateNow = Assert.Single(entry.Project.Parameterizations);
        var detailNow = ParameterizationTestSupport.RequireDetail(workspaceWithStorage, templateNow.Id.Value);
        var editor = detailNow.Frequencies;
        editor.SelectedTransition = editor.Transitions[0];
        var row = editor.Rows[0];
        Assert.True(editor.SetFrequency(row, "2.2e13"));
        storage.SavePath = "/virtual/frequencies.csv";
        await editor.ExportCsvCommand.ExecuteAsync(null);
        var csv = storage.Files[storage.SavePath];
        Assert.StartsWith(
            "transitionKind,transitionId,ruleGeometryId,frequencyHz",
            csv,
            StringComparison.Ordinal);
        Assert.Contains("kinetic", csv, StringComparison.Ordinal);
        var beforePairs = workspaceWithStorage.FindTemplate(templateNow.Id)!.StablePairSets.ToArray();
        var beforeSite = workspaceWithStorage.FindTemplate(templateNow.Id)!.SiteEnergies.ToArray();

        storage.OpenPath = "/virtual/bad-frequencies.csv";
        var lines = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();
        storage.Files[storage.OpenPath] = lines[0] + "\n" + lines[1].Replace("kinetic", "metropolis", StringComparison.Ordinal) + "\n";
        await editor.ImportCsvCommand.ExecuteAsync(null);
        Assert.NotNull(editor.StatusMessage);
        storage.Files[storage.OpenPath] = lines[0] + "\n" + string.Join(',', lines[1].Split(',').Select((field, index) => index == 3 ? "-1" : field)) + "\n";
        await editor.ImportCsvCommand.ExecuteAsync(null);
        Assert.NotNull(editor.StatusMessage);

        storage.OpenPath = "/virtual/good-frequencies.csv";
        storage.Files[storage.OpenPath] = csv.Replace(",2.2E+13\n", ",3.2E+13\n", StringComparison.Ordinal);
        if (!storage.Files[storage.OpenPath].Contains("3.2E+13", StringComparison.Ordinal))
        {
            storage.Files[storage.OpenPath] = lines[0] + "\n" + string.Join(',', lines[1].Split(',').Select((field, index) => index == 3 ? "3.2e13" : field)) + "\n";
        }

        var undo = entry.Session.Document.UndoStack.Length;
        await editor.ImportCsvCommand.ExecuteAsync(null);
        Assert.Equal(undo + 1, entry.Session.Document.UndoStack.Length);
        Assert.Equal(beforePairs, workspaceWithStorage.FindTemplate(templateNow.Id)!.StablePairSets.ToArray());
        Assert.Equal(beforeSite, workspaceWithStorage.FindTemplate(templateNow.Id)!.SiteEnergies.ToArray());
        _ = workspace;
        _ = detail;
        _ = template;
    }

    private static async Task<(
        ProjectWorkspaceEntry Entry,
        ParameterizationWorkspaceEditorViewModel Workspace,
        ParameterizationTemplateDetailViewModel Detail,
        ParameterizationTemplate Template)> CreateCompiledKmcAsync()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaKmcAsync();
        var workspace = ParameterizationTestSupport.Create(entry);
        await ParameterizationTestSupport.CompileAsync(workspace);
        workspace.AddCommand.Execute(null);
        var template = workspace.SelectedTemplate!;
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
        return (entry, workspace, detail, template);
    }
}
