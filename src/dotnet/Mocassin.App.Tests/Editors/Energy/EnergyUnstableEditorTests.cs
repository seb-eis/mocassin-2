// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Energy;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Editors;
using Mocassin.App.Views.Viewer;
using Mocassin.Symmetry.Energy;

namespace Mocassin.App.Tests.Editors.Energy;

/// <summary>
/// Pins the unstable-environments table/detail: custom and inherited state, customize/inherit, sampled pairs,
/// and the foreign-environment conflict.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class EnergyUnstableEditorTests
{
    [Fact]
    public async Task CeriaUnstableSiteShowsCustomEnvironmentAndSampledPairs()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);
        var site = entry.Project.Structure.Sites.Single(candidate => candidate.Stability == Core.Model.Structure.SiteStability.Unstable);
        var row = editor.Table.Rows.Single(candidate => candidate.ObjectId == site.Id.Value);

        Assert.Equal("Custom", row.Cells[1].Text);
        Assert.True(editor.RequestSelection(site.Id.Value));
        var detail = Assert.IsType<UnstableEnvironmentDetailViewModel>(editor.Detail);
        Assert.True(detail.IsCustom);
        Assert.True(detail.SampledImages > 0);
        Assert.True(detail.SampledTables > 0);
    }

    [Fact]
    public async Task InheritRemovesTheCustomEnvironmentAndRevertsToInherited()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);
        var site = entry.Project.Structure.Sites.Single(candidate => candidate.Stability == Core.Model.Structure.SiteStability.Unstable);
        Assert.True(editor.RequestSelection(site.Id.Value));
        var detail = Assert.IsType<UnstableEnvironmentDetailViewModel>(editor.Detail);
        entry.Session.EditCoordinator.Apply(
            "Remove cluster",
            (projectEditor, project) => projectEditor.RemoveCluster(project, entry.Project.Model.Clusters[0].Id));
        Assert.True(editor.RequestSelection(site.Id.Value));
        detail = Assert.IsType<UnstableEnvironmentDetailViewModel>(editor.Detail);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        detail.RequestInheritCommand.Execute(null);
        detail.ConfirmInheritCommand.Execute(null);

        Assert.Empty(entry.Session.Project.Model.UnstableEnvironments);
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
        Assert.Equal("Inherited", editor.Table.Rows.Single(candidate => candidate.ObjectId == site.Id.Value).Cells[1].Text);
    }

    [Fact]
    public async Task CustomizeAddsTheStableCutoffAsOneUndoEntry()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var site = entry.Project.Structure.Sites.Single(candidate => candidate.Stability == Core.Model.Structure.SiteStability.Unstable);
        entry.Session.EditCoordinator.Apply(
            "Remove cluster",
            (projectEditor, project) => projectEditor.RemoveCluster(project, entry.Project.Model.Clusters[0].Id));
        entry.Session.EditCoordinator.Apply(
            "Remove environment",
            (projectEditor, project) => projectEditor.RemoveUnstableEnvironment(project, site.Id));
        using var editor = CreateEditor(entry);
        Assert.True(editor.RequestSelection(site.Id.Value));
        var detail = Assert.IsType<UnstableEnvironmentDetailViewModel>(editor.Detail);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        detail.CustomizeCommand.Execute(null);

        var environment = entry.Session.Project.FindEnvironment(site.Id);
        Assert.NotNull(environment);
        Assert.Equal(2.7, environment!.Cutoff.Value, 6);
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
    }

    [Fact]
    public async Task ForeignEnvironmentEditMarksTheOpenDetailConflicted()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);
        var site = entry.Project.Structure.Sites.Single(candidate => candidate.Stability == Core.Model.Structure.SiteStability.Unstable);
        Assert.True(editor.RequestSelection(site.Id.Value));
        var detail = Assert.IsType<UnstableEnvironmentDetailViewModel>(editor.Detail);
        var environment = entry.Project.FindEnvironment(site.Id)!;

        entry.Session.EditCoordinator.Apply(
            "Change environment cutoff",
            (projectEditor, project) => projectEditor.UpdateUnstableEnvironment(
                project,
                environment with { Cutoff = new Mocassin.Core.Units.LengthAngstrom(1.6) }));

        Assert.True(detail.HasConflict);
    }

    [Fact]
    public Task RadialShellHeadingSitsAboveTheDiagramLikeTheStableEnvironment() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ProjectFixtures.LoadCeriaAsync();
                using var editor = CreateEditor(entry);
                var site = entry.Project.Structure.Sites.Single(
                    candidate => candidate.Stability == Core.Model.Structure.SiteStability.Unstable);
                Assert.True(editor.RequestSelection(site.Id.Value));
                var document = new ModelEditorDocumentViewModel(
                    ModelEditorDomains.UnstableEnvironmentsEditor,
                    editor);
                var view = new ModelEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1100, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var heading = window.GetVisualDescendants().OfType<TextBlock>()
                        .Single(text => text.Text == "Radial shell");
                    var diagram = window.GetVisualDescendants().OfType<ViewerControl>().Single();
                    var diagramCard = diagram.GetVisualAncestors().OfType<Border>().First();
                    var headingTop = heading.TranslatePoint(new Point(0, 0), window)!.Value.Y;
                    var diagramTop = diagram.TranslatePoint(new Point(0, 0), window)!.Value.Y;
                    var headingLeft = heading.TranslatePoint(new Point(0, 0), window)!.Value.X;
                    var cardLeft = diagramCard.TranslatePoint(new Point(0, 0), window)!.Value.X;
                    Assert.True(
                        headingTop < diagramTop,
                        $"Radial shell heading top ({headingTop:F1}) must precede the diagram top ({diagramTop:F1}).");
                    Assert.InRange(Math.Abs(headingLeft - cardLeft), 0d, 1d);
                }
                finally
                {
                    window.Close();
                }
            });

    private static EnergyUnstableEditorViewModel CreateEditor(
        Mocassin.App.ViewModels.Projects.ProjectWorkspaceEntry entry) =>
        new(
            entry.Session,
            new ShellRegionsViewModel(),
            new EnergyPreviewService(),
            new EnergyGeometryPreviewService(),
            new EnergyGeometryValidator());
}

/// <summary>
/// Pins the 25A1 unstable filter validity, loaded validation, inherited counts/ring, copy staging, and inherit confirmation.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class EnergyUnstableFilterTests
{
    [Fact]
    public async Task UnstableFilterUsesFixedCentreAndCanBeApplied()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);
        var site = entry.Project.Structure.Sites.Single(
            candidate => candidate.Stability == Core.Model.Structure.SiteStability.Unstable);
        Assert.True(editor.RequestSelection(site.Id.Value));
        var detail = Assert.IsType<UnstableEnvironmentDetailViewModel>(editor.Detail);
        detail.Filters.AddCommand.Execute(null);
        var row = Assert.IsType<EnergyFilterRowViewModel>(detail.Filters.SelectedRow);
        Assert.NotNull(row.SiteAPicker.Selected);
        Assert.Equal(site.Id, row.SiteAPicker.Selected!.Value);

        row.StartText = "0";
        row.EndText = "1.5";
        row.SiteBPicker.Selected = row.SiteBPicker.FilteredOptions[0];
        detail.RefreshPreviewNow();
        var undoDepth = entry.Session.Document.UndoStack.Length;

        Assert.False(detail.HasCutoffError);
        Assert.True(detail.Filters.IsFormValid);
        Assert.True(detail.CanApply);
        var result = detail.Commit();

        Assert.Equal(Mocassin.App.ViewModels.Editing.EditApplyOutcome.Applied, result.Outcome);
        Assert.Single(entry.Session.Project.FindEnvironment(site.Id)!.Filters);
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
    }

    [Fact]
    public async Task LoadedUnstableFilterIsValidatedAtTheLoadedCutoff()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var site = entry.Project.Structure.Sites.Single(
            candidate => candidate.Stability == Core.Model.Structure.SiteStability.Unstable);
        var partner = entry.Project.Structure.Sites.First(
            candidate => candidate.Stability == Core.Model.Structure.SiteStability.Stable);
        var environment = entry.Project.FindEnvironment(site.Id)!;
        entry.Session.EditCoordinator.Apply(
            "Add filter",
            (projectEditor, project) => projectEditor.UpdateUnstableEnvironment(
                project,
                environment with
                {
                    Filters =
                    [
                        new Mocassin.Core.Model.Energy.InteractionFilter(
                            new Mocassin.Core.Units.LengthAngstrom(0d),
                            new Mocassin.Core.Units.LengthAngstrom(1.5),
                            site.Id,
                            partner.Id),
                    ],
                }));

        using var editor = CreateEditor(entry);
        Assert.True(editor.RequestSelection(site.Id.Value));
        var detail = Assert.IsType<UnstableEnvironmentDetailViewModel>(editor.Detail);

        Assert.False(detail.HasCutoffError);
        Assert.Single(detail.Filters.Rows);
        Assert.False(detail.Filters.Rows[0].HasError);
        Assert.True(detail.CanApply);
    }

    [Fact]
    public async Task InheritedSiteReportsEffectiveSampledPairsAndRing()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "interstitialcy5.mocprj");
        using var editor = CreateEditor(entry);
        var site = entry.Project.Structure.Sites.Last(
            candidate => candidate.Stability == Core.Model.Structure.SiteStability.Unstable);
        Assert.True(editor.RequestSelection(site.Id.Value));
        var detail = Assert.IsType<UnstableEnvironmentDetailViewModel>(editor.Detail);

        Assert.False(detail.IsCustom);
        Assert.True(detail.SampledImages > 0);
        Assert.True(detail.ShellSummary.HasData);
        Assert.True(detail.EmbeddedViewer.HasScene);
        Assert.Contains("inherited", detail.SampledText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CopyFromInheritedStagesTheFormAndApplyCreatesOneUndoEntry()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "interstitialcy5.mocprj");
        var sites = entry.Project.Structure.Sites
            .Where(candidate => candidate.Stability == Core.Model.Structure.SiteStability.Unstable)
            .ToArray();
        var stableCutoff = (entry.Project.Model.StableEnvironment
            ?? Mocassin.Core.Model.Energy.StableEnvironment.Default).Cutoff;
        entry.Session.EditCoordinator.Apply(
            "Add first environment",
            (projectEditor, project) => projectEditor.AddUnstableEnvironment(
                project,
                new Mocassin.Core.Model.Energy.UnstableEnvironment(sites[0].Id, stableCutoff, [])));
        using var editor = CreateEditor(entry);
        Assert.True(editor.RequestSelection(sites[1].Id.Value));
        var detail = Assert.IsType<UnstableEnvironmentDetailViewModel>(editor.Detail);
        Assert.True(detail.HasCopySources);
        detail.CopySource = detail.CopySources.First();
        detail.CopyCommand.Execute(null);

        Assert.True(detail.IsCustomMode);
        Assert.True(detail.HasUncommittedChanges);
        Assert.Single(entry.Session.Project.Model.UnstableEnvironments);
        var undoDepth = entry.Session.Document.UndoStack.Length;
        var result = detail.Commit();

        Assert.Equal(Mocassin.App.ViewModels.Editing.EditApplyOutcome.Applied, result.Outcome);
        Assert.Equal(2, entry.Session.Project.Model.UnstableEnvironments.Length);
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
    }

    [Fact]
    public async Task RemoveIsDisabledForAnInheritedSite()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "interstitialcy5.mocprj");
        using var editor = CreateEditor(entry);
        var site = entry.Project.Structure.Sites.Last(
            candidate => candidate.Stability == Core.Model.Structure.SiteStability.Unstable);
        Assert.True(editor.RequestSelection(site.Id.Value));
        var detail = Assert.IsType<UnstableEnvironmentDetailViewModel>(editor.Detail);

        Assert.False(detail.IsCustom);
        Assert.False(editor.RemoveCommand.CanExecute(null));

        detail.CustomizeCommand.Execute(null);
        Assert.True(detail.IsCustom);
        Assert.True(editor.RemoveCommand.CanExecute(null));
    }

    [Fact]
    public async Task InheritRequiresConfirmation()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var site = entry.Project.Structure.Sites.Single(
            candidate => candidate.Stability == Core.Model.Structure.SiteStability.Unstable);
        entry.Session.EditCoordinator.Apply(
            "Remove cluster",
            (projectEditor, project) => projectEditor.RemoveCluster(project, entry.Project.Model.Clusters[0].Id));
        using var editor = CreateEditor(entry);
        Assert.True(editor.RequestSelection(site.Id.Value));
        var detail = Assert.IsType<UnstableEnvironmentDetailViewModel>(editor.Detail);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        detail.RequestInheritCommand.Execute(null);
        Assert.True(detail.HasPendingInherit);
        Assert.NotNull(entry.Session.Project.FindEnvironment(site.Id));
        detail.ConfirmInheritCommand.Execute(null);

        Assert.Null(entry.Session.Project.FindEnvironment(site.Id));
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
    }

    [Fact]
    public async Task NoInheritedSiteReportsStatusInsteadOfSilence()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "interstitialcy5.mocprj");
        var sites = entry.Project.Structure.Sites
            .Where(candidate => candidate.Stability == Core.Model.Structure.SiteStability.Unstable)
            .ToArray();
        var stableCutoff = (entry.Project.Model.StableEnvironment
            ?? Mocassin.Core.Model.Energy.StableEnvironment.Default).Cutoff;
        foreach (var site in sites)
        {
            entry.Session.EditCoordinator.Apply(
                "Add environment",
                (projectEditor, project) => projectEditor.AddUnstableEnvironment(
                    project,
                    new Mocassin.Core.Model.Energy.UnstableEnvironment(site.Id, stableCutoff, [])));
        }

        using var editor = CreateEditor(entry);
        editor.AddCommand.Execute(null);

        Assert.True(editor.HasStatusMessage);
    }

    private static EnergyUnstableEditorViewModel CreateEditor(
        Mocassin.App.ViewModels.Projects.ProjectWorkspaceEntry entry) =>
        new(
            entry.Session,
            new ShellRegionsViewModel(),
            new EnergyPreviewService(),
            new EnergyGeometryPreviewService(),
            new EnergyGeometryValidator());
}
