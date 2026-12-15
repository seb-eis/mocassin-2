// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Lattice;
using Mocassin.App.ViewModels.Editors.ModelTable;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Editors;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;

namespace Mocassin.App.Tests.Editors.Lattice;

/// <summary>
/// Pins the read-only default-building-block master-detail surface: the derived projection, the read-only detail
/// and links, the disabled commands, and the refresh behavior.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class DefaultBuildingBlockTests
{
    [Fact]
    public async Task CeriaReductionBuildingBlockUsesFirstSetParticleAndVoidOnUnstableSites()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var editor = new DefaultBuildingBlockEditorViewModel(entry.Session, new ShellRegionsViewModel());

        var rows = editor.Table.Rows.ToArray();
        Assert.Equal(3, rows.Length);
        Assert.Equal("Ce", rows[0].Cells[0].Text);
        Assert.Equal("Ce (Ce4+, +4 e)", rows[0].Cells[2].Text);
        Assert.Equal("first particle of Cerium site", rows[0].Cells[3].Text);
        Assert.Equal("O", rows[1].Cells[0].Text);
        Assert.Equal("O (O2-, -2 e)", rows[1].Cells[2].Text);
        Assert.Equal("O transition", rows[2].Cells[0].Text);
        Assert.Equal("∅ (Void, 0)", rows[2].Cells[2].Text);
        Assert.Equal("void (unstable site)", rows[2].Cells[3].Text);
    }

    [Fact]
    public async Task BuildingBlockRowsCoverEverySiteAndFlagNoUsableSet()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        var ce = LatticeTestSupport.Site(entry.Project, "Ce");
        var invalid = entry.Project with
        {
            Model = entry.Project.Model with
            {
                Structure = entry.Project.Model.Structure with
                {
                    Sites =
                    [
                        ce with { ParticleSetId = ParticleSetId.New() },
                        .. entry.Project.Structure.Sites.Where(site => site.Id != ce.Id),
                    ],
                },
            },
        };
        var session = LatticeTestSupport.Session(invalid, entry.Path);
        using var editor = new DefaultBuildingBlockEditorViewModel(session, new ShellRegionsViewModel());

        var row = Assert.Single(editor.Table.Rows, candidate => candidate.Cells[0].Text == "Ce");
        Assert.Equal("—", row.Cells[2].Text);
        Assert.Equal("no usable particle set", row.Cells[3].Text);
        Assert.Equal(ModelRowSeverity.Warning, row.Severity);
        Assert.Equal("No default", row.Cells[5].Text);

        Assert.True(editor.RequestSelection(ce.Id.Value));
        var detail = Assert.IsType<BuildingBlockDetailViewModel>(editor.Detail);
        Assert.Equal("—", detail.DefaultText);
        Assert.False(detail.HasParticleSet);
    }

    [Fact]
    public async Task FirstSetMemberChangeUpdatesTheDefaultAndRefreshesTheDetail()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var editor = new DefaultBuildingBlockEditorViewModel(entry.Session, new ShellRegionsViewModel());
        var ce = LatticeTestSupport.Site(entry.Project, "Ce");
        Assert.True(editor.RequestSelection(ce.Id.Value));
        var detail = Assert.IsType<BuildingBlockDetailViewModel>(editor.Detail);

        var set = entry.Project.Find(ce.ParticleSetId)!;
        var result = entry.Session.EditCoordinator.Apply(
            "Reorder cerium set",
            (projectEditor, project) => projectEditor.UpdateParticleSet(
                project,
                set with { ParticleIds = [.. set.ParticleIds.Reverse()] }));
        Assert.Equal(EditApplyOutcome.Applied, result.Outcome);

        var row = Assert.Single(editor.Table.Rows, candidate => candidate.Cells[0].Text == "Ce");
        Assert.Contains("Ce3+", row.Cells[2].Text);
        Assert.Contains("Ce3+", detail.DefaultText);
        Assert.False(detail.HasConflict);
    }

    [Fact]
    public async Task BuildingBlockAddRemoveAndDuplicateCommandsAreDisabled()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var editable = new DefaultBuildingBlockEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel());
        Assert.True(editable.RequestSelection(entry.Project.Structure.Sites[0].Id.Value));
        Assert.False(editable.AddCommand.CanExecute(null));
        Assert.False(editable.RemoveCommand.CanExecute(null));
        Assert.False(editable.DuplicateCommand.CanExecute(null));
        var undoDepth = entry.Session.Document.UndoStack.Length;
        editable.AddCommand.Execute(null);
        editable.RemoveCommand.Execute(null);
        editable.DuplicateCommand.Execute(null);
        Assert.Equal(undoDepth, entry.Session.Document.UndoStack.Length);

        var readOnlySession = ProjectSession.CreateStandalone(
            entry.Project,
            entry.Path,
            entry.LastWrittenUtc,
            isReadOnly: true);
        using var readOnly = new DefaultBuildingBlockEditorViewModel(
            readOnlySession,
            new ShellRegionsViewModel());
        Assert.True(readOnly.RequestSelection(entry.Project.Structure.Sites[0].Id.Value));
        Assert.False(readOnly.AddCommand.CanExecute(null));
        Assert.False(readOnly.RemoveCommand.CanExecute(null));
        Assert.False(readOnly.DuplicateCommand.CanExecute(null));
    }

    [Fact]
    public async Task BuildingBlockDetailIsReadOnlyAndAppliesNothing()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var editor = new DefaultBuildingBlockEditorViewModel(entry.Session, new ShellRegionsViewModel());
        Assert.True(editor.RequestSelection(entry.Project.Structure.Sites[0].Id.Value));
        var detail = Assert.IsType<BuildingBlockDetailViewModel>(editor.Detail);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        Assert.False(detail.CanApply);
        Assert.False(detail.ApplyCommand.CanExecute(null));
        detail.Commit();
        Assert.Equal(undoDepth, entry.Session.Document.UndoStack.Length);
        Assert.False(entry.Session.Document.IsDirty);
    }

    [Fact]
    public async Task OpenParticleSetNavigatesToTheOwningSet()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var editor = new DefaultBuildingBlockEditorViewModel(entry.Session, new ShellRegionsViewModel());
        var ce = LatticeTestSupport.Site(entry.Project, "Ce");
        Assert.True(editor.RequestSelection(ce.Id.Value));
        var detail = Assert.IsType<BuildingBlockDetailViewModel>(editor.Detail);
        ModelPath? requested = null;
        editor.NavigationRequested += (_, path) => requested = path;

        detail.OpenParticleSetCommand.Execute(null);

        Assert.NotNull(requested);
        Assert.Equal(ModelEditorDomains.ParticleSet, requested!.Domain);
        Assert.Equal(ce.ParticleSetId.Value, requested.ObjectId);
    }

    [Fact]
    public async Task BuildingBlockInspectorShowsTheDerivedRule()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var editor = new DefaultBuildingBlockEditorViewModel(entry.Session, new ShellRegionsViewModel());
        Assert.True(editor.RequestSelection(LatticeTestSupport.Site(entry.Project, "O").Id.Value));

        var inspector = Assert.IsType<Mocassin.App.ViewModels.Shell.InspectorSummaryViewModel>(
            editor.CreateInspector());
        Assert.Contains(inspector.Details, detail => detail.StartsWith("Default: ", StringComparison.Ordinal));
        Assert.Contains(inspector.Details, detail => detail.StartsWith("Particle set: Oxygen site", StringComparison.Ordinal));
    }

    [Fact]
    public Task EnterOnABuildingBlockRowFocusesTheReadOnlyDetail() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
                using var editor = new DefaultBuildingBlockEditorViewModel(
                    entry.Session,
                    new ShellRegionsViewModel());
                var ce = LatticeTestSupport.Site(entry.Project, "Ce");
                Assert.True(editor.RequestSelection(ce.Id.Value));
                var document = new ModelEditorDocumentViewModel(
                    ModelEditorDomains.DefaultBuildingBlockEditor,
                    editor);
                var view = new ModelEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1100, Height = 800, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    view.Table.Rows.Focus();
                    HeadlessSession.Pump(window);
                    window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                    HeadlessSession.Pump(window);

                    var button = window.GetVisualDescendants().OfType<Button>()
                        .Single(candidate => AutomationProperties.GetName(candidate) == "Open particle set");
                    Assert.True(button.IsFocused);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task SharedActionRowIsRenderedUnderTheListWithAllThreeButtonsDisabled() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
                using var editor = new DefaultBuildingBlockEditorViewModel(
                    entry.Session,
                    new ShellRegionsViewModel());
                var ce = LatticeTestSupport.Site(entry.Project, "Ce");
                Assert.True(editor.RequestSelection(ce.Id.Value));
                var document = new ModelEditorDocumentViewModel(
                    ModelEditorDomains.DefaultBuildingBlockEditor,
                    editor);
                var view = new ModelEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1100, Height = 800, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                HeadlessSession.Pump(window);
                try
                {
                    Assert.Equal(
                        ["Add", "Remove", "Duplicate"],
                        view.ActionButtons.Select(static button => button.Content?.ToString()));
                    Assert.Equal(
                        ["Add model object", "Remove selected model object", "Duplicate selected model object"],
                        view.ActionButtons.Select(AutomationProperties.GetName));
                    Assert.All(view.ActionButtons, button => Assert.True(button.IsVisible));
                    Assert.All(view.ActionButtons, button => Assert.False(button.IsEffectivelyEnabled));
                    var listBottom = view.Table.Rows.TranslatePoint(
                        new Avalonia.Point(0, view.Table.Rows.Bounds.Height),
                        view)!.Value.Y;
                    var actionTop = view.ActionRow.TranslatePoint(new Avalonia.Point(0, 0), view)!.Value.Y;
                    Assert.InRange(actionTop - listBottom, 3.5, 5.0);

                    view.Table.Rows.Focus();
                    HeadlessSession.Pump(window);
                    window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
                    HeadlessSession.Pump(window);
                    var focused = window.FocusManager?.GetFocusedElement() as Control;
                    Assert.NotNull(focused);
                    Assert.DoesNotContain(focused!, view.ActionButtons);
                }
                finally
                {
                    window.Close();
                }
            });
}
