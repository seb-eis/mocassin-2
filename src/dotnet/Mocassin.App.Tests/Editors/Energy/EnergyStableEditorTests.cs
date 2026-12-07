// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.Energy;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Model.Energy;
using Mocassin.Symmetry.Energy;

namespace Mocassin.App.Tests.Editors.Energy;

/// <summary>
/// Pins the stable-environment form: cutoff, staged filters, live totals, cutoff warning, apply and undo.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class EnergyStableEditorTests
{
    [Fact]
    public async Task CutoffEditCommitsOneUndoEntryAndReverts()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        editor.Stable.CutoffText = "3.0";
        var result = editor.Stable.Commit();

        Assert.Equal(EditApplyOutcome.Applied, result.Outcome);
        Assert.Equal(3.0, entry.Session.Project.Model.StableEnvironment!.Cutoff.Value, 6);
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);

        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal(2.7, entry.Session.Project.Model.StableEnvironment!.Cutoff.Value, 6);
    }

    [Fact]
    public async Task FilterAddRemoveAndDuplicateAreFormActionsCommittedTogether()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        Assert.Empty(editor.Stable.Filters.Rows);
        editor.Stable.Filters.AddCommand.Execute(null);
        editor.Stable.Filters.AddCommand.Execute(null);
        Assert.Equal(2, editor.Stable.Filters.Rows.Count);
        editor.Stable.Filters.SelectedRow = editor.Stable.Filters.Rows[0];
        editor.Stable.Filters.DuplicateCommand.Execute(null);
        Assert.Equal(3, editor.Stable.Filters.Rows.Count);
        editor.Stable.Filters.RemoveCommand.Execute(null);
        Assert.Equal(2, editor.Stable.Filters.Rows.Count);

        var result = editor.Stable.Commit();

        Assert.Equal(EditApplyOutcome.Applied, result.Outcome);
        Assert.Equal(2, entry.Session.Project.Model.StableEnvironment!.Filters.Length);
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
    }

    [Fact]
    public async Task NonPositiveCutoffIsInlineAndBlocksApply()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);
        var original = entry.Session.Project;

        editor.Stable.CutoffText = "0";

        Assert.True(editor.Stable.HasCutoffError);
        Assert.False(editor.Stable.CanApply);
        editor.Stable.Commit();
        Assert.Same(original, entry.Session.Project);
    }

    [Fact]
    public async Task PeriodicAmbiguityWarningIsShownAndDoesNotBlock()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);

        editor.Stable.CutoffText = "3.0";
        editor.Stable.RefreshPreviewNow();

        Assert.True(editor.Stable.HasCutoffWarning);
        Assert.Contains("ENM002", editor.Stable.CutoffWarning, StringComparison.Ordinal);
        var result = editor.Stable.Commit();
        Assert.Equal(EditApplyOutcome.Applied, result.Outcome);
    }

    [Fact]
    public async Task LiveTotalsArePopulatedFromTheSharedPreview()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);
        editor.Stable.RefreshPreviewNow();

        Assert.True(editor.Stable.Summary.StableP1Positions > 0);
        Assert.True(editor.Stable.Summary.PairImages > 0);
        Assert.True(editor.Stable.Summary.PairGeometries > 0);
        Assert.True(editor.Stable.Summary.UniquePairTables > 0);
        Assert.True(editor.Stable.CostPreview.IsAvailable);
    }

    private static EnergyStableEditorViewModel CreateEditor(
        Mocassin.App.ViewModels.Projects.ProjectWorkspaceEntry entry) =>
        new(
            entry.Session,
            new ShellRegionsViewModel(),
            new EnergyPreviewService(),
            new EnergyGeometryPreviewService(),
            new EnergyGeometryValidator());
}
