// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Transitions.Mmc;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Editors;
using Mocassin.App.Views.Editors.Transitions.Mmc;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Structure;
using Mocassin.Core.Model.Transitions;
using Mocassin.Symmetry.Transitions;

namespace Mocassin.App.Tests.Editors.Transitions;

/// <summary>
/// Pins the 24B slice-4 MMC editor: table, chain/site restrictions, legal same-site exchange without a notice,
/// reverse constraints, exchange matrix, synchronous gate, undo, and accessibility.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class MetropolisTransitionEditorTests
{
    [Fact]
    public async Task TableShowsChainSitesAndReverseCount()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-mmc.mocprj");
        using var editor = CreateEditor(entry);
        var transition = entry.Project.MetropolisTransitions.Single();

        Assert.Equal(
            ["Name", "Chain", "Site A", "Site B", "Reverse"],
            editor.Table.Columns.Select(static column => column.Header));
        var row = editor.Table.Rows.Single(candidate => candidate.ObjectId == transition.Id.Value);
        Assert.Equal(transition.Name, row.Cells[0].Text);
        Assert.Equal("2-site exchange", row.Cells[1].Text);
        Assert.Equal("O", row.Cells[2].Text);
        Assert.Equal("O", row.Cells[3].Text);
        Assert.Equal("0", row.Cells[4].Text);
    }

    [Fact]
    public async Task CeriaSameSiteExchangeIsLegalAndMatrixMatchesThePreview()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-mmc.mocprj");
        using var editor = CreateEditor(entry);
        var transition = entry.Project.MetropolisTransitions.Single();
        Assert.True(editor.RequestSelection(transition.Id.Value));
        var detail = Assert.IsType<MetropolisTransitionDetailViewModel>(editor.Detail);
        var preview = new TransitionPreviewService().TryCreatePreview(transition, entry.Project, 1, 1, 1, out _);

        Assert.NotNull(preview);
        var siteA = entry.Project.Structure.Sites.Single(site => site.Id == transition.SiteAId);
        Assert.Equal(siteA.Id, transition.SiteBId);
        Assert.False(detail.HasSiteAError);
        Assert.False(detail.HasSiteBError);
        Assert.True(detail.CanApply);
        Assert.True(detail.HasMatrices);
        Assert.Equal(preview!.StateChangeMatrices.Length, detail.Matrices.Count);
        var names = Names(entry.Project, preview.ParticleOrder);
        for (var position = 0; position < detail.Matrices.Count; position++)
        {
            var matrix = detail.Matrices[position];
            Assert.Equal(names, matrix.ColumnLabels.ToArray());
            for (var donor = 0; donor < names.Length; donor++)
            {
                Assert.Equal(names[donor], matrix.Rows[donor].Label);
                for (var acceptor = 0; acceptor < names.Length; acceptor++)
                {
                    Assert.Equal(
                        preview.StateChangeMatrices[position][(donor * names.Length) + acceptor]
                            .ToString(CultureInfo.InvariantCulture),
                        matrix.Rows[donor].Cells[acceptor].Text);
                }
            }
        }
    }

    [Fact]
    public async Task IncompatibleChainIsTrn015AndBlocksApply()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var chain = entry.Project.Chains.Single();
        var site = entry.Project.Structure.Sites[0].Id;
        var transition = new MetropolisTransition(
            MetropolisTransitionId.New(),
            "Invalid chain",
            chain.Id,
            site,
            site,
            null);
        var detail = new MetropolisTransitionDetailViewModel(
            transition,
            entry.Project,
            new TransitionPreviewService(),
            new TransitionPathValidator());

        Assert.True(detail.HasChainError);
        Assert.Contains("TRN015", detail.ChainError!, StringComparison.Ordinal);
        Assert.False(detail.CanApply);
        Assert.False(detail.HasMatrices);
        Assert.DoesNotContain("0 position", detail.MatrixExplanation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnstableSiteIsTrn016AndBlocksApply()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-mmc.mocprj");
        var transition = entry.Project.MetropolisTransitions.Single();
        var unstable = entry.Project.Structure.Sites.Single(site => site.Stability == SiteStability.Unstable);
        var detail = new MetropolisTransitionDetailViewModel(
            transition with { SiteAId = unstable.Id },
            entry.Project,
            new TransitionPreviewService(),
            new TransitionPathValidator());

        Assert.True(detail.HasSiteAError);
        Assert.Contains("TRN016", detail.SiteAError!, StringComparison.Ordinal);
        Assert.False(detail.CanApply);
        Assert.False(detail.HasMatrices);
    }

    [Fact]
    public async Task ComplexCustomWithoutReverseWarnsTrn018ButCanCommit()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-mmc.mocprj");
        var group = entry.Project.StateChangeGroups.Single();
        var custom = new TransitionChain(
            TransitionChainId.New(),
            "Two-site custom",
            TransitionPattern.Custom,
            [group.Id, group.Id],
            [TransitionLinker.Dynamic],
            false);
        var site = entry.Project.Structure.Sites.First(candidate => candidate.Stability == SiteStability.Stable).Id;
        var transition = new MetropolisTransition(
            MetropolisTransitionId.New(),
            "Custom exchange",
            custom.Id,
            site,
            site,
            null);
        var project = entry.Project with
        {
            Model = entry.Project.Model with
            {
                Chains = [.. entry.Project.Model.Chains, custom],
                MetropolisTransitions = [.. entry.Project.Model.MetropolisTransitions, transition],
            },
        };
        var session = ProjectSession.CreateStandalone(project, entry.Path, entry.LastWrittenUtc);
        var modified = new ProjectWorkspaceEntry(session);
        using var editor = CreateEditor(modified);
        Assert.True(editor.RequestSelection(transition.Id.Value));
        var detail = Assert.IsType<MetropolisTransitionDetailViewModel>(editor.Detail);

        Assert.True(detail.HasReverseWarning);
        Assert.Contains("TRN018", detail.ReverseWarning!, StringComparison.Ordinal);
        Assert.True(detail.CanApply);
        Assert.Equal(EditApplyOutcome.Applied, detail.Commit().Outcome);
    }

    [Fact]
    public async Task AsymmetricAndMissingReverseAreTrn027()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "polaron-hop.mocprj");
        var forward = entry.Project.MetropolisTransitions.Single();
        var reverseId = MetropolisTransitionId.New();
        var reverse = forward with
        {
            Id = reverseId,
            Name = "Reverse",
            ReverseTransitionId = null,
            SiteAId = forward.SiteBId,
            SiteBId = forward.SiteAId,
        };
        var transitions = ImmutableArray.Create(forward with { ReverseTransitionId = reverseId }, reverse);
        var project = entry.Project with
        {
            Model = entry.Project.Model with { MetropolisTransitions = transitions },
        };
        var detail = new MetropolisTransitionDetailViewModel(
            transitions[0],
            project,
            new TransitionPreviewService(),
            new TransitionPathValidator());
        Assert.True(detail.HasReverseError);
        Assert.Contains("TRN027", detail.ReverseError!, StringComparison.Ordinal);

        var missing = new MetropolisTransitionDetailViewModel(
            transitions[0] with { ReverseTransitionId = MetropolisTransitionId.New() },
            project,
            new TransitionPreviewService(),
            new TransitionPathValidator());
        Assert.True(missing.HasReverseError);
        Assert.Contains("TRN027", missing.ReverseError!, StringComparison.Ordinal);
        Assert.False(missing.CanApply);

        var self = new MetropolisTransitionDetailViewModel(
            transitions[0] with { ReverseTransitionId = transitions[0].Id },
            project,
            new TransitionPreviewService(),
            new TransitionPathValidator());
        Assert.True(self.HasReverseError);
        Assert.Contains("TRN027", self.ReverseError!, StringComparison.Ordinal);
        Assert.False(self.CanApply);
    }

    [Fact]
    public async Task UnstableMetropolisGroupIsTrn012AndNeverCommits()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var unstableGroup = entry.Project.StateChangeGroups.Single(group => group.Name == "O unstable");
        var chain = new TransitionChain(
            TransitionChainId.New(),
            "Unstable Metropolis",
            TransitionPattern.Metropolis2,
            [unstableGroup.Id, unstableGroup.Id],
            [TransitionLinker.Dynamic],
            true);
        var site = entry.Project.Structure.Sites.First(candidate => candidate.Stability == SiteStability.Stable).Id;
        var transition = new MetropolisTransition(
            MetropolisTransitionId.New(),
            "Unstable exchange",
            chain.Id,
            site,
            site,
            null);
        var project = entry.Project with
        {
            Model = entry.Project.Model with
            {
                Chains = [.. entry.Project.Model.Chains, chain],
                MetropolisTransitions = [.. entry.Project.Model.MetropolisTransitions, transition],
            },
        };
        var session = ProjectSession.CreateStandalone(project, entry.Path, entry.LastWrittenUtc);
        var modified = new ProjectWorkspaceEntry(session);
        using var editor = CreateEditor(modified);
        Assert.True(editor.RequestSelection(transition.Id.Value));
        var detail = Assert.IsType<MetropolisTransitionDetailViewModel>(editor.Detail);
        var undoDepth = modified.Session.Document.UndoStack.Length;

        Assert.True(detail.HasChainError);
        Assert.Contains("TRN012", detail.ChainError!, StringComparison.Ordinal);
        Assert.False(detail.CanApply);
        var result = detail.Commit();
        Assert.NotEqual(EditApplyOutcome.Applied, result.Outcome);
        Assert.Equal(undoDepth, modified.Session.Document.UndoStack.Length);
    }

    [Fact]
    public async Task NameEditCommitsOneUndoEntryAndRefreshesTheMatrix()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-mmc.mocprj");
        using var editor = CreateEditor(entry);
        var transition = entry.Project.MetropolisTransitions.Single();
        Assert.True(editor.RequestSelection(transition.Id.Value));
        var detail = Assert.IsType<MetropolisTransitionDetailViewModel>(editor.Detail);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        detail.Name = " ";
        Assert.True(detail.HasNameError);
        Assert.Contains("TRN017", detail.NameError!, StringComparison.Ordinal);
        Assert.False(detail.CanApply);
        detail.Name = "Renamed exchange";
        var result = detail.Commit();

        Assert.Equal(EditApplyOutcome.Applied, result.Outcome);
        Assert.Equal("Renamed exchange", entry.Session.Project.Model.MetropolisTransitions.Single().Name);
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
        Assert.True(detail.HasMatrices);
        Assert.NotEmpty(detail.Matrices);
        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal(transition.Name, entry.Session.Project.Model.MetropolisTransitions.Single().Name);
    }

    [Fact]
    public async Task AddDuplicateAndRemoveUseOneUndoEntryEach()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-mmc.mocprj");
        using var editor = CreateEditor(entry);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        editor.AddCommand.Execute(null);

        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
        Assert.Equal(2, entry.Session.Project.Model.MetropolisTransitions.Length);
        var added = entry.Session.Project.Model.MetropolisTransitions[^1];
        Assert.Equal(added.Id.Value, editor.Table.SelectedRow?.ObjectId);

        editor.DuplicateCommand.Execute(null);
        Assert.Equal(undoDepth + 2, entry.Session.Document.UndoStack.Length);
        Assert.Equal(3, entry.Session.Project.Model.MetropolisTransitions.Length);
        Assert.Null(entry.Session.Project.Model.MetropolisTransitions[^1].ReverseTransitionId);

        editor.RemoveCommand.Execute(null);
        Assert.Equal(undoDepth + 3, entry.Session.Document.UndoStack.Length);
        Assert.Equal(2, entry.Session.Project.Model.MetropolisTransitions.Length);
        Assert.True(entry.Session.EditCoordinator.Undo());
    }

    [Fact]
    public async Task ReadOnlyDisablesTheMmcEditor()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-mmc.mocprj");
        var session = ProjectSession.CreateStandalone(entry.Project, entry.Path, isReadOnly: true);
        using var editor = new MetropolisTransitionEditorViewModel(
            session,
            new ShellRegionsViewModel(),
            new TransitionPreviewService(),
            new TransitionPathValidator());

        Assert.False(editor.AddCommand.CanExecute(null));
        Assert.True(editor.RequestSelection(entry.Project.MetropolisTransitions[0].Id.Value));
        var detail = Assert.IsType<MetropolisTransitionDetailViewModel>(editor.Detail);
        Assert.False(detail.CanEditForm);
        Assert.False(detail.ApplyCommand.CanExecute(null));
    }


    [Fact]
    public async Task TransitionLimitIsRefusedWithTrn019AndNoUndoEntry()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-mmc.mocprj");
        var chain = entry.Project.Chains.Single();
        var site = entry.Project.Structure.Sites[0].Id;
        var kinetic = Enumerable.Range(0, 100)
            .Select(index => new KineticTransition(
                KineticTransitionId.New(),
                $"Dummy {index}",
                chain.Id,
                [],
                null))
            .ToImmutableArray();
        var session = ProjectSession.CreateStandalone(
            entry.Project with { Model = entry.Project.Model with { KineticTransitions = kinetic } },
            entry.Path,
            entry.LastWrittenUtc);
        var modified = new ProjectWorkspaceEntry(session);
        using var editor = CreateEditor(modified);
        var undoDepth = modified.Session.Document.UndoStack.Length;

        editor.AddCommand.Execute(null);

        Assert.True(editor.HasLastEditError);
        Assert.Contains("TRN019", editor.LastEditError!, StringComparison.Ordinal);
        Assert.Equal(undoDepth, modified.Session.Document.UndoStack.Length);
        Assert.Single(modified.Session.Project.Model.MetropolisTransitions);
    }

    [Fact]
    public Task DetailExposesNamedSiteAndMatrixControls() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-mmc.mocprj");
                using var editor = CreateEditor(entry);
                Assert.True(editor.RequestSelection(entry.Project.MetropolisTransitions.Single().Id.Value));
                var detail = Assert.IsType<MetropolisTransitionDetailViewModel>(editor.Detail);
                var view = new MetropolisTransitionDetailView { DataContext = detail };
                var window = new Window { Width = 1100, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var named = view.GetVisualDescendants().OfType<Control>()
                        .Where(static control => control is Button or TextBox or ComboBox or ListBox)
                        .Where(static control => control.TemplatedParent is null)
                        .ToArray();
                    Assert.All(named, control => Assert.False(
                        string.IsNullOrWhiteSpace(AutomationProperties.GetName(control)),
                        $"{control.GetType().Name} has no accessible name."));
                    Assert.All(
                        named.Where(static control => control is Button or TextBox or ComboBox),
                        static control => Assert.True(control.Focusable));
                    var matrices = view.GetVisualDescendants().OfType<ItemsControl>()
                        .Single(items => AutomationProperties.GetName(items) == "Exchange matrices");
                    Assert.NotNull(matrices);
                    Assert.DoesNotContain(
                        view.GetVisualDescendants().OfType<TextBlock>(),
                        text => AutomationProperties.GetName(text) == "Same-site exchange explanation"
                            || text.Text?.Contains("Same-site exchange", StringComparison.Ordinal) == true);
                    Assert.DoesNotContain(
                        view.GetVisualDescendants().OfType<Control>(),
                        control => AutomationProperties.GetName(control) == "Search Metropolis transition chains");
                    var chain = view.GetVisualDescendants().OfType<ComboBox>()
                        .Single(combo => AutomationProperties.GetName(combo) == "Metropolis transition chain");
                    Assert.True(chain.IsEffectivelyEnabled);
                    Assert.NotEmpty(chain.Items);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task SameSiteExchangeHasNoNoticeAndStillAppliesWithNoWarningOrError() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-mmc.mocprj");
                using var editor = CreateEditor(entry);
                var transition = entry.Project.MetropolisTransitions.Single();
                Assert.True(editor.RequestSelection(transition.Id.Value));
                var detail = Assert.IsType<MetropolisTransitionDetailViewModel>(editor.Detail);
                var document = new ModelEditorDocumentViewModel(
                    ModelEditorDomains.MetropolisTransitions,
                    editor);
                var view = new ModelEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1200, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    Assert.DoesNotContain(
                        window.GetVisualDescendants().OfType<TextBlock>(),
                        text => AutomationProperties.GetName(text) == "Same-site exchange explanation");
                    Assert.DoesNotContain(
                        window.GetVisualDescendants().OfType<TextBlock>(),
                        text => text.Text?.Contains("same-site exchange", StringComparison.OrdinalIgnoreCase) == true);
                    Assert.False(detail.HasSiteAError);
                    Assert.False(detail.HasSiteBError);
                    Assert.Null(detail.ReverseError);
                    Assert.Null(detail.DefinitionError);
                    Assert.True(detail.CanApply);
                    detail.Name = "Same-site exchange applied";
                    var undoDepth = entry.Session.Document.UndoStack.Length;
                    var result = detail.Commit();
                    Assert.Equal(EditApplyOutcome.Applied, result.Outcome);
                    Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
                    Assert.Equal(
                        "Same-site exchange applied",
                        entry.Session.Project.Model.MetropolisTransitions.Single().Name);
                }
                finally
                {
                    window.Close();
                }
            });

    private static string[] Names(Mocassin.Core.Project.Project project, ImmutableArray<ParticleId> order) =>
        [.. order.Select(id => id == ParticleId.Void
            ? "∅"
            : project.Model.Particles.First(particle => particle.Id == id).Name)];

    private static MetropolisTransitionEditorViewModel CreateEditor(ProjectWorkspaceEntry entry) =>
        new(
            entry.Session,
            new ShellRegionsViewModel(),
            new TransitionPreviewService(),
            new TransitionPathValidator());
}
