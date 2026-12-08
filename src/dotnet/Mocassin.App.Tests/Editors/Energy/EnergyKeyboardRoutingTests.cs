// SPDX-License-Identifier: MIT

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Energy;
using Mocassin.App.ViewModels.Editors.Energy.Clusters;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Editors;
using Mocassin.App.Views.Editors.Energy;
using Mocassin.Packages.Energy;
using Mocassin.Symmetry.Energy;

namespace Mocassin.App.Tests.Editors.Energy;

/// <summary>
/// Pins the nested filter-list gesture routing: Delete/Ctrl+N/Ctrl+D act on the filter row, not the parent
/// environment or cluster.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class EnergyKeyboardRoutingTests
{
    [Fact]
    public async Task StableFilterListOwnsDeleteAddAndDuplicate()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        await HeadlessSession.DispatchAsync(
            () =>
            {
                using var editor = new EnergyStableEditorViewModel(
                    entry.Session,
                    new ShellRegionsViewModel(),
                    new EnergyPreviewService(),
                    new EnergyGeometryPreviewService(),
                    new EnergyGeometryValidator());
                var document = new EnergyStableEditorDocumentViewModel(
                    ModelEditorDomains.StableEnvironmentEditor,
                    editor);
                var view = new EnergyStableEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1000, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    editor.Stable.Filters.AddCommand.Execute(null);
                    editor.Stable.Filters.AddCommand.Execute(null);
                    HeadlessSession.Pump(window);
                    var list = FindFilterList(window);
                    HeadlessSession.Pump(window);
                    Assert.True(editor.Stable.Filters.CanMutate, "filter table is not mutable");
                    Assert.NotNull(editor.Stable.Filters.SelectedRow);
                    Assert.True(editor.Stable.Filters.RemoveCommand.CanExecute(null));

                    RaiseKey(list, Key.Delete, KeyModifiers.None);
                    HeadlessSession.Pump(window);
                    Assert.Single(editor.Stable.Filters.Rows);

                    RaiseKey(list, Key.N, KeyModifiers.Control);
                    HeadlessSession.Pump(window);
                    Assert.Equal(2, editor.Stable.Filters.Rows.Count);

                    RaiseKey(list, Key.D, KeyModifiers.Control);
                    HeadlessSession.Pump(window);
                    Assert.Equal(3, editor.Stable.Filters.Rows.Count);
                }
                finally
                {
                    window.Close();
                }
            });
    }

    [Fact]
    public async Task UnstableSharedViewYieldsFilterDeleteToTheNestedList()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        await HeadlessSession.DispatchAsync(
            () =>
            {
                using var editor = new EnergyUnstableEditorViewModel(
                    entry.Session,
                    new ShellRegionsViewModel(),
                    new EnergyPreviewService(),
                    new EnergyGeometryPreviewService(),
                    new EnergyGeometryValidator());
                var site = entry.Project.Structure.Sites.Single(
                    candidate => candidate.Stability == Core.Model.Structure.SiteStability.Unstable);
                Assert.True(editor.RequestSelection(site.Id.Value));
                var detail = Assert.IsType<UnstableEnvironmentDetailViewModel>(editor.Detail);
                detail.Filters.AddCommand.Execute(null);
                var document = new ModelEditorDocumentViewModel(
                    ModelEditorDomains.UnstableEnvironmentsEditor,
                    editor);
                var view = new ModelEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1000, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var list = FindFilterList(window);
                    HeadlessSession.Pump(window);
                    Assert.True(detail.Filters.CanMutate, "filter table is not mutable");
                    Assert.NotNull(detail.Filters.SelectedRow);
                    Assert.True(detail.Filters.RemoveCommand.CanExecute(null));

                    RaiseKey(list, Key.Delete, KeyModifiers.None);
                    HeadlessSession.Pump(window);

                    Assert.Empty(detail.Filters.Rows);
                    Assert.Single(entry.Session.Project.Model.UnstableEnvironments);
                }
                finally
                {
                    window.Close();
                }
            });
    }


    [Fact]
    public async Task ClusterOffsetListOwnsDeleteAddAndDuplicate()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        await HeadlessSession.DispatchAsync(
            () =>
            {
                using var editor = new EnergyClustersEditorViewModel(
                    entry.Session,
                    new ShellRegionsViewModel(),
                    new EnergyPreviewService(),
                    new EnergyGeometryPreviewService(),
                    new EnergyGeometryValidator(),
                    TimeProvider.System,
                    new RecordingUiDispatcher(),
                    new EnergyCompilePreviewSource(new EnergyCompilePreviewService()),
                    new EnergyPreviewController(),
            new ProjectDocumentHasher());
                var cluster = entry.Project.Model.Clusters.Single();
                Assert.True(editor.RequestSelection(cluster.Id.Value));
                var detail = Assert.IsType<ClusterDetailViewModel>(editor.Detail);
                var document = new ModelEditorDocumentViewModel(
                    ModelEditorDomains.ClustersEditor,
                    editor);
                var view = new ModelEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1000, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var list = window.GetVisualDescendants()
                        .OfType<ListBox>()
                        .Single(candidate => candidate.Name == "offsetRows");
                    Assert.Equal(2, detail.OffsetRows.Count);
                    RaiseKey(list, Key.Delete, KeyModifiers.None);
                    HeadlessSession.Pump(window);
                    Assert.Single(detail.OffsetRows);
                    RaiseKey(list, Key.N, KeyModifiers.Control);
                    HeadlessSession.Pump(window);
                    Assert.Equal(2, detail.OffsetRows.Count);
                    RaiseKey(list, Key.D, KeyModifiers.Control);
                    HeadlessSession.Pump(window);
                    Assert.Equal(3, detail.OffsetRows.Count);
                }
                finally
                {
                    window.Close();
                }
            });
    }

    private static void RaiseKey(Control target, Key key, KeyModifiers modifiers) =>
        target.RaiseEvent(new KeyEventArgs
        {
            RoutedEvent = InputElement.KeyDownEvent,
            Key = key,
            KeyModifiers = modifiers,
        });

    private static ListBox FindFilterList(TopLevel topLevel) =>
        topLevel.GetVisualDescendants()
            .OfType<ListBox>()
            .Single(list => AutomationProperties.GetName(list) == "Interaction filters");
}
