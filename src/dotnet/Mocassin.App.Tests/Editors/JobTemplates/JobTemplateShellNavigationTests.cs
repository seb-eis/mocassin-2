// SPDX-License-Identifier: MIT

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Documents;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.JobTemplates;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Documents;
using Mocassin.App.Views.Shell;
using Mocassin.Core.Diagnostics;

namespace Mocassin.App.Tests.Editors.JobTemplates;

[Trait("Tier", "PR-fast")]
public sealed class JobTemplateShellNavigationTests
{

    [Fact]
    public Task ViewLocatorAndShellRenderResolveTheRealJobTemplateDocumentView() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var workspace = new TempWorkspace();
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
                var window = host.Services.GetRequiredService<ShellWindow>();
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var shell = Assert.IsType<ShellViewModel>(window.DataContext);
                    var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
                    shell.Workspace.Add(entry);
                    HeadlessSession.Pump(window);
                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.JobTemplate, Guid.Empty, "templateList"),
                        NavigationIntent.Activate));
                    HeadlessSession.Pump(window);
                    var document = Assert.IsType<JobTemplateEditorDocumentViewModel>(shell.Documents.ActiveDocument);
                    var located = new ViewLocator().Build(document);
                    Assert.IsType<JobTemplateEditorDocumentView>(located);
                    Assert.Contains(
                        window.GetVisualDescendants(),
                        visual => visual is JobTemplateEditorDocumentView);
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
    public Task ShellCommandExplorerAndProjectJobTemplatesRouteOpenTheEditor() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var workspace = new TempWorkspace();
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
                var window = host.Services.GetRequiredService<ShellWindow>();
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var shell = Assert.IsType<ShellViewModel>(window.DataContext);
                    var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
                    shell.Workspace.Add(entry);
                    HeadlessSession.Pump(window);
                    Assert.NotNull(shell.Commands.Find("model.open.jobTemplate"));
                    var tree = window.GetVisualDescendants().OfType<TreeView>()
                        .Single(control => AutomationProperties.GetName(control) == "Project explorer");
                    Assert.Contains(
                        tree.GetVisualDescendants().OfType<TreeViewItem>(),
                        item => item.DataContext is Mocassin.App.ViewModels.Navigation.ExplorerNode node && node.Label == "Job templates");

                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.JobTemplate, Guid.Empty, "templateList"),
                        NavigationIntent.FocusProperty));
                    var document = Assert.IsType<JobTemplateEditorDocumentViewModel>(shell.Documents.ActiveDocument);
                    Assert.IsType<JobTemplateEditorViewModel>(document.Editor);

                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath("project", entry.Id, "jobTemplates"),
                        NavigationIntent.FocusProperty));
                    Assert.IsType<JobTemplateEditorDocumentViewModel>(shell.Documents.ActiveDocument);
                }
                finally
                {
                    window.Close();
                }
            });
}
