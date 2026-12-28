// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.Energy;
using Mocassin.App.ViewModels.Shell;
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
    public async Task CutoffAboveHalfTheCellIsAcceptedWithoutAWarning()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);

        editor.Stable.CutoffText = "3.0";
        editor.Stable.RefreshPreviewNow();

        Assert.False(editor.Stable.HasCutoffError);
        var result = editor.Stable.Commit();
        Assert.Equal(EditApplyOutcome.Applied, result.Outcome);
        Assert.Equal(3.0, entry.Session.Project.Model.StableEnvironment!.Cutoff.Value, 6);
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

    [Fact]
    public async Task AppStyleEditorStartsWithNoFilterRows()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = new EnergyStableEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            new EnergyPreviewService(),
            new EnergyGeometryPreviewService(),
            new EnergyGeometryValidator(),
            TimeProvider.System,
            new Mocassin.App.Tests.TestSupport.InlineUiDispatcher());
        Assert.Empty(editor.Stable.Filters.Rows);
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

/// <summary>
/// Pins the 25A1 stable form's staged filters, radial highlight, revert, and inline diagnostics.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class EnergyStableFilterTests
{
    [Fact]
    public async Task DisabledFilterIsNotCommittedAndShellStillSeesIt()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);
        editor.Stable.Filters.AddCommand.Execute(null);
        var row = Assert.IsType<EnergyFilterRowViewModel>(editor.Stable.Filters.SelectedRow);

        row.IsEnabled = false;
        Assert.Single(editor.Stable.Filters.BuildFilters(2.7, includeDisabled: true));
        var result = editor.Stable.Commit();

        Assert.Equal(Mocassin.App.ViewModels.Editing.EditApplyOutcome.Applied, result.Outcome);
        Assert.Empty(entry.Session.Project.Model.StableEnvironment!.Filters);
        Assert.Single(editor.Stable.Filters.Rows);

        row.IsEnabled = true;
        editor.Stable.Commit();
        Assert.Single(entry.Session.Project.Model.StableEnvironment!.Filters);
    }

    [Fact]
    public async Task RadialDataAndSelectedFilterHighlightArePopulated()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);
        editor.Stable.SelectedDiagramSite = editor.Stable.DiagramSites.First();
        editor.Stable.RefreshPreviewNow();
        var center = Assert.IsType<Mocassin.App.ViewModels.Editors.ReferencePicker.ReferenceOption<Mocassin.Core.Ids.CellSiteId>>(
            editor.Stable.SelectedDiagramSite);
        var shell = new EnergyGeometryPreviewService().TryCreateShell(entry.Project.Model, center.Value, out _);
        var point = shell?.Points.FirstOrDefault(candidate => candidate.SiteId != center.Value);
        Assert.NotNull(point);

        editor.Stable.Filters.AddCommand.Execute(null);
        var row = Assert.IsType<EnergyFilterRowViewModel>(editor.Stable.Filters.SelectedRow);
        row.StartText = "0";
        row.EndText = "2.7";
        row.SiteAPicker.Selected = row.SiteAPicker.FilteredOptions.First(option => option.Value == center.Value);
        row.SiteBPicker.Selected = row.SiteBPicker.FilteredOptions.First(option => option.Value == point!.SiteId);
        editor.Stable.SelectedDiagramSite = center;
        editor.Stable.RefreshPreviewNow();

        Assert.True(editor.Stable.ShellSummary.HasData);
        Assert.True(editor.Stable.EmbeddedViewer.HasScene);
        Assert.Contains("removed by the selected filter", editor.Stable.ShellSummary.SummaryText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DisabledRowBeforeEnabledRowMarksEffectiveAndSelectedImagesCorrectly()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);
        editor.Stable.CutoffText = "5";
        editor.Stable.SelectedDiagramSite = editor.Stable.DiagramSites.First();
        editor.Stable.RefreshPreviewNow();
        var centerOption = editor.Stable.SelectedDiagramSite!;
        var center = centerOption.Value;
        var environment = entry.Project.Model.StableEnvironment ?? Mocassin.Core.Model.Energy.StableEnvironment.Default;
        var shell = new EnergyGeometryPreviewService().TryCreateShell(
            entry.Project.Model with
            {
                StableEnvironment = environment with
                {
                    Cutoff = new Mocassin.Core.Units.LengthAngstrom(5),
                    Filters = [],
                },
            },
            center,
            out _)!;
        var candidates = shell.Points.Where(candidate => candidate.SiteId != center).ToArray();
        var pointA = candidates[0];
        var pointB = candidates.FirstOrDefault(candidate =>
            candidate.SiteId != pointA.SiteId ||
            Math.Abs(candidate.DistanceAngstrom - pointA.DistanceAngstrom) > 0.05);
        Assert.NotNull(pointB);

        editor.Stable.Filters.AddCommand.Execute(null);
        var disabled = Assert.IsType<EnergyFilterRowViewModel>(editor.Stable.Filters.SelectedRow);
        ConfigureFilter(disabled, center, pointA.SiteId, pointA.DistanceAngstrom);
        disabled.IsEnabled = false;
        editor.Stable.Filters.AddCommand.Execute(null);
        var enabled = Assert.IsType<EnergyFilterRowViewModel>(editor.Stable.Filters.SelectedRow);
        ConfigureFilter(enabled, center, pointB!.SiteId, pointB.DistanceAngstrom);
        editor.Stable.Filters.SelectedRow = enabled;
        editor.Stable.SelectedDiagramSite = centerOption;
        editor.Stable.RefreshPreviewNow();

        Assert.Equal(0, disabled.StagedIndex);
        Assert.Equal(1, enabled.StagedIndex);
        var nodes = editor.Stable.EmbeddedViewer.Scene!.Nodes
            .Where(static node => node.NodeId.StartsWith("shell:point:", StringComparison.Ordinal))
            .ToArray();
        var nodeA = nodes.Single(node => node.NodeId == ShellPointNodeId(pointA));
        var nodeB = nodes.Single(node => node.NodeId == ShellPointNodeId(pointB));
        Assert.Contains("filtered:False", nodeA.Tag!.Detail, StringComparison.Ordinal);
        Assert.Contains("selectedFilter:False", nodeA.Tag.Detail, StringComparison.Ordinal);
        Assert.Contains("filters:0;", nodeA.Tag.Detail, StringComparison.Ordinal);
        Assert.Contains("filtered:True", nodeB.Tag!.Detail, StringComparison.Ordinal);
        Assert.Contains("selectedFilter:True", nodeB.Tag.Detail, StringComparison.Ordinal);
        Assert.Contains("filters:1;", nodeB.Tag.Detail, StringComparison.Ordinal);
        Assert.Contains(
            editor.Stable.EmbeddedViewer.Result!.Warnings,
            warning => warning.Contains("removed by 1 effective filter", StringComparison.OrdinalIgnoreCase));
    }

    private static void ConfigureFilter(
        EnergyFilterRowViewModel row,
        Mocassin.Core.Ids.CellSiteId center,
        Mocassin.Core.Ids.CellSiteId partner,
        double distance)
    {
        row.StartText = Math.Max(0, distance - 0.01).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        row.EndText = (distance + 0.01).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        row.SiteAPicker.Selected = row.SiteAPicker.FilteredOptions.First(option => option.Value == center);
        row.SiteBPicker.Selected = row.SiteBPicker.FilteredOptions.First(option => option.Value == partner);
    }

    private static string ShellPointNodeId(EnergyNeighbourPoint point) =>
        $"shell:point:{point.CenterP}:{point.SiteId.Value}:{point.PartnerP}:{point.Offset}";

    [Fact]
    public async Task InvalidRowBeforeTheSelectedRowDoesNotShiftTheHighlightIndex()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);
        editor.Stable.SelectedDiagramSite = editor.Stable.DiagramSites.First();
        editor.Stable.RefreshPreviewNow();
        var centerOption = editor.Stable.SelectedDiagramSite!;
        var center = centerOption.Value;
        var shell = new EnergyGeometryPreviewService().TryCreateShell(entry.Project.Model, center, out _);
        var point = shell!.Points.First(candidate => candidate.SiteId != center);

        editor.Stable.Filters.AddCommand.Execute(null);
        var invalid = Assert.IsType<EnergyFilterRowViewModel>(editor.Stable.Filters.SelectedRow);
        invalid.StartText = "2";
        invalid.EndText = "1";
        editor.Stable.Filters.AddCommand.Execute(null);
        var valid = Assert.IsType<EnergyFilterRowViewModel>(editor.Stable.Filters.SelectedRow);
        valid.StartText = (point.DistanceAngstrom - 0.01).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        valid.EndText = (point.DistanceAngstrom + 0.01).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        valid.SiteAPicker.Selected = valid.SiteAPicker.FilteredOptions.First(option => option.Value == center);
        valid.SiteBPicker.Selected = valid.SiteBPicker.FilteredOptions.First(option => option.Value == point.SiteId);
        editor.Stable.SelectedDiagramSite = centerOption;
        editor.Stable.RefreshPreviewNow();

        Assert.Equal(0, valid.StagedIndex);
        Assert.Contains("removed by the selected filter", editor.Stable.ShellSummary.SummaryText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RevertRestoresTheCommittedCutoff()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);
        editor.Stable.CutoffText = "3.0";

        editor.Stable.RevertCommand.Execute(null);

        Assert.Equal("2.7", editor.Stable.CutoffText);
        Assert.Equal(2.7, entry.Session.Project.Model.StableEnvironment!.Cutoff.Value, 6);
    }

    [Fact]
    public async Task FilterRangeSiteAndDuplicateDiagnosticsAreInline()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);
        editor.Stable.Filters.AddCommand.Execute(null);
        var row = Assert.IsType<EnergyFilterRowViewModel>(editor.Stable.Filters.SelectedRow);

        row.StartText = "2";
        row.EndText = "1";
        editor.Stable.RefreshPreviewNow();
        Assert.True(row.HasError);
        Assert.Contains("ENM003", row.Error, StringComparison.Ordinal);

        row.StartText = "0";
        row.EndText = "1";
        row.SiteBPicker.Selected = row.SiteAPicker.Selected;
        editor.Stable.RefreshPreviewNow();
        Assert.False(row.HasError);
        Assert.Null(row.Error);

        row.SiteBPicker.Selected = row.SiteBPicker.FilteredOptions.First(
            option => option.Value != row.SiteAPicker.Selected?.Value);
        editor.Stable.Filters.AddCommand.Execute(null);
        var duplicate = Assert.IsType<EnergyFilterRowViewModel>(editor.Stable.Filters.SelectedRow);
        duplicate.StartText = row.StartText;
        duplicate.EndText = row.EndText;
        duplicate.SiteAPicker.Selected = row.SiteAPicker.Selected;
        duplicate.SiteBPicker.Selected = row.SiteBPicker.Selected;
        editor.Stable.RefreshPreviewNow();
        var warning = Assert.Single(editor.Stable.Filters.Rows, candidate => candidate.HasWarning);
        Assert.Contains("ENM005", warning.Warning, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AppStyleEditorStartsWithNoFilterRows()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = new EnergyStableEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            new EnergyPreviewService(),
            new EnergyGeometryPreviewService(),
            new EnergyGeometryValidator(),
            TimeProvider.System,
            new Mocassin.App.Tests.TestSupport.InlineUiDispatcher());
        Assert.Empty(editor.Stable.Filters.Rows);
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
