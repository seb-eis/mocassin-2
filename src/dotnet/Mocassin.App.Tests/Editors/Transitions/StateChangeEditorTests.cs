// SPDX-License-Identifier: MIT

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Transitions.StateChanges;
using Mocassin.App.ViewModels.Editors.Usage;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Editors;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Transitions;
using Mocassin.Core.Units;

namespace Mocassin.App.Tests.Editors.Transitions;

/// <summary>
/// Pins the state-change editor: the donor/acceptor columns, the derived badges, the inline TRN003/TRN004/TRN017
/// handling, the self-change notice, and the blocked/cascade delete behaviour.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class StateChangeEditorTests
{
    [Fact]
    public async Task ColumnsAndRowsShowDonorAcceptorAndDirectGroupCount()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        using var editor = CreateEditor(entry);
        var voidChange = entry.Project.StateChanges.Single(change => change.Name == "O -> void");

        Assert.Equal(["Name", "Donor", "Acceptor", "Groups", "Status"], ColumnHeaders(editor));
        var row = editor.Table.Rows.Single(candidate => candidate.ObjectId == voidChange.Id.Value);
        Assert.Equal("O -> void", row.Cells[0].Text);
        Assert.Contains("O2-", row.Cells[1].Text, StringComparison.Ordinal);
        Assert.Contains("-2", row.Cells[1].Text, StringComparison.Ordinal);
        Assert.Contains("Void", row.Cells[2].Text, StringComparison.Ordinal);
        Assert.Equal("1", row.Cells[3].Text);
    }

    [Fact]
    public async Task AddCreatesOneUndoableStateChangeAndSelectsIt()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        using var editor = CreateEditor(entry);
        var originalCount = entry.Project.StateChanges.Length;
        var undoDepth = entry.Session.Document.UndoStack.Length;

        editor.AddCommand.Execute(null);

        Assert.Equal(originalCount + 1, entry.Session.Project.StateChanges.Length);
        Assert.NotNull(editor.Table.SelectedRow);
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
        var added = entry.Session.Project.Find(StateChangeId.Create(editor.Table.SelectedRow!.ObjectId));
        Assert.NotNull(added);
        Assert.Equal(ParticleId.Void, added!.AcceptorParticleId);

        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal(originalCount, entry.Session.Project.StateChanges.Length);
    }

    [Fact]
    public async Task UpdatingTheDonorIsOneUndoEntry()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        using var editor = CreateEditor(entry);
        var change = entry.Project.StateChanges.Single(candidate => candidate.Name == "O -> vacancy");
        var newDonor = entry.Project.Particles.Single(particle => particle.Name == "Ce4+").Id;
        Assert.True(editor.RequestSelection(change.Id.Value));
        var detail = Assert.IsType<StateChangeDetailViewModel>(editor.Detail);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        detail.DonorPicker.Selected = detail.DonorPicker.FilteredOptions.Single(option => option.Value == newDonor);
        var result = detail.Commit();

        Assert.Equal(EditApplyOutcome.Applied, result.Outcome);
        Assert.Equal(newDonor, entry.Session.Project.Find(change.Id)!.DonorParticleId);
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal(change.DonorParticleId, entry.Session.Project.Find(change.Id)!.DonorParticleId);
    }

    [Fact]
    public async Task BothVoidIsInlineTrn003AndBlocksApply()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var change = new StateChange(StateChangeId.New(), "void to void", ParticleId.Void, ParticleId.Void);
        var detail = new StateChangeDetailViewModel(change, entry.Project);

        Assert.True(detail.HasDonorError);
        Assert.True(detail.HasAcceptorError);
        Assert.Contains("TRN003", detail.DonorError!, StringComparison.Ordinal);
        Assert.Contains("TRN003", detail.AcceptorError!, StringComparison.Ordinal);
        Assert.False(detail.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public async Task VoidDonorChargedAcceptorWarnsTrn004()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "interstitialcy5.mocprj");
        var oxygen = entry.Project.Particles.Single(particle => particle.Symbol == "O");
        var change = new StateChange(
            StateChangeId.New(),
            "void to O",
            ParticleId.Void,
            oxygen.Id);
        var detail = new StateChangeDetailViewModel(change, entry.Project);

        Assert.True(detail.HasAcceptorWarning);
        Assert.Contains("TRN004", detail.AcceptorWarning!, StringComparison.Ordinal);
        Assert.False(detail.HasAcceptorError);
        Assert.Contains(detail.Badges, badge => badge.Contains("void donor", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SelfChangeShowsAnInformationalBadgeAndDoesNotClaimTrn002()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "interstitialcy5.mocprj");
        var change = entry.Project.StateChanges.Single(candidate => candidate.Name == "spectator O");
        var detail = new StateChangeDetailViewModel(change, entry.Project);

        Assert.True(detail.IsSelfChange);
        Assert.Contains(detail.Badges, badge => badge.Contains("self change", StringComparison.Ordinal));
        Assert.NotNull(detail.SelfChangeExplanation);
        Assert.Contains("chain", detail.SelfChangeExplanation!, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("TRN002", detail.SelfChangeExplanation!, StringComparison.Ordinal);
        Assert.False(detail.HasDonorError);
        Assert.False(detail.HasAcceptorError);
        Assert.False(detail.HasAcceptorWarning);
    }

    [Fact]
    public async Task DerivedBadgesNameVoidAcceptorVoidDonorAndChargedVacancy()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "interstitialcy5.mocprj");
        var voidAcceptor = entry.Project.StateChanges.Single(candidate => candidate.Name == "O -> void");
        var voidAcceptorDetail = new StateChangeDetailViewModel(voidAcceptor, entry.Project);
        Assert.Contains(
            voidAcceptorDetail.Badges,
            badge => badge.Contains("void acceptor", StringComparison.Ordinal));

        var oxygenParticle = entry.Project.Particles.Single(particle => particle.Symbol == "O");
        var voidDonor = new StateChange(
            StateChangeId.New(),
            "void to O",
            ParticleId.Void,
            oxygenParticle.Id);
        var voidDonorDetail = new StateChangeDetailViewModel(voidDonor, entry.Project);
        Assert.Contains(
            voidDonorDetail.Badges,
            badge => badge.Contains("void donor", StringComparison.Ordinal));

        var vacancy = entry.Project.Particles.Single(particle => particle.IsVacancy) with
        {
            Charge = new ChargeElementary(1d),
        };
        var chargedVacancyProject = entry.Project with
        {
            Model = entry.Project.Model with
            {
                Particles = [.. entry.Project.Particles.Select(particle =>
                    particle.Id == vacancy.Id ? vacancy : particle)],
            },
        };
        var oxygen = entry.Project.Particles.Single(particle => particle.Symbol == "O");
        var chargedVacancy = new StateChange(
            StateChangeId.New(),
            "charged vacancy pair",
            vacancy.Id,
            oxygen.Id);
        var chargedVacancyDetail = new StateChangeDetailViewModel(chargedVacancy, chargedVacancyProject);
        Assert.Contains(
            chargedVacancyDetail.Badges,
            badge => badge.Contains("charged vacancy", StringComparison.Ordinal));
    }

    [Fact]
    public async Task EmptyDerivedFactsShowNoneWhileBadgesStayEmpty()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var donor = entry.Project.Particles.Single(particle => particle.Name == "Ce4+").Id;
        var acceptor = entry.Project.Particles.Single(particle => particle.Name == "O2-").Id;
        var change = new StateChange(StateChangeId.New(), "Ce change", donor, acceptor);
        var detail = new StateChangeDetailViewModel(change, entry.Project);

        Assert.Empty(detail.Badges);
        Assert.Equal(["none"], detail.DerivedFacts);
    }

    [Fact]
    public Task EmptyDerivedFactsRenderTheNoneEntry() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
                var donor = entry.Project.Particles.Single(particle => particle.Name == "Ce4+").Id;
                var acceptor = entry.Project.Particles.Single(particle => particle.Name == "O2-").Id;
                var change = new StateChange(StateChangeId.New(), "Ce change", donor, acceptor);
                var project = entry.Project with
                {
                    Model = entry.Project.Model with
                    {
                        StateChanges = [.. entry.Project.Model.StateChanges, change],
                    },
                };
                var session = Mocassin.App.ViewModels.Projects.ProjectSession.CreateStandalone(project, entry.Path);
                using var editor = new StateChangeEditorViewModel(session, new ShellRegionsViewModel());
                Assert.True(editor.RequestSelection(change.Id.Value));
                var document = new ModelEditorDocumentViewModel(
                    ModelEditorDomains.StateChanges,
                    editor);
                var view = new ModelEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1100, Height = 800, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var badges = window.GetVisualDescendants().OfType<ItemsControl>()
                        .Single(items => AutomationProperties.GetName(items) == "State-change derived badges");
                    Assert.Contains(
                        badges.GetVisualDescendants().OfType<TextBlock>(),
                        text => text.Text == "none");
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public async Task DuplicateOrEmptyNameIsInlineTrn017()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var change = entry.Project.StateChanges.Single(candidate => candidate.Name == "O -> vacancy");
        var detail = new StateChangeDetailViewModel(change, entry.Project);

        detail.Name = "O -> void";
        Assert.True(detail.HasNameError);
        Assert.Contains("TRN017", detail.NameError!, StringComparison.Ordinal);
        Assert.False(detail.ApplyCommand.CanExecute(null));

        detail.Name = "   ";
        Assert.True(detail.HasNameError);
        Assert.Contains("TRN017", detail.NameError!, StringComparison.Ordinal);

        detail.Name = "O -> vacancy";
        Assert.False(detail.HasNameError);
    }

    [Fact]
    public async Task BlockedDeleteListsTheDirectGroupAndChangesNothing()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        using var editor = CreateEditor(entry);
        var change = entry.Project.StateChanges.Single(candidate => candidate.Name == "O -> vacancy");
        Assert.True(editor.RequestSelection(change.Id.Value));

        editor.RemoveCommand.Execute(null);

        Assert.True(editor.HasBlockedDelete);
        Assert.Contains("O vacancy", editor.BlockedDeleteMessage!, StringComparison.Ordinal);
        Assert.Contains(
            editor.SelectedUsages,
            usage => usage.Kind == ModelUsageKind.StateChangeGroup && usage.DisplayName == "O vacancy");
        Assert.Contains(entry.Session.Project.StateChanges, candidate => candidate.Id == change.Id);
    }

    [Fact]
    public async Task CascadeIsConfirmedListsEveryRemovalAndIsOneUndoEntry()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        using var editor = CreateEditor(entry);
        var change = entry.Project.StateChanges.Single(candidate => candidate.Name == "O -> vacancy");
        var group = entry.Project.StateChangeGroups.Single(candidate => candidate.Name == "O vacancy");
        var chain = entry.Project.Chains.Single();
        var transition = entry.Project.KineticTransitions.Single();
        Assert.True(editor.RequestSelection(change.Id.Value));
        var detail = Assert.IsType<StateChangeDetailViewModel>(editor.Detail);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        Assert.True(detail.HasCascadeDependents);
        Assert.Contains("O vacancy", detail.CascadeSummary, StringComparison.Ordinal);
        Assert.Contains("3-site migration", detail.CascadeSummary, StringComparison.Ordinal);
        Assert.Contains("O migration", detail.CascadeSummary, StringComparison.Ordinal);

        detail.RequestCascadeCommand.Execute(null);
        Assert.True(detail.HasPendingCascade);
        Assert.Contains(entry.Session.Project.StateChanges, candidate => candidate.Id == change.Id);

        detail.ConfirmCascadeCommand.Execute(null);

        Assert.DoesNotContain(entry.Session.Project.StateChanges, candidate => candidate.Id == change.Id);
        Assert.DoesNotContain(entry.Session.Project.StateChangeGroups, candidate => candidate.Id == group.Id);
        Assert.DoesNotContain(entry.Session.Project.Chains, candidate => candidate.Id == chain.Id);
        Assert.DoesNotContain(
            entry.Session.Project.KineticTransitions,
            candidate => candidate.Id == transition.Id);
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);

        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Contains(entry.Session.Project.StateChanges, candidate => candidate.Id == change.Id);
        Assert.Contains(entry.Session.Project.Chains, candidate => candidate.Id == chain.Id);
        Assert.Contains(
            entry.Session.Project.KineticTransitions,
            candidate => candidate.Id == transition.Id);
    }

    [Fact]
    public async Task ReadOnlyDisablesStateChangeEditing()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var session = Mocassin.App.ViewModels.Projects.ProjectSession.CreateStandalone(
            entry.Project,
            entry.Path,
            isReadOnly: true);
        using var editor = new StateChangeEditorViewModel(session, new ShellRegionsViewModel());

        Assert.False(editor.AddCommand.CanExecute(null));
        Assert.True(editor.RequestSelection(entry.Project.StateChanges[0].Id.Value));
        var detail = Assert.IsType<StateChangeDetailViewModel>(editor.Detail);
        Assert.False(detail.CanEditForm);
        Assert.False(detail.ApplyCommand.CanExecute(null));
    }

    private static StateChangeEditorViewModel CreateEditor(
        Mocassin.App.ViewModels.Projects.ProjectWorkspaceEntry entry) =>
        new(entry.Session, new ShellRegionsViewModel());

    private static string[] ColumnHeaders(StateChangeEditorViewModel editor) =>
        [.. editor.Table.Columns.Select(static column => column.Header)];
}
