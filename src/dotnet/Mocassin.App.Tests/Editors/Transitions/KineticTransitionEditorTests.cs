// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Avalonia;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.Sites;
using Mocassin.App.ViewModels.Editors.Transitions.Kmc;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Editors.Transitions.Kmc;
using Mocassin.Core.Geometry;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Transitions;
using Mocassin.Symmetry.Geometry;
using Mocassin.Symmetry.Structure;
using Mocassin.Symmetry.Transitions;

namespace Mocassin.App.Tests.Editors.Transitions;

/// <summary>
/// Pins the 24B slice-3 KMC editor: table/detail projection, chain/reverse constraints, path mechanics, stability
/// coding, advisory preview counts, the synchronous path gate, and undo.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class KineticTransitionEditorTests
{
    [Fact]
    public async Task TableShowsChainPathExpandedStabilityAndReverseCount()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "interstitialcy5.mocprj");
        using var editor = CreateEditor(entry);
        var transition = entry.Project.KineticTransitions[0];
        var preview = new TransitionPreviewService().TryCreatePreview(transition, entry.Project, 1, 1, 1, out _);
        Assert.NotNull(preview);

        Assert.Equal(
            ["Name", "Chain", "Points", "Expanded", "Stability", "Reverse"],
            editor.Table.Columns.Select(static column => column.Header));
        var row = editor.Table.Rows.Single(candidate => candidate.ObjectId == transition.Id.Value);
        Assert.Equal(transition.Name, row.Cells[0].Text);
        Assert.Equal("Interstitialcy5", row.Cells[1].Text);
        Assert.Equal("5", row.Cells[2].Text);
        Assert.Equal(preview!.ExpandedPaths.Length.ToString(System.Globalization.CultureInfo.InvariantCulture), row.Cells[3].Text);
        Assert.Equal(KineticTransitionRules.StabilitySummary(preview.ResolvedPath), row.Cells[4].Text);
        Assert.Equal("1", row.Cells[5].Text);
    }

    [Fact]
    public async Task CeriaDetailResolvesStabilityGlyphsWordsAndOwningSites()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        using var editor = CreateEditor(entry);
        var transition = entry.Project.KineticTransitions.Single();
        Assert.True(editor.RequestSelection(transition.Id.Value));
        var detail = Assert.IsType<KineticTransitionDetailViewModel>(editor.Detail);

        Assert.Equal(3, detail.Points.Count);
        Assert.Equal(["stable", "unstable", "stable"], detail.Points.Select(static point => point.StabilityWord));
        Assert.Equal(["●", "◆", "●"], detail.Points.Select(static point => point.StabilityGlyph));
        Assert.Equal(["O", "O transition", "O"], detail.Points.Select(static point => point.SiteName));
        Assert.True(detail.HasProjection);
        Assert.Equal(3, detail.ProjectionPoints.Count);
        Assert.All(detail.ProjectionPoints, point => Assert.Contains(point.Word, point.AccessibleName, StringComparison.Ordinal));
        Assert.Equal("S U S", detail.StabilitySummary);
        Assert.True(detail.CanApply);
    }

    [Fact]
    public async Task ChainPickerShowsIncompatibleChainsAndReportsTrn023()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "polaron-hop.mocprj");
        var chain = entry.Project.Chains.Single();
        var transition = new KineticTransition(
            KineticTransitionId.New(),
            "Invalid chain",
            chain.Id,
            [Fractional3.Zero, Fractional3.Zero],
            null);
        var detail = new KineticTransitionDetailViewModel(
            transition,
            entry.Project,
            new TransitionPreviewService(),
            new TransitionPathValidator());

        Assert.True(detail.HasChainError);
        Assert.Contains("TRN023", detail.ChainError!, StringComparison.Ordinal);
        Assert.False(detail.CanApply);
    }

    [Fact]
    public async Task ComplexTransitionWithoutReverseWarnsTrn018ButCanCommit()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "interstitialcy5.mocprj");
        var transitions = entry.Project.Model.KineticTransitions
            .Select(static transition => transition with { ReverseTransitionId = null })
            .ToImmutableArray();
        var session = ProjectSession.CreateStandalone(
            entry.Project with { Model = entry.Project.Model with { KineticTransitions = transitions } },
            entry.Path,
            entry.LastWrittenUtc);
        var modified = new ProjectWorkspaceEntry(session);
        using var editor = CreateEditor(modified);
        var transition = modified.Project.Model.KineticTransitions[0];
        Assert.True(editor.RequestSelection(transition.Id.Value));
        var detail = Assert.IsType<KineticTransitionDetailViewModel>(editor.Detail);

        Assert.True(detail.HasReverseWarning);
        Assert.Contains("TRN018", detail.ReverseWarning!, StringComparison.Ordinal);
        Assert.True(detail.CanApply);
        Assert.Equal(EditApplyOutcome.Applied, detail.Commit().Outcome);
    }


    [Fact]
    public async Task MissingReverseTargetIsLoadedAsTrn027AndBlocksApply()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "interstitialcy5.mocprj");
        var forward = entry.Project.Model.KineticTransitions[0];
        var missing = KineticTransitionId.New();
        var transitions = entry.Project.Model.KineticTransitions
            .Select(candidate => candidate.Id == forward.Id
                ? candidate with { ReverseTransitionId = missing }
                : candidate)
            .ToImmutableArray();
        var session = ProjectSession.CreateStandalone(
            entry.Project with { Model = entry.Project.Model with { KineticTransitions = transitions } },
            entry.Path,
            entry.LastWrittenUtc);
        var modified = new ProjectWorkspaceEntry(session);
        using var editor = CreateEditor(modified);
        Assert.True(editor.RequestSelection(forward.Id.Value));
        var detail = Assert.IsType<KineticTransitionDetailViewModel>(editor.Detail);

        Assert.True(detail.HasReverseError);
        Assert.Contains("TRN027", detail.ReverseError!, StringComparison.Ordinal);
        Assert.False(detail.CanApply);
    }

    [Fact]
    public async Task AsymmetricReverseIsTrn027AndBlocksApply()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "interstitialcy5.mocprj");
        var forward = entry.Project.Model.KineticTransitions[0];
        var reverse = entry.Project.Model.KineticTransitions[1];
        var transitions = entry.Project.Model.KineticTransitions
            .Select(candidate => candidate.Id == reverse.Id
                ? candidate with { ReverseTransitionId = null }
                : candidate)
            .ToImmutableArray();
        var session = ProjectSession.CreateStandalone(
            entry.Project with { Model = entry.Project.Model with { KineticTransitions = transitions } },
            entry.Path,
            entry.LastWrittenUtc);
        var modified = new ProjectWorkspaceEntry(session);
        using var editor = CreateEditor(modified);
        Assert.True(editor.RequestSelection(forward.Id.Value));
        var detail = Assert.IsType<KineticTransitionDetailViewModel>(editor.Detail);

        Assert.True(detail.HasReverseError);
        Assert.Contains("TRN027", detail.ReverseError!, StringComparison.Ordinal);
        Assert.False(detail.CanApply);
    }


    [Fact]
    public async Task ExpressionRouteMatchesTheSamplePathAfterPeriodicImageEdits()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        using var editor = CreateEditor(entry);
        var transition = entry.Project.KineticTransitions.Single();
        Assert.True(editor.RequestSelection(transition.Id.Value));
        var detail = Assert.IsType<KineticTransitionDetailViewModel>(editor.Detail);

        detail.Points[0].AText = "0.25";
        detail.Points[0].BText = "0.25";
        detail.Points[0].CText = "0.25";
        detail.Points[1].AText = "0";
        detail.Points[1].BText = "0.25";
        detail.Points[1].CText = "0.25";
        detail.Points[2].AText = "0.25";
        detail.Points[2].BText = "0.25";
        detail.Points[2].CText = "0.75";

        Assert.Equal(transition.ReferencePath.ToArray(), detail.Points
            .Select(point => new Fractional3(
                double.Parse(point.AText, System.Globalization.CultureInfo.InvariantCulture),
                double.Parse(point.BText, System.Globalization.CultureInfo.InvariantCulture),
                double.Parse(point.CText, System.Globalization.CultureInfo.InvariantCulture)))
            .ToArray());
        Assert.True(detail.CanApply);
        Assert.Equal("96", detail.Summary.ExpandedPathsText);
        Assert.Equal("96", detail.Summary.ExpectedRulesText);
    }

    [Fact]
    public async Task PathMechanicsAddInsertRemoveAndDerive()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        using var editor = CreateEditor(entry);
        var transition = entry.Project.KineticTransitions.Single();
        Assert.True(editor.RequestSelection(transition.Id.Value));
        var detail = Assert.IsType<KineticTransitionDetailViewModel>(editor.Detail);

        detail.SelectedPoint = detail.Points[1];
        detail.InsertPointCommand.Execute(null);
        Assert.Equal(4, detail.Points.Count);
        Assert.Equal([0, 1, 2, 3], detail.Points.Select(static point => point.Index));

        detail.RemovePointCommand.Execute(null);
        Assert.Equal(3, detail.Points.Count);

        detail.AddPointCommand.Execute(null);
        Assert.Equal(4, detail.Points.Count);
        Assert.True(detail.HasPathError);

        detail.SelectedPoint = detail.Points[0];
        detail.DeriveFromChainCommand.Execute(null);
        Assert.Equal(3, detail.Points.Count);
        Assert.False(detail.HasPathError);
        Assert.NotEqual("—", detail.ExpandedPathCountText);
    }

    [Fact]
    public async Task UnmatchedPathPointIsAnExactFieldErrorAndNeverCommits()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        using var editor = CreateEditor(entry);
        var transition = entry.Project.KineticTransitions.Single();
        Assert.True(editor.RequestSelection(transition.Id.Value));
        var detail = Assert.IsType<KineticTransitionDetailViewModel>(editor.Detail);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        detail.Points[1].AText = "0.123";
        detail.Points[1].BText = "0.123";
        detail.Points[1].CText = "0.123";
        detail.RefreshPreviewNow();

        Assert.True(detail.HasPathError);
        Assert.Contains("TRN020", detail.PathError!, StringComparison.Ordinal);
        Assert.False(detail.CanApply);
        var result = detail.Commit();
        Assert.NotEqual(EditApplyOutcome.Applied, result.Outcome);
        Assert.Equal(undoDepth, entry.Session.Document.UndoStack.Length);
        Assert.Equal(
            transition.ReferencePath,
            entry.Session.Project.Model.KineticTransitions.Single().ReferencePath);
    }

    [Fact]
    public async Task NameEditCommitsOneUndoEntryAndUndoRestores()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        using var editor = CreateEditor(entry);
        var transition = entry.Project.KineticTransitions.Single();
        Assert.True(editor.RequestSelection(transition.Id.Value));
        var detail = Assert.IsType<KineticTransitionDetailViewModel>(editor.Detail);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        detail.Name = " ";
        Assert.True(detail.HasNameError);
        Assert.Contains("TRN017", detail.NameError!, StringComparison.Ordinal);
        Assert.False(detail.CanApply);
        detail.Name = "Renamed KMC";
        var result = detail.Commit();

        Assert.Equal(EditApplyOutcome.Applied, result.Outcome);
        Assert.Equal("Renamed KMC", entry.Session.Project.Model.KineticTransitions.Single().Name);
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
        Assert.True(detail.HasProjection);
        Assert.NotEqual("—", detail.ExpandedPathCountText);
        Assert.Contains("Advisory preview", detail.PreviewStatus!, StringComparison.Ordinal);
        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal(transition.Name, entry.Session.Project.Model.KineticTransitions.Single().Name);
        Assert.True(detail.HasProjection);
    }



    [Fact]
    public async Task DeleteIsBlockedByReverseLinkDependents()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "interstitialcy5.mocprj");
        using var editor = CreateEditor(entry);
        var forward = entry.Project.KineticTransitions[0];
        Assert.True(editor.RequestSelection(forward.Id.Value));

        editor.RemoveCommand.Execute(null);

        Assert.True(editor.HasBlockedDelete);
        Assert.Contains("Interstitialcy reverse", editor.BlockedDeleteMessage!, StringComparison.Ordinal);
        Assert.Contains(entry.Session.Project.Model.KineticTransitions, candidate => candidate.Id == forward.Id);
    }

    [Fact]
    public async Task AddDuplicateAndRemoveUseOneUndoEntryEach()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        using var editor = CreateEditor(entry);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        editor.AddCommand.Execute(null);

        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
        Assert.Equal(2, entry.Session.Project.Model.KineticTransitions.Length);
        var added = entry.Session.Project.Model.KineticTransitions[^1];
        Assert.Equal(added.Id.Value, editor.Table.SelectedRow?.ObjectId);
        Assert.Equal(2, entry.Project.StateChangeGroups.Length);

        editor.DuplicateCommand.Execute(null);

        Assert.Equal(undoDepth + 2, entry.Session.Document.UndoStack.Length);
        Assert.Equal(3, entry.Session.Project.Model.KineticTransitions.Length);
        var duplicate = entry.Session.Project.Model.KineticTransitions[^1];
        Assert.Equal(duplicate.Id.Value, editor.Table.SelectedRow?.ObjectId);
        Assert.Null(duplicate.ReverseTransitionId);

        editor.RemoveCommand.Execute(null);

        Assert.Equal(undoDepth + 3, entry.Session.Document.UndoStack.Length);
        Assert.Equal(2, entry.Session.Project.Model.KineticTransitions.Length);
        Assert.True(entry.Session.EditCoordinator.Undo());
    }

    [Fact]
    public async Task ReadOnlyDisablesTheKmcEditor()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var session = ProjectSession.CreateStandalone(entry.Project, entry.Path, isReadOnly: true);
        using var editor = new KineticTransitionEditorViewModel(
            session,
            new ShellRegionsViewModel(),
            new TransitionPreviewService(),
            new TransitionPathValidator());

        Assert.False(editor.AddCommand.CanExecute(null));
        Assert.True(editor.RequestSelection(entry.Project.KineticTransitions[0].Id.Value));
        var detail = Assert.IsType<KineticTransitionDetailViewModel>(editor.Detail);
        Assert.False(detail.CanEditForm);
        Assert.False(detail.ApplyCommand.CanExecute(null));
        Assert.False(detail.AddPointCommand.CanExecute(null));
    }

    [Fact]
    public async Task PathValidatorReportsLengthEndpointConsecutiveRepeatUnmatchedAndSequence()
    {
        var project = (await ProjectFixtures.LoadAsync("samples", "transitions", "interstitialcy5.mocprj")).Project;
        var chain = project.Chains.First(candidate => candidate.Pattern == TransitionPattern.Interstitialcy5);
        var sites = project.Structure.Sites;
        var o1 = sites.Single(site => site.Name == "O1").Fractional;
        var u1 = sites.Single(site => site.Name == "U1").Fractional;
        var o2 = sites.Single(site => site.Name == "O2").Fractional;
        var u2 = sites.Single(site => site.Name == "U2").Fractional;
        var o3 = sites.Single(site => site.Name == "O3").Fractional;
        var unmatched = new Fractional3(0.123, 0.123, 0.123);

        AssertPathError(project, chain, "TRN010", [o1, u1, o2, u2]);
        AssertPathError(project, chain, "TRN011", [o1, u1, o2, o3, Offset(u2, 1d)]);
        AssertPathError(project, chain, "TRN013", [o1, u1, o2, u2, Offset(u2, 1d)]);
        AssertPathError(project, chain, "TRN014", [o1, u1, o2, u2, u2]);
        AssertPathError(project, chain, "TRN020", [o1, u1, o2, unmatched, o3]);
        AssertPathError(project, chain, "TRN028", [o1, Offset(o1, 1d), Offset(o1, 2d), Offset(o1, 3d), Offset(o1, 4d)]);
    }


    [Fact]
    public async Task CustomChainUnstablePositionAndGroupRulesSurfaceTrn012AndTrn026()
    {
        var project = (await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj")).Project;
        var stableGroup = project.StateChangeGroups.Single(group => group.Name == "O vacancy");
        var custom = new TransitionChain(
            TransitionChainId.New(),
            "Custom stable groups",
            TransitionPattern.Custom,
            [stableGroup.Id, stableGroup.Id, stableGroup.Id],
            [TransitionLinker.Dynamic, TransitionLinker.Dynamic],
            false);
        var projectWithChain = project with
        {
            Model = project.Model with { Chains = [.. project.Model.Chains, custom] },
        };
        var site = project.Structure.Sites.Single(candidate => candidate.Name == "O").Fractional;
        var unstable = project.Structure.Sites.Single(candidate => candidate.Name == "O transition").Fractional;
        var transition = new KineticTransition(
            KineticTransitionId.New(),
            "Probe unstable group",
            custom.Id,
            [site, unstable, Offset(site, 1d)],
            null);
        var detail = new KineticTransitionDetailViewModel(
            transition,
            projectWithChain,
            new TransitionPreviewService(),
            new TransitionPathValidator());

        Assert.True(detail.HasPathError, detail.PathError);
        Assert.Contains("TRN012", detail.PathError!, StringComparison.Ordinal);
        Assert.Contains("TRN026", detail.PathError!, StringComparison.Ordinal);
        Assert.False(detail.CanApply);
    }

    [Fact]
    public async Task CustomChainWithoutAnUnstablePositionSurfacesTrn022()
    {
        var project = (await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj")).Project;
        var stableGroup = project.StateChangeGroups.Single(group => group.Name == "O vacancy");
        var custom = new TransitionChain(
            TransitionChainId.New(),
            "Custom without unstable",
            TransitionPattern.Custom,
            [stableGroup.Id, stableGroup.Id, stableGroup.Id],
            [TransitionLinker.Dynamic, TransitionLinker.Dynamic],
            false);
        var projectWithChain = project with
        {
            Model = project.Model with { Chains = [.. project.Model.Chains, custom] },
        };
        var site = project.Structure.Sites.Single(candidate => candidate.Name == "O").Fractional;
        var transition = new KineticTransition(
            KineticTransitionId.New(),
            "Probe no unstable",
            custom.Id,
            [site, Offset(site, 1d), Offset(site, 2d)],
            null);
        var detail = new KineticTransitionDetailViewModel(
            transition,
            projectWithChain,
            new TransitionPreviewService(),
            new TransitionPathValidator());

        Assert.True(detail.HasPathError, detail.PathError);
        Assert.Contains("TRN022", detail.PathError!, StringComparison.Ordinal);
        Assert.False(detail.CanApply);
    }

    [Fact]
    public async Task ProjectionUsesThe24ASiteProjectionCoordinates()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var site = entry.Project.Structure.Sites.Single(candidate => candidate.Name == "O");
        var siteDetail = new CellSiteDetailViewModel(
            site,
            isNew: false,
            entry.Project,
            new StructurePreviewService(),
            new StructureValidator());
        var preview = new StructurePreviewService().TryCreatePreview(entry.Project.Structure, 1, 1, 1, out _);
        Assert.NotNull(preview);
        var sites = entry.Project.Structure.Sites;
        var positions = preview!.PositionList
            .Select(position => new ResolvedPathPosition(
                sites[position.ReferenceSiteIndex].Id,
                position.P,
                position.Encoding,
                sites[position.ReferenceSiteIndex].Stability,
                position.Fractional))
            .ToImmutableArray();
        Assert.True(CellGeometry.TryCreate(entry.Project.Structure.Cell, out var geometry, out _));
        var projected = KineticPathProjectionBuilder.Build(positions, geometry, sites, "a–b");
        var expected = siteDetail.ProjectionPoints.ToDictionary(static point => point.P);

        Assert.NotEmpty(projected);
        Assert.Equal(expected.Count, projected.Length);
        foreach (var point in projected)
        {
            Assert.True(expected.TryGetValue(point.P, out var reference));
            Assert.Equal(reference!.X, point.X, 6);
            Assert.Equal(reference.Y, point.Y, 6);
        }
    }


    [Fact]
    public async Task TransitionLimitIsRefusedWithTrn019AndNoUndoEntry()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var chain = entry.Project.Chains.Single();
        var site = entry.Project.Structure.Sites[0].Id;
        var metropolis = Enumerable.Range(0, 100)
            .Select(index => new MetropolisTransition(
                MetropolisTransitionId.New(),
                $"Dummy {index}",
                chain.Id,
                site,
                site,
                null))
            .ToImmutableArray();
        var session = ProjectSession.CreateStandalone(
            entry.Project with { Model = entry.Project.Model with { MetropolisTransitions = metropolis } },
            entry.Path,
            entry.LastWrittenUtc);
        var modified = new ProjectWorkspaceEntry(session);
        using var editor = CreateEditor(modified);
        var undoDepth = modified.Session.Document.UndoStack.Length;

        editor.AddCommand.Execute(null);

        Assert.True(editor.HasLastEditError);
        Assert.Contains("TRN019", editor.LastEditError!, StringComparison.Ordinal);
        Assert.Equal(100, modified.Session.Project.Model.MetropolisTransitions.Length);
        Assert.Equal(undoDepth, modified.Session.Document.UndoStack.Length);
    }

    [Fact]
    public Task DetailExposesNamedPathControlsAndTheNewPointLayout() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
                using var editor = CreateEditor(entry);
                Assert.True(editor.RequestSelection(entry.Project.KineticTransitions.Single().Id.Value));
                var detail = Assert.IsType<KineticTransitionDetailViewModel>(editor.Detail);
                var view = new KineticTransitionDetailView { DataContext = detail };
                var window = new Window { Width = 1100, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                HeadlessSession.Pump(window);
                try
                {
                    var named = view.GetVisualDescendants().OfType<Control>()
                        .Where(static control => control is Button or TextBox or ComboBox or ListBox)
                        .Where(static control => control.TemplatedParent is null)
                        .ToArray();
                    Assert.NotEmpty(named);
                    Assert.All(named, control => Assert.False(
                        string.IsNullOrWhiteSpace(AutomationProperties.GetName(control)),
                        $"{control.GetType().Name} has no accessible name."));
                    Assert.DoesNotContain(
                        view.GetVisualDescendants().OfType<Control>(),
                        control => AutomationProperties.GetName(control) is
                            "Auto-fill source site" or "Add auto-fill site" or "Remove auto-fill site"
                            or "Clear auto-fill sites" or "Auto-fill path from sites"
                            or "Use site for path point" or "Path point site picker"
                            or "Search kinetic transition chains");
                    Assert.DoesNotContain(
                        view.GetVisualDescendants().OfType<TextBlock>(),
                        text => text.Text == "Auto-fill from sites");
                    Assert.Contains(
                        view.GetVisualDescendants().OfType<ComboBox>(),
                        combo => AutomationProperties.GetName(combo) == "Kinetic transition chain");
                    var list = view.GetVisualDescendants().OfType<ListBox>()
                        .Single(box => AutomationProperties.GetName(box) == "Reference path points");
                    Assert.NotNull(list);
                    var fieldGrid = list.GetVisualDescendants().OfType<Grid>()
                        .First(grid => grid.ColumnDefinitions.Count == 3
                            && grid.Children.OfType<TextBox>().Count() == 3);
                    var rowGrid = fieldGrid.GetVisualAncestors().OfType<Grid>()
                        .First(grid => grid.ColumnDefinitions.Count == 3
                            && grid.ColumnDefinitions[0].Width.IsAbsolute
                            && grid.ColumnDefinitions[1].Width.IsStar
                            && grid.ColumnDefinitions[2].Width.IsStar);
                    Assert.Equal(32d, rowGrid.ColumnDefinitions[0].Width.Value);
                    Assert.Equal(4d, rowGrid.ColumnDefinitions[1].Width.Value, 3);
                    Assert.Equal(1d, rowGrid.ColumnDefinitions[2].Width.Value, 3);
                    var fieldsPane = rowGrid.Children.OfType<StackPanel>().Single(panel => Grid.GetColumn(panel) == 1);
                    var infoPane = rowGrid.Children.OfType<StackPanel>().Single(panel => Grid.GetColumn(panel) == 2);
                    var ratio = fieldsPane.Bounds.Width / (fieldsPane.Bounds.Width + infoPane.Bounds.Width);
                    Assert.InRange(ratio, 0.75d, 0.85d);
                    var fieldsRight = fieldsPane.TranslatePoint(
                        new Avalonia.Point(fieldsPane.Bounds.Width, 0),
                        rowGrid)!.Value.X;
                    var infoLeft = infoPane.TranslatePoint(new Avalonia.Point(0, 0), rowGrid)!.Value.X;
                    Assert.True(fieldsRight <= infoLeft + 0.5, $"Fields right ({fieldsRight:F1}) must precede info left ({infoLeft:F1}).");
                    Assert.True(
                        infoPane.Bounds.Top < fieldsPane.Bounds.Bottom && infoPane.Bounds.Bottom > fieldsPane.Bounds.Top,
                        "The stability/site info block must share the fields' vertical band.");
                    var projection = view.GetVisualDescendants().OfType<KineticPathProjectionControl>().Single();
                    Assert.Equal(detail.ProjectionPoints.Count * 2, projection.Children.Count);
                    Assert.All(
                        detail.ProjectionPoints,
                        point =>
                        {
                            Assert.InRange(point.X, 0d, 300d);
                            Assert.InRange(point.Y, 0d, 300d);
                        });
                }
                finally
                {
                    window.Close();
                }
            });

    private static Fractional3 Offset(Fractional3 point, double a) =>
        new(point.A + a, point.B, point.C);

    private static void AssertPathError(
        Mocassin.Core.Project.Project project,
        TransitionChain chain,
        string code,
        Fractional3[] path)
    {
        var transition = new KineticTransition(
            KineticTransitionId.New(),
            $"Probe {code}",
            chain.Id,
            [.. path],
            null);
        var detail = new KineticTransitionDetailViewModel(
            transition,
            project,
            new TransitionPreviewService(),
            new TransitionPathValidator());

        Assert.True(
            detail.HasPathError,
            $"{code}: chain={detail.ChainError}; point={detail.PointError}; path={detail.PathError}; name={detail.NameError}");
        Assert.Contains(code, detail.PathError!, StringComparison.Ordinal);
        Assert.False(detail.CanApply);
    }

    private static KineticTransitionEditorViewModel CreateEditor(ProjectWorkspaceEntry entry) =>
        new(
            entry.Session,
            new ShellRegionsViewModel(),
            new TransitionPreviewService(),
            new TransitionPathValidator());
}
