// SPDX-License-Identifier: MIT

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Documents;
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
                    Assert.DoesNotContain(
                        window.GetVisualDescendants().OfType<TextBlock>(),
                        block => (block.Text ?? string.Empty).Contains("View not found", StringComparison.Ordinal));
                }
                finally
                {
                    window.Close();
                }
            });
}
