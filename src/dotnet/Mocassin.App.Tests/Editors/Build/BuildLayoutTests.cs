// SPDX-License-Identifier: MIT

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Build;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Editors.Build;
using Mocassin.App.Views.Shell;
using Mocassin.Core.Diagnostics;

namespace Mocassin.App.Tests.Editors.Build;

[Trait("Tier", "PR-fast")]
public sealed class BuildLayoutTests
{
    [Fact]
    public Task BuildWorkspaceViewModelResolvesThroughViewLocatorToBuildWorkspaceView() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var temp = new TempWorkspace();
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = temp.Path });
                var window = host.Services.GetRequiredService<ShellWindow>();
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var shell = Assert.IsType<ShellViewModel>(window.DataContext);
                    var entry = await ProjectFixtures.LoadCeriaAsync();
                    shell.Workspace.Add(entry);
                    HeadlessSession.Pump(window);
                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.BuildTemplate, entry.Id),
                        NavigationIntent.Activate));
                    HeadlessSession.Pump(window);

                    var document = Assert.IsType<BuildWorkspaceDocumentViewModel>(shell.Documents.ActiveDocument);
                    var locator = new ViewLocator();
                    var view = Assert.IsType<BuildWorkspaceDocumentView>(locator.Build(document));
                    Assert.NotNull(view);

                    var shellView = window.GetVisualDescendants().OfType<BuildWorkspaceDocumentView>().Single();
                    Assert.DoesNotContain(
                        shellView.GetVisualDescendants().OfType<TextBlock>(),
                        block => (block.Text ?? string.Empty).Contains("View not found", StringComparison.Ordinal));
                    Assert.NotNull(shellView.TemplateSectionView);
                    Assert.NotNull(shellView.BuildSectionView);
                    Assert.NotNull(shellView.DeployHistorySectionView);
                    Assert.NotNull(shellView.RecoveryBannerView);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task SwitchingBuildSectionsRendersRealPanelAndDeployContentWithNoViewNotFound() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var temp = new TempWorkspace();
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = temp.Path });
                var window = host.Services.GetRequiredService<ShellWindow>();
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var shell = Assert.IsType<ShellViewModel>(window.DataContext);
                    var entry = await ProjectFixtures.LoadCeriaAsync();
                    shell.Workspace.Add(entry);
                    HeadlessSession.Pump(window);
                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.BuildTemplate, entry.Id),
                        NavigationIntent.Activate));
                    HeadlessSession.Pump(window);
                    var document = Assert.IsType<BuildWorkspaceDocumentViewModel>(shell.Documents.ActiveDocument);
                    var view = window.GetVisualDescendants().OfType<BuildWorkspaceDocumentView>().Single();

                    document.Build.SelectSection(BuildWorkspaceSection.Build);
                    HeadlessSession.Pump(window);
                    Assert.True(view.BuildSectionView.IsEffectivelyVisible);
                    Assert.False(view.TemplateSectionView.IsEffectivelyVisible);
                    Assert.Contains(
                        view.BuildSectionView.GetVisualDescendants().OfType<Button>(),
                        button => AutomationProperties.GetName(button) == "Build package");

                    document.Build.SelectSection(BuildWorkspaceSection.DeployAndHistory);
                    HeadlessSession.Pump(window);
                    Assert.True(view.DeployHistorySectionView.IsEffectivelyVisible);
                    Assert.Contains(
                        view.DeployHistorySectionView.GetVisualDescendants().OfType<Button>(),
                        button => AutomationProperties.GetName(button) == "Deploy package locally");
                    Assert.Contains(
                        view.DeployHistorySectionView.GetVisualDescendants().OfType<Button>(),
                        button => AutomationProperties.GetName(button) == "Generate the HPC helper next to the package");
                    Assert.DoesNotContain(
                        window.GetVisualDescendants().OfType<TextBlock>(),
                        block => (block.Text ?? string.Empty).Contains("View not found", StringComparison.Ordinal));
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task BuildWorkspaceDocumentDirectlyComposesSectionViewsWithoutViewLocatorLookup() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var harness = await BuildTestSupport.CreateAsync("tests/contracts/project-parameterization-warning.mocprj");
                var editor = harness.Editor;
                Assert.True(editor.RequestSelection(editor.Session.Project.BuildTemplates[0].Id.Value));
                var detail = Assert.IsType<BuildTemplateDetailViewModel>(editor.Detail);
                var document = new BuildWorkspaceDocumentViewModel(ModelEditorDomains.BuildWorkspaceEditor, editor);
                var view = new BuildWorkspaceDocumentView { DataContext = document };
                var window = new Window { Width = 1280, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    Assert.Same(detail, view.TemplateSectionView.DataContext);
                    Assert.Same(editor, view.BuildSectionView.DataContext);
                    Assert.Same(editor, view.DeployHistorySectionView.DataContext);
                    Assert.Same(editor, view.RecoveryBannerView.DataContext);
                    var jobTable = Assert.Single(view.BuildSectionView.GetLogicalDescendants().OfType<BuildJobTableView>());
                    Assert.Same(editor.JobTable, jobTable.DataContext);
                }
                finally
                {
                    window.Close();
                }
            });
}
