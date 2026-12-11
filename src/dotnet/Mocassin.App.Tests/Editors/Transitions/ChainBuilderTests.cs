// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.Transitions.Chains;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Editors.Transitions.Chains;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Transitions;
using Mocassin.Symmetry.Transitions;

namespace Mocassin.App.Tests.Editors.Transitions;

/// <summary>
/// Pins the 24B slice-2 chain builder: pattern shapes, Custom grammar, inline TRN007/TRN008/TRN009/TRN017/TRN021,
/// the derived automatic inverse and its repair, the Custom-only reorder rule, and one undo entry per edit.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ChainBuilderTests
{
    [Fact]
    public async Task CeriaKmcChainLoadsWithPositionsLinkersRolesAndInverse()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        using var editor = CreateEditor(entry);
        var chain = entry.Project.Chains.Single();
        Assert.True(editor.RequestSelection(chain.Id.Value));
        var detail = Assert.IsType<TransitionChainDetailViewModel>(editor.Detail);

        Assert.Equal(TransitionPattern.Migration3, detail.SelectedPattern);
        Assert.Equal(3, detail.Positions.Count);
        Assert.Equal(2, detail.Linkers.Count);
        Assert.Equal(["start", "unstable", "end"], detail.Positions.Select(position => position.RoleLabel));
        Assert.All(detail.Positions, position => Assert.True(position.IsFixed));
        Assert.All(detail.Linkers, linker => Assert.True(linker.IsReadOnly));
        Assert.False(detail.HasInverseMismatch);
        Assert.True(detail.CanApply);
        Assert.True(detail.HasMatrices);
        Assert.Equal(3, detail.Matrices.Count);
    }

    [Fact]
    public void AllPatternsProduceTheDocumentedShape()
    {
        Assert.Equal(2, TransitionChainPatterns.PositionCount(TransitionPattern.Metropolis2));
        Assert.Equal(3, TransitionChainPatterns.PositionCount(TransitionPattern.Migration3));
        Assert.Equal(5, TransitionChainPatterns.PositionCount(TransitionPattern.Interstitialcy5));
        Assert.Equal(7, TransitionChainPatterns.PositionCount(TransitionPattern.Interstitialcy7));
        Assert.Equal(5, TransitionChainPatterns.PositionCount(TransitionPattern.Vehicle5));
        Assert.Equal(6, TransitionChainPatterns.PositionCount(TransitionPattern.Vehicle6));
        Assert.Null(TransitionChainPatterns.PositionCount(TransitionPattern.Custom));

        AssertLinkers([TransitionLinker.Dynamic], TransitionPattern.Metropolis2);
        AssertLinkers([TransitionLinker.Dynamic, TransitionLinker.Dynamic], TransitionPattern.Migration3);
        AssertLinkers(
            [TransitionLinker.Dynamic, TransitionLinker.Dynamic, TransitionLinker.Dynamic, TransitionLinker.Dynamic],
            TransitionPattern.Interstitialcy5);
        AssertLinkers(
        [
            TransitionLinker.Dynamic,
            TransitionLinker.Dynamic,
            TransitionLinker.Dynamic,
            TransitionLinker.Dynamic,
            TransitionLinker.Dynamic,
            TransitionLinker.Dynamic,
        ],
            TransitionPattern.Interstitialcy7);
        AssertLinkers(
            [TransitionLinker.Dynamic, TransitionLinker.Static, TransitionLinker.Static, TransitionLinker.Dynamic],
            TransitionPattern.Vehicle5);
        AssertLinkers(
        [
            TransitionLinker.Dynamic,
            TransitionLinker.Dynamic,
            TransitionLinker.Static,
            TransitionLinker.Dynamic,
            TransitionLinker.Dynamic,
        ],
            TransitionPattern.Vehicle6);

        AssertStability([false, false], TransitionPattern.Metropolis2);
        AssertStability([false, true, false], TransitionPattern.Migration3);
        AssertStability([false, true, false, true, false], TransitionPattern.Interstitialcy5);
        AssertStability([false, true, false, true, false, true, false], TransitionPattern.Interstitialcy7);
        AssertStability([false, false, true, false, false], TransitionPattern.Vehicle5);
        AssertStability([false, true, false, false, true, false], TransitionPattern.Vehicle6);

        Assert.True(TransitionChainPatterns.GeneratesReverse(TransitionPattern.Metropolis2));
        Assert.True(TransitionChainPatterns.GeneratesReverse(TransitionPattern.Migration3));
        foreach (var pattern in new[]
                 {
                     TransitionPattern.Interstitialcy5,
                     TransitionPattern.Interstitialcy7,
                     TransitionPattern.Vehicle5,
                     TransitionPattern.Vehicle6,
                     TransitionPattern.Custom,
                 })
        {
            Assert.False(TransitionChainPatterns.GeneratesReverse(pattern));
        }

        Assert.Equal("start", TransitionChainPatterns.Role(TransitionPattern.Vehicle5, 0, 5));
        Assert.Equal("spectator", TransitionChainPatterns.Role(TransitionPattern.Vehicle5, 1, 5));
        Assert.Equal("unstable", TransitionChainPatterns.Role(TransitionPattern.Vehicle5, 2, 5));
        Assert.Equal("end", TransitionChainPatterns.Role(TransitionPattern.Vehicle5, 4, 5));
        Assert.Equal("custom position", TransitionChainPatterns.Role(TransitionPattern.Custom, 2, 4));
    }

    [Fact]
    public void CustomGrammarAcceptsAllDynamicAndDPlusSPlusDPlusAndRejectsDSDMiddle()
    {
        Assert.True(TransitionChainPatterns.IsValidCustomSequence(
            2,
            [TransitionLinker.Dynamic]));
        Assert.True(TransitionChainPatterns.IsValidCustomSequence(
            3,
            [TransitionLinker.Dynamic, TransitionLinker.Dynamic]));
        Assert.True(TransitionChainPatterns.IsValidCustomSequence(
            5,
            [TransitionLinker.Dynamic, TransitionLinker.Static, TransitionLinker.Static, TransitionLinker.Dynamic]));
        Assert.True(TransitionChainPatterns.IsValidCustomSequence(
            6,
            [TransitionLinker.Dynamic, TransitionLinker.Dynamic, TransitionLinker.Static, TransitionLinker.Static, TransitionLinker.Dynamic]));
        Assert.True(TransitionChainPatterns.IsValidCustomSequence(
            8,
            [.. Enumerable.Repeat(TransitionLinker.Dynamic, 7)]));

        Assert.False(TransitionChainPatterns.IsValidCustomSequence(
            3,
            [TransitionLinker.Dynamic, TransitionLinker.Static]));
        Assert.False(TransitionChainPatterns.IsValidCustomSequence(
            4,
            [TransitionLinker.Dynamic, TransitionLinker.Static, TransitionLinker.Dynamic]));
        Assert.False(TransitionChainPatterns.IsValidCustomSequence(
            4,
            [TransitionLinker.Static, TransitionLinker.Dynamic, TransitionLinker.Dynamic]));
        Assert.False(TransitionChainPatterns.IsValidCustomSequence(
            4,
            [TransitionLinker.Dynamic, TransitionLinker.Dynamic, TransitionLinker.Static]));
        Assert.False(TransitionChainPatterns.IsValidCustomSequence(
            2,
            [TransitionLinker.Static]));
        Assert.False(TransitionChainPatterns.IsValidCustomSequence(
            9,
            [.. Enumerable.Repeat(TransitionLinker.Dynamic, 8)]));
    }

    [Fact]
    public async Task ChangingToASmallerPatternDoesNotDropCardsAndDisablesApply()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        using var editor = CreateEditor(entry);
        var chain = entry.Project.Chains.Single();
        Assert.True(editor.RequestSelection(chain.Id.Value));
        var detail = Assert.IsType<TransitionChainDetailViewModel>(editor.Detail);

        detail.SelectedPattern = TransitionPattern.Metropolis2;

        Assert.Equal(3, detail.Positions.Count);
        Assert.False(detail.CanApply);
        Assert.True(detail.HasPatternError);
        Assert.Contains("TRN008", detail.PatternError!, StringComparison.Ordinal);
        Assert.Equal(3, entry.Project.Model.Chains.Single().GroupIds.Length);
    }

    [Fact]
    public async Task ChangingToALargerPatternNeedsAddedCardsBeforeApply()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        using var editor = CreateEditor(entry);
        var chain = entry.Project.Chains.Single();
        Assert.True(editor.RequestSelection(chain.Id.Value));
        var detail = Assert.IsType<TransitionChainDetailViewModel>(editor.Detail);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        detail.SelectedPattern = TransitionPattern.Interstitialcy5;
        Assert.True(detail.HasPatternError);
        Assert.False(detail.CanApply);

        detail.AddPosition();
        detail.AddPosition();
        var groups = entry.Project.StateChangeGroups;
        var stableGroup = groups.Single(group => group.Name == "O vacancy");
        var unstableGroup = groups.Single(group => group.Name == "O unstable");
        detail.Positions[3].GroupPicker.Selected = detail.Positions[3].GroupPicker.FilteredOptions
            .Single(option => option.Value == unstableGroup.Id);
        detail.Positions[4].GroupPicker.Selected = detail.Positions[4].GroupPicker.FilteredOptions
            .Single(option => option.Value == stableGroup.Id);

        Assert.Equal(5, detail.Positions.Count);
        Assert.Equal(4, detail.Linkers.Count);
        Assert.False(detail.HasPatternError);
        Assert.False(detail.HasCountError);
        Assert.False(detail.HasGroupError);
        Assert.True(detail.CanApply);

        var result = detail.Commit();

        Assert.Equal(EditApplyOutcome.Applied, result.Outcome);
        Assert.Equal(TransitionPattern.Interstitialcy5, entry.Session.Project.Find(chain.Id)!.Pattern);
        Assert.Equal(5, entry.Session.Project.Find(chain.Id)!.GroupIds.Length);
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
    }

    [Fact]
    public async Task PatternConfirmationShowsCountLinkersAndDerivedInverse()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        using var editor = CreateEditor(entry);
        var chain = entry.Project.Chains.Single();
        Assert.True(editor.RequestSelection(chain.Id.Value));
        var detail = Assert.IsType<TransitionChainDetailViewModel>(editor.Detail);

        Assert.Contains("Migration3", detail.PatternSummary, StringComparison.Ordinal);
        Assert.Contains("3 positions", detail.PatternSummary, StringComparison.Ordinal);
        Assert.Contains("D, D", detail.PatternSummary, StringComparison.Ordinal);
        Assert.Contains("automatic inverse yes", detail.PatternSummary, StringComparison.Ordinal);
        Assert.Contains("derived from Migration3", detail.InverseText, StringComparison.Ordinal);
    }

    [Fact]
    public void CustomPatternRejectsAnInvalidMiddleLinkerWithTrn009()
    {
        var project = LoadCeriaProjectAsync();
        var groupIds = project.StateChangeGroups.Select(static group => group.Id).ToImmutableArray();
        var chain = new TransitionChain(
            TransitionChainId.New(),
            "Invalid custom",
            TransitionPattern.Custom,
            [groupIds[0], groupIds[1], groupIds[0], groupIds[1]],
            [TransitionLinker.Dynamic, TransitionLinker.Static, TransitionLinker.Dynamic],
            false);
        var detail = new TransitionChainDetailViewModel(chain, project, new TransitionPreviewService());

        Assert.True(detail.HasLinkerError);
        Assert.Contains("TRN009", detail.LinkerError!, StringComparison.Ordinal);
        Assert.False(detail.CanApply);
    }

    [Fact]
    public void LoadedCustomCountMismatchShowsTrn007AndBlocksApply()
    {
        var project = LoadCeriaProjectAsync();
        var groupIds = project.StateChangeGroups.Select(static group => group.Id).ToImmutableArray();
        var chain = new TransitionChain(
            TransitionChainId.New(),
            "Malformed custom",
            TransitionPattern.Custom,
            [groupIds[0], groupIds[1], groupIds[0]],
            [TransitionLinker.Dynamic],
            false);
        var detail = new TransitionChainDetailViewModel(chain, project, new TransitionPreviewService());

        Assert.True(detail.HasCountError);
        Assert.Contains("TRN007", detail.CountError!, StringComparison.Ordinal);
        Assert.False(detail.CanApply);
    }

    [Fact]
    public void MissingGroupAndDuplicateNameAreInlineChecks()
    {
        var project = LoadCeriaProjectAsync();
        var chain = project.Chains.Single();
        var detail = new TransitionChainDetailViewModel(chain, project, new TransitionPreviewService());

        detail.Positions[0].GroupPicker.Selected = null;
        Assert.True(detail.HasGroupError);
        Assert.Contains("TRN021", detail.GroupError!, StringComparison.Ordinal);
        Assert.False(detail.CanApply);

        detail.Positions[0].GroupPicker.Selected = detail.Positions[0].GroupPicker.FilteredOptions[0];
        var otherChain = chain with { Id = TransitionChainId.New(), Name = "Existing chain" };
        var withTwoChains = new TransitionChainDetailViewModel(
            otherChain,
            project with { Model = project.Model with { Chains = [.. project.Model.Chains, otherChain] } },
            new TransitionPreviewService());
        withTwoChains.Name = chain.Name;
        Assert.True(withTwoChains.HasNameError);
        Assert.Contains("TRN017", withTwoChains.NameError!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LoadedInverseMismatchRepairsWithOneUndoEntry()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var chain = entry.Project.Chains.Single();
        var mismatched = chain with { GeneratesReverse = false };
        var session = ProjectSession.CreateStandalone(
            entry.Project with
            {
                Model = entry.Project.Model with
                {
                    Chains = [mismatched],
                },
            },
            entry.Path,
            entry.LastWrittenUtc);
        var modified = new ProjectWorkspaceEntry(session);
        using var editor = CreateEditor(modified);
        Assert.True(editor.RequestSelection(chain.Id.Value));
        var detail = Assert.IsType<TransitionChainDetailViewModel>(editor.Detail);
        Assert.True(detail.HasInverseMismatch);
        Assert.False(detail.CanApply);
        Assert.True(detail.RepairInverseCommand.CanExecute(null));
        var undoDepth = modified.Session.Document.UndoStack.Length;

        detail.RepairInverseCommand.Execute(null);

        Assert.True(modified.Project.Model.Chains.Single().GeneratesReverse);
        Assert.False(detail.HasInverseMismatch);
        Assert.Equal(undoDepth + 1, modified.Session.Document.UndoStack.Length);

        Assert.True(modified.Session.EditCoordinator.Undo());
        Assert.False(modified.Project.Model.Chains.Single().GeneratesReverse);
    }

    [Fact]
    public async Task NameEditCommitsOneUndoEntry()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        using var editor = CreateEditor(entry);
        var chain = entry.Project.Chains.Single();
        Assert.True(editor.RequestSelection(chain.Id.Value));
        var detail = Assert.IsType<TransitionChainDetailViewModel>(editor.Detail);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        detail.Name = "Renamed migration";
        var result = detail.Commit();

        Assert.Equal(EditApplyOutcome.Applied, result.Outcome);
        Assert.Equal("Renamed migration", entry.Project.Model.Chains.Single().Name);
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal(chain.Name, entry.Project.Model.Chains.Single().Name);
    }

    [Fact]
    public async Task BuiltInPositionsAreNotReorderableAndCustomPositionsAre()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        using var editor = CreateEditor(entry);
        var chain = entry.Project.Chains.Single();
        Assert.True(editor.RequestSelection(chain.Id.Value));
        var detail = Assert.IsType<TransitionChainDetailViewModel>(editor.Detail);
        var original = detail.Positions.Select(static position => position.GroupPicker.Selected!.Value).ToArray();

        detail.SelectedPosition = detail.Positions[0];
        detail.MoveDownCommand.Execute(null);
        Assert.Equal(original, detail.Positions.Select(static position => position.GroupPicker.Selected!.Value));

        detail.SelectedPattern = TransitionPattern.Custom;
        Assert.All(detail.Positions, position => Assert.False(position.IsFixed));
        Assert.All(detail.Linkers, linker => Assert.True(linker.IsEditable));
        detail.SelectedPosition = detail.Positions[0];
        detail.MoveDownCommand.Execute(null);

        Assert.Equal(original[1], detail.Positions[0].GroupPicker.Selected!.Value);
        Assert.Equal(original[0], detail.Positions[1].GroupPicker.Selected!.Value);
        Assert.Equal([0, 1, 2], detail.Positions.Select(static position => position.Index));
    }

    [Fact]
    public async Task AddAndDuplicateAreOneUndoEntryAndSelectTheCreatedChain()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        using var editor = CreateEditor(entry);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        editor.AddCommand.Execute(null);

        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
        Assert.Equal(2, entry.Session.Document.Project.Model.Chains.Length);
        var created = entry.Session.Document.Project.Model.Chains[^1];
        Assert.Equal(created.Id.Value, editor.Table.SelectedRow?.ObjectId);
        Assert.Equal(TransitionPattern.Metropolis2, created.Pattern);
        Assert.True(created.GeneratesReverse);

        editor.DuplicateCommand.Execute(null);

        Assert.Equal(undoDepth + 2, entry.Session.Document.UndoStack.Length);
        Assert.Equal(3, entry.Session.Document.Project.Model.Chains.Length);
        var duplicate = entry.Session.Document.Project.Model.Chains[^1];
        Assert.Equal(duplicate.Id.Value, editor.Table.SelectedRow?.ObjectId);
        Assert.Contains("copy", duplicate.Name, StringComparison.OrdinalIgnoreCase);
        Assert.NotEqual(created.Id, duplicate.Id);

        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal(2, entry.Session.Document.Project.Model.Chains.Length);
    }


    [Fact]
    public void CustomPositionCountIsLimitedToTwoThroughEight()
    {
        var project = LoadCeriaProjectAsync();
        var groups = project.StateChangeGroups;
        var positions = Enumerable.Range(0, 9).Select(index => groups[index % groups.Length].Id).ToImmutableArray();
        var chain = new TransitionChain(
            TransitionChainId.New(),
            "Too long custom",
            TransitionPattern.Custom,
            positions,
            [.. Enumerable.Repeat(TransitionLinker.Dynamic, 8)],
            false);
        var detail = new TransitionChainDetailViewModel(chain, project, new TransitionPreviewService());

        Assert.True(detail.HasPatternError);
        Assert.Contains("TRN008", detail.PatternError!, StringComparison.Ordinal);
        Assert.False(detail.CanApply);
    }

    [Fact]
    public async Task RevertRestoresTheCommittedNameAndPattern()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        using var editor = CreateEditor(entry);
        var chain = entry.Project.Chains.Single();
        Assert.True(editor.RequestSelection(chain.Id.Value));
        var detail = Assert.IsType<TransitionChainDetailViewModel>(editor.Detail);

        detail.Name = "Uncommitted name";
        detail.SelectedPattern = TransitionPattern.Metropolis2;
        Assert.True(detail.HasUncommittedChanges);

        detail.Revert();

        Assert.Equal(chain.Name, detail.Name);
        Assert.Equal(chain.Pattern, detail.SelectedPattern);
        Assert.False(detail.HasUncommittedChanges);
        Assert.False(detail.HasPatternError);
    }

    [Fact]
    public async Task ForeignGroupRenameRefreshesThePickerWithoutDirtyingTheForm()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        using var editor = CreateEditor(entry);
        var chain = entry.Project.Chains.Single();
        Assert.True(editor.RequestSelection(chain.Id.Value));
        var detail = Assert.IsType<TransitionChainDetailViewModel>(editor.Detail);
        var group = entry.Project.StateChangeGroups.Single(candidate => candidate.Name == "O vacancy");

        var result = entry.Session.EditCoordinator.Apply(
            "Rename state-change group",
            (domainEditor, project) => domainEditor.UpdateStateChangeGroup(
                project,
                group with { Name = "O vacancy renamed" }));

        Assert.Equal(EditApplyOutcome.Applied, result.Outcome);
        Assert.False(detail.HasUncommittedChanges);
        Assert.Contains(
            detail.Positions[0].GroupPicker.FilteredOptions,
            option => option.DisplayName == "O vacancy renamed");
    }

    [Fact]
    public async Task BoundChainDeleteIsBlockedAndListsTheTransition()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        using var editor = CreateEditor(entry);
        var chain = entry.Project.Chains.Single();
        Assert.True(editor.RequestSelection(chain.Id.Value));

        editor.RemoveCommand.Execute(null);

        Assert.True(editor.HasBlockedDelete);
        Assert.Contains("O migration", editor.BlockedDeleteMessage!, StringComparison.Ordinal);
        Assert.Contains(entry.Session.Project.Model.Chains, candidate => candidate.Id == chain.Id);
    }

    [Fact]
    public async Task ReadOnlyDisablesTheChainFormAndCommands()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var session = ProjectSession.CreateStandalone(entry.Project, entry.Path, isReadOnly: true);
        using var editor = new TransitionChainEditorViewModel(
            session,
            new ShellRegionsViewModel(),
            new TransitionPreviewService());

        Assert.False(editor.AddCommand.CanExecute(null));
        Assert.True(editor.RequestSelection(entry.Project.Chains[0].Id.Value));
        var detail = Assert.IsType<TransitionChainDetailViewModel>(editor.Detail);
        Assert.False(detail.CanEditForm);
        Assert.False(detail.ApplyCommand.CanExecute(null));
        Assert.False(detail.AddPositionCommand.CanExecute(null));
    }

    [Fact]
    public Task CardsAndLinkersAreNamedFocusableControls() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
                using var editor = CreateEditor(entry);
                Assert.True(editor.RequestSelection(entry.Project.Chains.Single().Id.Value));
                var detail = Assert.IsType<TransitionChainDetailViewModel>(editor.Detail);
                var view = new TransitionChainDetailView { DataContext = detail };
                var window = new Window { Width = 1000, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var comboBoxes = view.GetVisualDescendants().OfType<ComboBox>().ToArray();
                    Assert.Contains(comboBoxes, box => AutomationProperties.GetName(box) == "Transition-chain pattern");
                    Assert.Contains(comboBoxes, box => AutomationProperties.GetName(box) == "Chain position group");
                    Assert.Contains(comboBoxes, box => AutomationProperties.GetName(box) == "Chain linker");
                    Assert.All(comboBoxes, box => Assert.True(box.Focusable));
                    Assert.All(comboBoxes, box => Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(box))));

                    var add = view.GetVisualDescendants().OfType<Button>()
                        .Single(button => AutomationProperties.GetName(button) == "Add chain position");
                    Assert.True(add.Focusable);
                    Assert.True(add.IsEffectivelyEnabled);
                }
                finally
                {
                    window.Close();
                }
            });

    private static Mocassin.Core.Project.Project LoadCeriaProjectAsync() =>
        ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj").GetAwaiter().GetResult().Project;

    private static void AssertLinkers(TransitionLinker[] expected, TransitionPattern pattern) =>
        Assert.Equal(expected, TransitionChainPatterns.Linkers(pattern).ToArray());

    private static void AssertStability(bool[] expected, TransitionPattern pattern) =>
        Assert.Equal(expected, TransitionChainPatterns.UnstablePositions(pattern).ToArray());

    private static TransitionChainEditorViewModel CreateEditor(ProjectWorkspaceEntry entry) =>
        new(entry.Session, new ShellRegionsViewModel(), new TransitionPreviewService());
}
