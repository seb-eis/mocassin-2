// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Mocassin.App.Composition;
using Mocassin.App.Tests.Editors.Lattice;
using Mocassin.App.Tests.Editors.Lattice.Dopings;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Energy;
using Mocassin.App.ViewModels.Editors.Energy.Clusters;
using Mocassin.App.ViewModels.Editors.Lattice;
using Mocassin.App.ViewModels.Editors.Particles;
using Mocassin.App.ViewModels.Editors.Sets;
using Mocassin.App.ViewModels.Editors.Transitions.Chains;
using Mocassin.App.ViewModels.Editors.Transitions.Kmc;
using Mocassin.App.ViewModels.Editors.Transitions.StateChangeGroups;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Editors;
using Mocassin.App.Views.Editors.Energy.Clusters;
using Mocassin.App.Views.Editors.Sets;
using Mocassin.Packages.Energy;
using Mocassin.Symmetry.Energy;
using Mocassin.Symmetry.Transitions;

namespace Mocassin.App.Tests.Editors;

/// <summary>Pins the shared list-action contract, ordering, right-click target rules, and read-only menus.</summary>
[Trait("Tier", "PR-fast")]
public sealed class EditableListContextMenuTests
{
    [Fact]
    public async Task EveryListOwnerMatchesTheFrozenPackageBOrderAndMetadata()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var layout = new ShellRegionsViewModel();
        using (var particles = new ParticlesEditorViewModel(entry.Session, layout))
        {
            AssertActions(particles.ListActions, ["Add", "Remove", "Duplicate"]);
            Assert.Equal([false, true, true], particles.ListActions.Select(action => action.RequiresSelection));
            Assert.DoesNotContain(particles.ListActions, action => action.Label == "Show usages");
        }

        var filters = new EnergyFilterTableViewModel(true);
        AssertActions(filters.ListActions, ["Add", "Remove", "Duplicate"]);

        var transitionEntry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var chain = new TransitionChainDetailViewModel(
            transitionEntry.Project.Chains.Single(),
            transitionEntry.Project,
            new TransitionPreviewService());
        AssertActions(chain.ListActions, ["Add", "Remove", "Move up", "Move down"]);

        using (var kmc = new KineticTransitionDetailViewModel(
                   transitionEntry.Project.KineticTransitions.Single(),
                   transitionEntry.Project,
                   new TransitionPreviewService(),
                   new TransitionPathValidator()))
        {
            AssertActions(kmc.ListActions, ["Add", "Insert", "Remove", "Derive", "Refresh"]);
            Assert.Equal([false, true, true, false, false], kmc.ListActions.Select(action => action.RequiresSelection));
        }

        var set = entry.Project.Model.ParticleSets.First();
        var setDetail = new ParticleSetDetailViewModel(set, entry.Project);
        AssertActions(setDetail.ListActions, ["Remove", "Move up", "Move down"]);
        AssertActions(setDetail.SourceListActions, ["Add to set"]);

        var group = transitionEntry.Project.StateChangeGroups.First();
        var groupDetail = new StateChangeGroupDetailViewModel(group, transitionEntry.Project);
        AssertActions(groupDetail.ListActions, ["Remove", "Move up", "Move down"]);
        AssertActions(groupDetail.SourceListActions, ["Add to group"]);

        var latticeEntry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using (var doping = DopingTestSupport.Editor(latticeEntry))
        {
            AssertActions(doping.ListActions, ["Add", "Remove", "Duplicate", "Move up", "Move down"]);
        }

        using (var buildingBlock = new DefaultBuildingBlockEditorViewModel(latticeEntry.Session, layout))
        {
            AssertActions(buildingBlock.ListActions, ["Add", "Remove", "Duplicate"]);
            buildingBlock.RequestSelection(latticeEntry.Project.Structure.Sites[0].Id.Value);
            Assert.All(buildingBlock.ListActions, action => Assert.False(action.Command.CanExecute(null), action.Label));
        }

        var clusterEntry = await ProjectFixtures.LoadCeriaAsync();
        using (var clusters = CreateClusterEditor(clusterEntry))
        {
            Assert.True(clusters.RequestSelection(clusterEntry.Project.Model.Clusters.Single().Id.Value));
            var detail = Assert.IsType<ClusterDetailViewModel>(clusters.Detail);
            AssertActions(detail.ListActions, ["Add", "Remove", "Duplicate", "Move up", "Move down"]);
        }
    }

    [Fact]
    public async Task ReadOnlyClusterOffsetCommandsAreDisabledAndGuarded()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var readOnly = ProjectSession.CreateStandalone(entry.Project, entry.Path, isReadOnly: true);
        var readOnlyEntry = new ProjectWorkspaceEntry(readOnly);
        using var clusters = CreateClusterEditor(readOnlyEntry);
        var cluster = readOnly.Project.Model.Clusters.Single();
        Assert.True(clusters.RequestSelection(cluster.Id.Value));
        var detail = Assert.IsType<ClusterDetailViewModel>(clusters.Detail);
        Assert.False(detail.CanEditForm);
        var count = detail.OffsetRows.Count;
        var before = detail.OffsetRows.Select(row => row.AText).ToArray();
        detail.SelectedOffsetRow = detail.OffsetRows[0];

        Assert.All(
            detail.ListActions,
            action => Assert.False(action.Command.CanExecute(null), action.Label));

        detail.AddOffsetCommand.Execute(null);
        detail.RemoveOffsetCommand.Execute(null);
        detail.DuplicateOffsetCommand.Execute(null);
        detail.MoveUpCommand.Execute(null);
        detail.MoveDownCommand.Execute(null);

        Assert.Equal(count, detail.OffsetRows.Count);
        Assert.Equal(before, detail.OffsetRows.Select(row => row.AText));
    }

    [Fact]
    public Task MainTableRightClickSelectsRowDisablesOnEmptySpaceAndPreservesMultiSelection() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ProjectFixtures.LoadCeriaAsync();
                using var editor = new ParticlesEditorViewModel(entry.Session, new ShellRegionsViewModel());
                var document = new ModelEditorDocumentViewModel(ModelEditorDomains.Particles, editor);
                var view = new ModelEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1000, Height = 700, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var list = window.GetVisualDescendants().OfType<ListBox>()
                        .Single(control => AutomationProperties.GetName(control) == "Model table rows");
                    var items = list.GetVisualDescendants().OfType<ListBoxItem>().ToList();
                    Assert.True(items.Count >= 3);

                    editor.Table.UpdateSelection([editor.Table.Rows[1], editor.Table.Rows[2]]);
                    HeadlessSession.Pump(window);
                    RightClick(window, items[1]);
                    var menu = Assert.IsType<ContextMenu>(list.ContextMenu);
                    Assert.Equal(["Add", "Remove", "Duplicate"], menu.Items.OfType<MenuItem>().Select(item => item.Header));
                    Assert.Equal(2, editor.Table.SelectedRows.Count);
                    Assert.All(menu.Items.OfType<MenuItem>(), item => Assert.True(item.Command!.CanExecute(null)));
                    Assert.All(
                        menu.Items.OfType<MenuItem>(),
                        item => Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(item))));

                    var selectedIds = editor.Table.SelectedRows.Select(row => row.ObjectId).ToHashSet();
                    var targetRow = editor.Table.Rows.First(row => !selectedIds.Contains(row.ObjectId));
                    var targetItem = items.Single(item => ReferenceEquals(item.DataContext, targetRow));
                    RightClick(window, targetItem);
                    HeadlessSession.Pump(window);
                    Assert.Single(editor.Table.SelectedRows);
                    Assert.Equal(targetRow.ObjectId, editor.Table.SelectedRows[0].ObjectId);

                    var emptyPoint = list.TranslatePoint(
                        new Point(list.Bounds.Width - 8, list.Bounds.Height / 2d),
                        window)!.Value;
                    window.MouseDown(emptyPoint, MouseButton.Right, RawInputModifiers.RightMouseButton);
                    window.MouseUp(emptyPoint, MouseButton.Right, RawInputModifiers.RightMouseButton);
                    HeadlessSession.Pump(window);
                    menu = Assert.IsType<ContextMenu>(list.ContextMenu);
                    var entries = menu.Items.OfType<MenuItem>().ToDictionary(item => (string)item.Header!);
                    Assert.True(entries["Add"].Command!.CanExecute(null));
                    Assert.False(entries["Remove"].Command!.CanExecute(null));
                    Assert.False(entries["Duplicate"].Command!.CanExecute(null));
                    Assert.Single(editor.Table.SelectedRows);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task ParticleSetDualListsExposeDistinctContextActionSets() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ProjectFixtures.LoadCeriaAsync();
                using var editor = new Mocassin.App.ViewModels.Editors.Sets.ParticleSetsEditorViewModel(
                    entry.Session,
                    new ShellRegionsViewModel());
                var set = entry.Project.Model.ParticleSets.First();
                Assert.True(editor.RequestSelection(set.Id.Value));
                var detail = Assert.IsType<ParticleSetDetailViewModel>(editor.Detail);
                var view = new ParticleSetDetailView { DataContext = detail };
                var window = new Window { Width = 900, Height = 600, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var source = view.GetVisualDescendants().OfType<ListBox>()
                        .Single(list => list.Name == "ProjectParticles");
                    var members = view.GetVisualDescendants().OfType<ListBox>()
                        .Single(list => list.Name == "Members");
                    Assert.True(detail.CanEditForm);
                    var sourceItem = source.GetVisualDescendants().OfType<ListBoxItem>().First();
                    RightClick(window, sourceItem);
                    var sourceMenu = Assert.IsType<ContextMenu>(source.ContextMenu);
                    Assert.Equal(["Add to set"], sourceMenu.Items.OfType<MenuItem>().Select(item => item.Header));

                    var memberItem = members.GetVisualDescendants().OfType<ListBoxItem>().First();
                    RightClick(window, memberItem);
                    var memberMenu = Assert.IsType<ContextMenu>(members.ContextMenu);
                    Assert.Equal(
                        ["Remove", "Move up", "Move down"],
                        memberMenu.Items.OfType<MenuItem>().Select(item => item.Header));
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task ReadOnlyClusterOffsetsMenuDisablesEveryAction() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ProjectFixtures.LoadCeriaAsync();
                var readOnly = ProjectSession.CreateStandalone(entry.Project, entry.Path, isReadOnly: true);
                var readOnlyEntry = new ProjectWorkspaceEntry(readOnly);
                using var clusters = CreateClusterEditor(readOnlyEntry);
                var cluster = readOnly.Project.Model.Clusters.Single();
                Assert.True(clusters.RequestSelection(cluster.Id.Value));
                var detail = Assert.IsType<ClusterDetailViewModel>(clusters.Detail);
                var view = new ClusterDetailView { DataContext = detail };
                var window = new Window { Width = 900, Height = 700, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var list = view.GetVisualDescendants().OfType<ListBox>()
                        .Single(control => control.Name == "offsetRows");
                    var item = list.GetVisualDescendants().OfType<ListBoxItem>().First();
                    RightClick(window, item);
                    var menu = Assert.IsType<ContextMenu>(list.ContextMenu);
                    Assert.Equal(
                        ["Add", "Remove", "Duplicate", "Move up", "Move down"],
                        menu.Items.OfType<MenuItem>().Select(itemMenu => itemMenu.Header));
                    Assert.All(
                        menu.Items.OfType<MenuItem>(),
                        itemMenu => Assert.False(itemMenu.Command!.CanExecute(null)));
                }
                finally
                {
                    window.Close();
                }
            });

    private static void AssertActions(IReadOnlyList<EditableListAction> actions, string[] labels)
    {
        Assert.Equal(labels, actions.Select(action => action.Label));
        Assert.All(actions, action =>
        {
            Assert.False(string.IsNullOrWhiteSpace(action.Id));
            Assert.False(string.IsNullOrWhiteSpace(action.HelpText));
            Assert.NotNull(action.Command);
        });
        Assert.Equal(actions.Count, actions.Select(action => action.Id).Distinct(StringComparer.Ordinal).Count());
    }

    private static void RightClick(Window window, Control target)
    {
        var point = target.TranslatePoint(
            new Point(target.Bounds.Width / 2d, target.Bounds.Height / 2d),
            window)
            ?? throw new InvalidOperationException("Target is not attached.");
        window.MouseDown(point, MouseButton.Right, RawInputModifiers.RightMouseButton);
        window.MouseUp(point, MouseButton.Right, RawInputModifiers.RightMouseButton);
        HeadlessSession.Pump(window);
    }

    private static EnergyClustersEditorViewModel CreateClusterEditor(ProjectWorkspaceEntry entry) =>
        new(
            entry.Session,
            new ShellRegionsViewModel(),
            new EnergyPreviewService(),
            new EnergyGeometryPreviewService(),
            new EnergyGeometryValidator(),
            TimeProvider.System,
            new InlineUiDispatcher(),
            new EnergyCompilePreviewSource(new EnergyCompilePreviewService()),
            new EnergyPreviewController(),
            new ProjectDocumentHasher());
}
