// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Transitions.StateChangeGroups;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Editors;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Particles;
using Mocassin.Core.Model.Transitions;
using Mocassin.Core.Units;

namespace Mocassin.App.Tests.Editors.Transitions;

/// <summary>
/// Pins the state-change-group editor: ordered membership, group creation through Add/MakeGroupFromSelection, the
/// inline TRN005/TRN006/TRN017/TRN025 handling, the direct chain count, and the blocked/cascade delete behaviour.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class StateChangeGroupEditorTests
{
    [Fact]
    public async Task ColumnsAndRowsShowMemberAndDirectChainCounts()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        using var editor = CreateEditor(entry);
        var group = entry.Project.StateChangeGroups.Single(candidate => candidate.Name == "O vacancy");

        Assert.Equal(["Name", "Members", "Chains", "Status"], ColumnHeaders(editor));
        var row = editor.Table.Rows.Single(candidate => candidate.ObjectId == group.Id.Value);
        Assert.Equal("O vacancy", row.Cells[0].Text);
        Assert.Equal("1", row.Cells[1].Text);
        Assert.Equal("1", row.Cells[2].Text);
    }

    [Fact]
    public async Task MakeGroupFromSelectionKeepsTheGivenOrderAndIsOneUndoEntry()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "vehicle5.mocprj");
        using var editor = CreateEditor(entry);
        var first = entry.Project.StateChanges.Single(candidate => candidate.Name == "vacancy -> A");
        var second = entry.Project.StateChanges.Single(candidate => candidate.Name == "A -> vacancy");
        var ordered = ImmutableArray.Create(first.Id, second.Id);
        var orderedIds = ImmutableArray.Create(first.Id.Value, second.Id.Value);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        var groupId = editor.MakeGroupFromSelection("Reverse vacancy pair", orderedIds);

        Assert.NotNull(groupId);
        var group = entry.Session.Project.Find(groupId!.Value);
        Assert.NotNull(group);
        Assert.Equal(ordered.ToArray(), group!.StateChangeIds.ToArray());
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
        Assert.Equal(groupId.Value.Value, editor.Table.SelectedRow?.ObjectId);

        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Null(entry.Session.Project.Find(groupId.Value));
    }

    [Fact]
    public async Task OrderedMembershipSurvivesMoveAndApplyAsOneUndoEntry()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "vehicle5.mocprj");
        using var editor = CreateEditor(entry);
        var first = entry.Project.StateChanges.Single(candidate => candidate.Name == "vacancy -> A");
        var second = entry.Project.StateChanges.Single(candidate => candidate.Name == "A -> vacancy");
        var groupId = editor.MakeGroupFromSelection(
            "Movable pair",
            ImmutableArray.Create(first.Id.Value, second.Id.Value))!.Value;
        Assert.True(editor.RequestSelection(groupId.Value));
        var detail = Assert.IsType<StateChangeGroupDetailViewModel>(editor.Detail);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        Assert.True(detail.MoveMember(0, 1));
        var result = detail.Commit();

        Assert.Equal(EditApplyOutcome.Applied, result.Outcome);
        Assert.Equal(
            ImmutableArray.Create(second.Id, first.Id).ToArray(),
            entry.Session.Project.Find(groupId)!.StateChangeIds.ToArray());
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
    }

    [Fact]
    public async Task EmptyGroupIsInlineTrn005AndBlocksApply()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var group = new StateChangeGroup(StateChangeGroupId.New(), "Empty group", []);
        var detail = new StateChangeGroupDetailViewModel(group, entry.Project);

        Assert.True(detail.HasMembershipError);
        Assert.Contains("TRN005", detail.MembershipError!, StringComparison.Ordinal);
        Assert.False(detail.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public async Task MixedPhysicalAndChargeExchangeIsInlineTrn006()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var oxygen = entry.Project.Particles.Single(particle => particle.Symbol == "O");
        var oxygenMinus = new Particle(
            ParticleId.New(),
            "O-",
            "O",
            new ChargeElementary(-1d),
            IsVacancy: false);
        var physical = entry.Project.StateChanges.Single(candidate => candidate.Name == "O -> vacancy");
        var chargeExchange = new StateChange(
            StateChangeId.New(),
            "O -> O-",
            oxygen.Id,
            oxygenMinus.Id);
        var project = entry.Project with
        {
            Model = entry.Project.Model with
            {
                Particles = [.. entry.Project.Particles, oxygenMinus],
                StateChanges = [.. entry.Project.StateChanges, chargeExchange],
            },
        };
        var group = new StateChangeGroup(
            StateChangeGroupId.New(),
            "Mixed exchange",
            [physical.Id, chargeExchange.Id]);
        var detail = new StateChangeGroupDetailViewModel(group, project);

        Assert.True(detail.HasMembershipError);
        Assert.Contains("TRN006", detail.MembershipError!, StringComparison.Ordinal);
        Assert.False(detail.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public async Task MixedStableAndUnstableRoleIsInlineTrn025()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var stable = entry.Project.StateChanges.Single(candidate => candidate.Name == "O -> vacancy");
        var unstable = entry.Project.StateChanges.Single(candidate => candidate.Name == "O -> void");
        var group = new StateChangeGroup(
            StateChangeGroupId.New(),
            "Mixed role",
            [stable.Id, unstable.Id]);
        var detail = new StateChangeGroupDetailViewModel(group, entry.Project);

        Assert.True(detail.HasMembershipError);
        Assert.Contains("TRN025", detail.MembershipError!, StringComparison.Ordinal);
        Assert.False(detail.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public async Task DuplicateOrEmptyNameIsInlineTrn017()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var group = entry.Project.StateChangeGroups.Single(candidate => candidate.Name == "O vacancy");
        var detail = new StateChangeGroupDetailViewModel(group, entry.Project);

        detail.Name = "O unstable";
        Assert.True(detail.HasNameError);
        Assert.Contains("TRN017", detail.NameError!, StringComparison.Ordinal);
        Assert.False(detail.ApplyCommand.CanExecute(null));

        detail.Name = " ";
        Assert.True(detail.HasNameError);
        Assert.Contains("TRN017", detail.NameError!, StringComparison.Ordinal);

        detail.Name = "O vacancy";
        Assert.False(detail.HasNameError);
    }

    [Fact]
    public async Task BlockedDeleteListsTheDirectChainAndChangesNothing()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        using var editor = CreateEditor(entry);
        var group = entry.Project.StateChangeGroups.Single(candidate => candidate.Name == "O vacancy");
        Assert.True(editor.RequestSelection(group.Id.Value));

        editor.RemoveCommand.Execute(null);

        Assert.True(editor.HasBlockedDelete);
        Assert.Contains("3-site migration", editor.BlockedDeleteMessage!, StringComparison.Ordinal);
        Assert.Contains(entry.Session.Project.StateChangeGroups, candidate => candidate.Id == group.Id);
    }

    [Fact]
    public async Task CascadeRemovesChainsTransitionsAndReverseLinksAsOneUndoEntry()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "vehicle5.mocprj");
        using var editor = CreateEditor(entry);
        var group = entry.Project.StateChangeGroups.Single(candidate => candidate.Name == "A vacancy");
        var chains = entry.Project.Chains
            .Where(chain => chain.GroupIds.Contains(group.Id))
            .ToArray();
        var transitions = entry.Project.KineticTransitions.ToArray();
        Assert.Equal(2, chains.Length);
        Assert.Equal(2, transitions.Length);
        Assert.True(editor.RequestSelection(group.Id.Value));
        var detail = Assert.IsType<StateChangeGroupDetailViewModel>(editor.Detail);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        Assert.True(detail.HasCascadeDependents);
        Assert.Contains("Vehicle5", detail.CascadeSummary, StringComparison.Ordinal);

        detail.RequestCascadeCommand.Execute(null);
        Assert.True(detail.HasPendingCascade);
        detail.ConfirmCascadeCommand.Execute(null);

        Assert.DoesNotContain(entry.Session.Project.StateChangeGroups, candidate => candidate.Id == group.Id);
        foreach (var chain in chains)
        {
            Assert.DoesNotContain(entry.Session.Project.Chains, candidate => candidate.Id == chain.Id);
        }

        foreach (var transition in transitions)
        {
            Assert.DoesNotContain(
                entry.Session.Project.KineticTransitions,
                candidate => candidate.Id == transition.Id);
        }

        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);

        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Contains(entry.Session.Project.StateChangeGroups, candidate => candidate.Id == group.Id);
    }

    [Fact]
    public async Task DuplicateMembershipUsesAnEditorMessageNotTrn005()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        using var editor = CreateEditor(entry);
        var group = entry.Project.StateChangeGroups.Single(candidate => candidate.Name == "O vacancy");
        Assert.True(editor.RequestSelection(group.Id.Value));
        var detail = Assert.IsType<StateChangeGroupDetailViewModel>(editor.Detail);
        var member = Assert.Single(detail.Members);

        Assert.False(detail.AddMember(member.Id));

        Assert.True(detail.HasStatusMessage);
        Assert.DoesNotContain("TRN005", detail.StatusMessage!, StringComparison.Ordinal);
        Assert.Contains("already contains", detail.StatusMessage!, StringComparison.OrdinalIgnoreCase);
        Assert.Single(detail.Members);
    }

    [Fact]
    public async Task GroupEditorRendersMasterDetailWithoutTheRedundantMakeGroupPanel()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        await HeadlessSession.DispatchAsync(
            () =>
            {
                using var editor = CreateEditor(entry);
                var document = new ModelEditorDocumentViewModel(ModelEditorDomains.StateChangeGroups, editor);
                var view = new ModelEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1000, Height = 700, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    Assert.Null(editor.AuxiliaryPanel);
                    Assert.DoesNotContain(
                        view.TopCards.GetVisualDescendants().OfType<TextBlock>(),
                        block => string.Equals(block.Text, "Make group from selection", StringComparison.Ordinal));
                    Assert.Empty(view.TopCards.GetVisualDescendants().OfType<CheckBox>());

                    Assert.True(view.Add.IsVisible);
                    Assert.Same(editor.AddCommand, view.Add.Command);
                    Assert.Contains(view.Table, view.TableCard.GetVisualDescendants());
                    Assert.Contains(view.Detail, view.DetailCard.GetVisualDescendants());

                    var groupCount = entry.Session.Project.StateChangeGroups.Length;
                    editor.AddCommand.Execute(null);
                    HeadlessSession.Pump(window);
                    Assert.Equal(groupCount + 1, entry.Session.Project.StateChangeGroups.Length);
                }
                finally
                {
                    window.Close();
                }
            });
    }

    [Fact]
    public async Task ReadOnlyDisablesTheGroupEditorAndRefusesMakeGroup()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var session = Mocassin.App.ViewModels.Projects.ProjectSession.CreateStandalone(
            entry.Project,
            entry.Path,
            isReadOnly: true);
        using var editor = new StateChangeGroupEditorViewModel(session, new ShellRegionsViewModel());

        Assert.False(editor.AddCommand.CanExecute(null));
        Assert.True(editor.RequestSelection(entry.Project.StateChangeGroups[0].Id.Value));
        var detail = Assert.IsType<StateChangeGroupDetailViewModel>(editor.Detail);
        Assert.False(detail.CanEditForm);
        Assert.False(detail.ApplyCommand.CanExecute(null));
        Assert.Null(editor.MakeGroupFromSelection(
            "Forbidden group",
            [entry.Project.StateChanges[0].Id.Value]));
        Assert.Contains("read-only", editor.LastMakeGroupError!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(entry.Project.StateChangeGroups.Length, session.Project.StateChangeGroups.Length);
    }

    private static StateChangeGroupEditorViewModel CreateEditor(
        Mocassin.App.ViewModels.Projects.ProjectWorkspaceEntry entry) =>
        new(entry.Session, new ShellRegionsViewModel());

    private static string[] ColumnHeaders(StateChangeGroupEditorViewModel editor) =>
        [.. editor.Table.Columns.Select(static column => column.Header)];
}
