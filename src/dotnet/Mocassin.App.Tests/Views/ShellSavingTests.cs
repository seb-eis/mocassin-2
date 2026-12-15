// SPDX-License-Identifier: MIT

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Documents;
using Mocassin.App.ViewModels.Documents.Project;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Shell;
using Mocassin.Core.Diagnostics;

namespace Mocassin.App.Tests.Views;

/// <summary>
/// Verifies save navigation/focus behavior and dirty-marker synchronization across open project tabs.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ShellSavingTests
{
    [Fact]
    public Task SavingKeepsTheActiveDocumentAndFocus() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var workspace = new TempWorkspace();
                var target = workspace.Combine("saving.mocprj");
                File.Copy(RepositoryPaths.Combine("samples", "ceria", "ceria.mocprj"), target);
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
                var window = host.Services.GetRequiredService<ShellWindow>();
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var shell = Assert.IsType<ShellViewModel>(window.DataContext);
                    await shell.OpenProjectPathAsync(target);
                    var session = host.Services.GetRequiredService<Mocassin.App.ViewModels.Projects.IProjectSessionService>()
                        .ActiveSession!;
                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.Particle, session.Id),
                        NavigationIntent.Activate));
                    HeadlessSession.Pump(window);
                    var active = Assert.IsType<ModelEditorDocumentViewModel>(shell.Documents.ActiveDocument);
                    session.EditCoordinator.Apply(
                        "Rename before save",
                        project => project with { Metadata = project.Metadata with { Name = "Renamed" } });
                    HeadlessSession.Pump(window);
                    var search = window.GetVisualDescendants().OfType<TextBox>()
                        .Single(box => AutomationProperties.GetName(box) == "Model table search");
                    search.Focus();
                    var save = Assert.IsAssignableFrom<IAsyncRelayCommand>(
                        shell.Commands.Find("project.save")!.Command);

                    await save.ExecuteAsync(null);
                    HeadlessSession.Pump(window);

                    Assert.Same(active, shell.Documents.ActiveDocument);
                    Assert.Same(search, window.FocusManager?.GetFocusedElement());
                    Assert.Equal(DocumentKinds.ModelParticles, shell.Documents.ActiveDocument!.Key.Kind);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task SavingClearsDirtyMarkersOnEveryOpenProjectTab() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var workspace = new TempWorkspace();
                var target = workspace.Combine("markers.mocprj");
                File.Copy(RepositoryPaths.Combine("samples", "ceria", "ceria.mocprj"), target);
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
                var window = host.Services.GetRequiredService<ShellWindow>();
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var shell = Assert.IsType<ShellViewModel>(window.DataContext);
                    await shell.OpenProjectPathAsync(target);
                    var session = host.Services.GetRequiredService<Mocassin.App.ViewModels.Projects.IProjectSessionService>()
                        .ActiveSession!;
                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath("project", session.Id, "overview"),
                        NavigationIntent.Activate));
                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath("project", session.Id, "json"),
                        NavigationIntent.Activate));
                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.Particle, session.Id),
                        NavigationIntent.Activate));
                    HeadlessSession.Pump(window);

                    session.EditCoordinator.Apply(
                        "Rename while three tabs open",
                        project => project with { Metadata = project.Metadata with { Name = "Renamed" } });
                    HeadlessSession.Pump(window);

                    var projectDocuments = shell.Documents.Documents
                        .OfType<ProjectDocumentViewModel>()
                        .ToList();
                    Assert.Equal(3, projectDocuments.Count);
                    Assert.All(projectDocuments, document => Assert.True(document.IsDirty, document.Title));
                    var tabs = window.GetVisualDescendants().OfType<TabControl>()
                        .Single(control => AutomationProperties.GetName(control) == "Document tabs");
                    var stars = tabs.GetVisualDescendants().OfType<TextBlock>()
                        .Where(block => AutomationProperties.GetName(block) == "Unsaved changes")
                        .ToList();
                    Assert.Equal(3, stars.Count(star => star.IsEffectivelyVisible));

                    var saved = await host.Services.GetRequiredService<Mocassin.App.ViewModels.Projects.IProjectSessionService>()
                        .SaveAsync(session);
                    Assert.True(saved.IsSuccess, saved.Message);
                    HeadlessSession.Pump(window);

                    Assert.All(projectDocuments, document => Assert.False(document.IsDirty, document.Title));
                    Assert.DoesNotContain(stars, star => star.IsEffectivelyVisible);

                    session.EditCoordinator.Apply(
                        "Edit again",
                        project => project with { Metadata = project.Metadata with { Name = "Renamed again" } });
                    HeadlessSession.Pump(window);
                    Assert.All(projectDocuments, document => Assert.True(document.IsDirty, document.Title));
                    Assert.True(session.EditCoordinator.Undo());
                    HeadlessSession.Pump(window);
                    Assert.All(projectDocuments, document => Assert.False(document.IsDirty, document.Title));
                }
                finally
                {
                    window.Close();
                }
            });
}
