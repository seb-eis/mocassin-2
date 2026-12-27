// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Mocassin.App.Composition;
using Mocassin.App.Tests.Editors.JobTemplates;
using Mocassin.App.Tests.Editors.Parameterization;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Documents;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Energy;
using Mocassin.App.ViewModels.Editors.JobTemplates;
using Mocassin.App.ViewModels.Editors.Energy.Clusters;
using Mocassin.App.ViewModels.Editors.Transitions.Chains;
using Mocassin.App.ViewModels.Editors.Transitions.Kmc;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Editors.Energy;
using Mocassin.App.Views.Editors.JobTemplates;
using Mocassin.App.Views.Editors.Energy.Clusters;
using Mocassin.App.Views.Editors.Transitions.Chains;
using Mocassin.App.Views.Editors.Transitions.Kmc;
using Mocassin.Packages.Energy;
using Mocassin.Symmetry.Energy;
using Mocassin.Symmetry.Transitions;

namespace Mocassin.App.Tests.Editors.ListActions;

/// <summary>
/// Pins the placement of the nested list action rows: filters above the list, cluster offsets, chain positions, and
/// the KMC reference path directly under their lists, in the shared descriptor order.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class EditorListActionLayoutTests
{
    [Fact]
    public Task FilterActionRowSitsHorizontallyAboveTheHeaderAndList() =>
        HeadlessSession.DispatchAsync(
            () =>
            {
                var filters = new EnergyFilterTableViewModel(true);
                var view = new EnergyFilterTableView { DataContext = filters };
                var window = new Window { Width = 900, Height = 600, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var buttons = new[]
                    {
                        FindButton(view, "Add interaction filter"),
                        FindButton(view, "Remove selected interaction filter"),
                        FindButton(view, "Duplicate selected interaction filter"),
                    };
                    Assert.Equal(
                        ["Add", "Remove", "Duplicate"],
                        buttons.Select(static button => button.Content?.ToString()));
                    AssertSameRow(buttons, view);
                    var header = view.GetVisualDescendants().OfType<TextBlock>()
                        .Single(text => text.Text == "Start");
                    var headerTop = Translate(header, new Point(0, 0), view).Y;
                    var rowBottom = Translate(
                        buttons[0],
                        new Point(0, buttons[0].Bounds.Height),
                        view).Y;
                    Assert.True(rowBottom <= headerTop + 1d);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task ClusterOffsetActionRowSitsDirectlyUnderTheList() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ProjectFixtures.LoadCeriaAsync();
                using var editor = CreateClusterEditor(entry);
                var cluster = entry.Project.Model.Clusters.Single();
                Assert.True(editor.RequestSelection(cluster.Id.Value));
                var detail = Assert.IsType<ClusterDetailViewModel>(editor.Detail);
                var view = new ClusterDetailView { DataContext = detail };
                var window = new Window { Width = 1000, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var list = view.GetVisualDescendants().OfType<ListBox>()
                        .Single(control => control.Name == "offsetRows");
                    var buttons = new[]
                    {
                        FindButton(view, "Add cluster offset"),
                        FindButton(view, "Remove cluster offset"),
                        FindButton(view, "Duplicate cluster offset"),
                        FindButton(view, "Move cluster offset up"),
                        FindButton(view, "Move cluster offset down"),
                    };
                    Assert.Equal(
                        ["Add", "Remove", "Duplicate", "Move up", "Move down"],
                        buttons.Select(static button => button.Content?.ToString()));
                    AssertDirectlyUnder(list, buttons, view);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task ChainPositionActionRowSitsDirectlyUnderTheListAndTheSearchBoxIsGone() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
                var chain = entry.Project.Chains.Single();
                var detail = new TransitionChainDetailViewModel(
                    chain,
                    entry.Project,
                    new TransitionPreviewService());
                var view = new TransitionChainDetailView { DataContext = detail };
                var window = new Window { Width = 1000, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var list = view.GetVisualDescendants().OfType<ListBox>()
                        .Single(control => AutomationProperties.GetName(control) == "Chain positions");
                    var buttons = new[]
                    {
                        FindButton(view, "Add chain position"),
                        FindButton(view, "Remove chain position"),
                        FindButton(view, "Move chain position up"),
                        FindButton(view, "Move chain position down"),
                    };
                    Assert.Equal(
                        ["Add", "Remove", "Move up", "Move down"],
                        buttons.Select(static button => button.Content?.ToString()));
                    AssertDirectlyUnder(list, buttons, view);
                    Assert.DoesNotContain(
                        view.GetVisualDescendants().OfType<TextBox>(),
                        box => AutomationProperties.GetName(box) == "Search chain position groups");
                    Assert.Contains(
                        view.GetVisualDescendants().OfType<ComboBox>(),
                        combo => AutomationProperties.GetName(combo) == "Chain position group");
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task KmcPathActionRowSitsDirectlyUnderTheList() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
                var transition = entry.Project.KineticTransitions.Single();
                using var detail = new KineticTransitionDetailViewModel(
                    transition,
                    entry.Project,
                    new TransitionPreviewService(),
                    new TransitionPathValidator());
                var view = new KineticTransitionDetailView { DataContext = detail };
                var window = new Window { Width = 1000, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var list = view.GetVisualDescendants().OfType<ListBox>()
                        .Single(control => AutomationProperties.GetName(control) == "Reference path points");
                    var buttons = new[]
                    {
                        FindButton(view, "Add path point"),
                        FindButton(view, "Insert path point"),
                        FindButton(view, "Remove path point"),
                        FindButton(view, "Derive path length from chain"),
                        FindButton(view, "Refresh path preview"),
                    };
                    Assert.Equal(
                        ["Add", "Insert", "Remove", "Derive", "Refresh"],
                        buttons.Select(static button => button.Content?.ToString()));
                    AssertDirectlyUnder(list, buttons, view);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task WorkspaceTemplateActionRowSitsDirectlyUnderTheSelectionCardWithTheSharedGap() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ProjectFixtures.LoadCeriaAsync();
                using var workspace = ParameterizationTestSupport.Create(entry);
                var document = new Mocassin.App.ViewModels.Editors.ModelEditorDocumentViewModel(
                    Mocassin.App.ViewModels.Editors.ModelEditorDomains.ParameterizationWorkspaceEditor,
                    workspace);
                var view = new Mocassin.App.Views.Editors.ModelEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1100, Height = 800, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    Assert.Equal(
                        ["Add", "Remove", "Duplicate"],
                        view.ActionButtons.Select(static button => button.Content?.ToString()));
                    var tableBottom = Translate(
                        view.Table,
                        new Point(0, view.Table.Bounds.Height),
                        view).Y;
                    var rowTop = Translate(view.ActionRow, new Point(0, 0), view).Y;
                    Assert.InRange(rowTop - tableBottom, 2d, 8d);
                }
                finally
                {
                    window.Close();
                }
            });


    [Fact]
    public Task JobTemplateTreeActionRowSitsDirectlyUnderTheTreeListWithTheSharedGap() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
                using var editor = JobTemplateTestSupport.Editor(entry);
                editor.SelectNode(JobTemplateNodeRef.Template(entry.Project.JobTemplates[0].Id));
                var document = new JobTemplateEditorDocumentViewModel(ModelEditorDomains.JobTemplatesEditor, editor);
                var view = new JobTemplateEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1100, Height = 800, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var list = view.GetVisualDescendants().OfType<ListBox>()
                        .Single(control => AutomationProperties.GetName(control) == "Job template tree");
                    var buttons = view.TreeActionRow.Children.OfType<Button>().ToArray();
                    Assert.Equal(
                        ["Add", "Remove", "Duplicate", "Move up", "Move down"],
                        buttons.Select(static button => button.Content?.ToString()));
                    AssertDirectlyUnder(list, buttons, view);
                }
                finally
                {
                    window.Close();
                }
            });

    private static Button FindButton(Avalonia.Visual root, string automationName) =>
        root.GetVisualDescendants().OfType<Button>()
            .Single(button => AutomationProperties.GetName(button) == automationName);

    private static void AssertDirectlyUnder(ListBox list, Button[] buttons, Avalonia.Visual relativeTo)
    {
        var listBottom = Translate(
            list,
            new Point(0, list.Bounds.Height),
            relativeTo).Y;
        foreach (var button in buttons)
        {
            var top = Translate(button, new Point(0, 0), relativeTo).Y;
            Assert.InRange(top - listBottom, 3.5d, 10.5d);
        }

        AssertSameRow(buttons, relativeTo);
    }

    private static void AssertSameRow(Button[] buttons, Avalonia.Visual relativeTo)
    {
        var first = buttons[0];
        var firstTop = Translate(first, new Point(0, 0), relativeTo).Y;
        var previousRight = double.NegativeInfinity;
        foreach (var button in buttons)
        {
            var top = Translate(button, new Point(0, 0), relativeTo).Y;
            Assert.InRange(Math.Abs(top - firstTop), 0d, 2d);
            var left = Translate(button, new Point(0, 0), relativeTo).X;
            Assert.True(left > previousRight, $"{button.Content} is not ordered left-to-right.");
            previousRight = left + button.Bounds.Width;
        }
    }

    private static Point Translate(Avalonia.Visual visual, Point point, Avalonia.Visual relativeTo) =>
        visual.TranslatePoint(point, relativeTo)
        ?? throw new InvalidOperationException("The control is not attached.");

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
