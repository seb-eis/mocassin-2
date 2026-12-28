// SPDX-License-Identifier: MIT

using Avalonia.Controls;
using Microsoft.Extensions.DependencyInjection;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Commands;
using Mocassin.App.ViewModels.Documents;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Build;
using Mocassin.App.ViewModels.Editors.JobTemplates;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Packages.Projects;

namespace Mocassin.App.Tests.Editors.Build;

[Trait("Tier", "PR-fast")]
public sealed class BuildProblemsNotificationShortcutTests
{
    [Fact]
    public Task F5ShiftF5ControlShiftBRegisteredAndReloadUsesControlRWithUniqueGestures() =>
        HeadlessSession.DispatchAsync(
            () =>
            {
                using var workspace = new TempWorkspace();
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
                var shell = host.Services.GetRequiredService<ShellViewModel>();
                var run = shell.Commands.Find("build.run");
                var cancel = shell.Commands.Find("build.cancel");
                var pick = shell.Commands.Find("build.pickTemplate");
                var reload = shell.Commands.Find("project.reload");
                Assert.NotNull(run);
                Assert.NotNull(cancel);
                Assert.NotNull(pick);
                Assert.NotNull(reload);
                Assert.Equal(new KeyGestureDescriptor("F5"), run!.Gesture);
                Assert.Equal(new KeyGestureDescriptor("F5", GestureModifier.Shift), cancel!.Gesture);
                Assert.Equal(new KeyGestureDescriptor("B", GestureModifier.Primary | GestureModifier.Shift), pick!.Gesture);
                Assert.Equal(new KeyGestureDescriptor("R", GestureModifier.Primary), reload!.Gesture);
                Assert.Equal("Build: Build Package", run.PaletteLabel);
                Assert.Equal("Build: Cancel Build", cancel.PaletteLabel);
                Assert.Equal("Build: Pick Build Template", pick.PaletteLabel);
                var gestures = shell.Commands.Commands
                    .Where(static command => command.Gesture is not null)
                    .Select(static command => command.Gesture!.Value)
                    .ToArray();
                Assert.Equal(gestures.Length, gestures.Distinct().Count());
                return Task.CompletedTask;
            });

    [Fact]
    public Task F5BuildsActiveProjectOrOpensBuildWithSelectionMessage() =>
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
                    var projectPath = workspace.Combine("project.mocprj");
                    File.Copy(RepositoryPaths.Combine("samples", "jobs", "ceria-temperature-sweep.mocprj"), projectPath);
                    await shell.OpenProjectPathAsync(projectPath);
                    HeadlessSession.Pump(window);
                    var command = shell.Commands.Find("build.run")!;
                    Assert.True(command.CanExecute);
                    await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)command.Command).ExecuteAsync(null);
                    HeadlessSession.Pump(window);
                    var document = Assert.IsType<BuildWorkspaceDocumentViewModel>(shell.Documents.ActiveDocument);
                    Assert.Equal(BuildWorkspaceSection.Build, document.Build.SelectedSection);
                    Assert.Equal("Succeeded", document.Build.Result.OutcomeText);
                    Assert.True(File.Exists(workspace.Combine("project.msl")));
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task BuildTemplateShortcutNoOpWhenNoActiveProject() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var workspace = new TempWorkspace();
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
                var shell = host.Services.GetRequiredService<ShellViewModel>();
                var shortcut = host.Services.GetRequiredService<IBuildTemplateShortcut>();
                var templateId = Mocassin.Core.Ids.JobTemplateId.New();
                Assert.False(await shortcut.RequestAsync(templateId));
                Assert.DoesNotContain(shell.Documents.Documents, document => document.Key.Kind == DocumentKinds.BuildWorkspace);
                Assert.True(shortcut.IsAvailable);
            });

    [Fact]
    public Task BuildTemplateShortcutSelectsExistingReferencingTemplateOrDefaultMatchingOrFirstInIdOrder() =>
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
                    var projectPath = workspace.Combine("jobs.mocprj");
                    File.Copy(RepositoryPaths.Combine("tests", "contracts", "project-parameterization-warning.mocprj"), projectPath);
                    await shell.OpenProjectPathAsync(projectPath);
                    HeadlessSession.Pump(window);
                    var entry = shell.Workspace.ActiveProject!;
                    var jobTemplateId = entry.Project.JobTemplates[0].Id;
                    var buildTemplate = entry.Project.BuildTemplates[0];
                    var shortcut = host.Services.GetRequiredService<IBuildTemplateShortcut>();
                    Assert.True(shortcut.IsAvailable);

                    Assert.True(await shortcut.RequestAsync(jobTemplateId));

                    var document = Assert.IsType<BuildWorkspaceDocumentViewModel>(shell.Documents.ActiveDocument);
                    Assert.Equal(BuildWorkspaceSection.Build, document.Build.SelectedSection);
                    Assert.Equal(buildTemplate.Id.Value, document.Build.SelectedTemplateId);
                    Assert.Equal(Mocassin.Core.Project.ProjectHasher.ComputeDocument(entry.Project),
                        Mocassin.Core.Project.ProjectHasher.ComputeDocument(shell.Workspace.ActiveProject!.Project));
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task BuildTemplateShortcutOpensBuildWorkspacePrefillsNewTemplateForJobTemplateWithoutMutation() =>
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
                    var projectPath = workspace.Combine("jobs.mocprj");
                    File.Copy(RepositoryPaths.Combine("samples", "jobs", "ceria-temperature-sweep.mocprj"), projectPath);
                    await shell.OpenProjectPathAsync(projectPath);
                    HeadlessSession.Pump(window);
                    var entry = shell.Workspace.ActiveProject!;
                    var jobTemplateId = entry.Project.JobTemplates[0].Id;
                    var hash = Mocassin.Core.Project.ProjectHasher.ComputeDocument(entry.Project);
                    var shortcut = host.Services.GetRequiredService<IBuildTemplateShortcut>();

                    Assert.True(await shortcut.RequestAsync(jobTemplateId));

                    var document = Assert.IsType<BuildWorkspaceDocumentViewModel>(shell.Documents.ActiveDocument);
                    Assert.Equal(BuildWorkspaceSection.BuildTemplate, document.Build.SelectedSection);
                    Assert.True(document.Build.IsNewTemplateForm);
                    var detail = Assert.IsType<BuildTemplateDetailViewModel>(document.Build.Detail);
                    Assert.Equal(jobTemplateId.Value, detail.SelectedJobTemplateId);
                    Assert.Null(detail.SelectedParameterizationId);
                    Assert.Equal(hash, Mocassin.Core.Project.ProjectHasher.ComputeDocument(shell.Workspace.ActiveProject!.Project));
                    Assert.Empty(shell.Workspace.ActiveProject!.Project.BuildTemplates);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public async Task BuildDiagnosticsAppearInProblemsWithBuildSourceAndNavigateToOwningEditors()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var editor = harness.Editor;
        editor.OutputPath = harness.Temp.Combine("out.msl");
        await editor.BuildAsync();
        var diagnostics = harness.Diagnostics.GetDiagnostics(editor.Session.Id);
        Assert.NotEmpty(diagnostics);
        Assert.All(editor.Result.DiagnosticRows, row =>
            Assert.False(string.IsNullOrWhiteSpace(row.Diagnostic.Code)));

        var session = editor.Session;
        var documents = new DocumentCollectionViewModel();
        var workspace = new WorkspaceViewModel();
        var entry = new ProjectWorkspaceEntry(session);
        workspace.Add(entry);
        var navigation = new NavigationService(
            documents,
            workspace,
            new Mocassin.App.ViewModels.Consoles.ConsoleService(new InlineUiDispatcher(), harness.Clock),
            []);
        var channel = new Mocassin.App.ViewModels.Diagnostics.ProblemsChannelViewModel(
            workspace,
            navigation,
            harness.Launcher,
            harness.Diagnostics);
        Assert.Contains("build", channel.SourceOptions);
        channel.SourceFilter = "build";
        Assert.NotEmpty(channel.Items);
        Assert.All(channel.Items, item => Assert.Equal("Build", item.SourceText));
    }

    [Fact]
    public async Task LatestPreflightReplacesBuildDiagnosticsAndProjectSwitchKeepsOtherStoredSets()
    {
        var diagnostics = new Mocassin.App.ViewModels.Diagnostics.BuildDiagnosticsService();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        diagnostics.SetDiagnostics(first, [new Diagnostic("PRM001", DiagnosticSeverity.Error, "first")]);
        diagnostics.SetDiagnostics(second, [new Diagnostic("JOB001", DiagnosticSeverity.Warning, "second")]);
        Assert.Equal("PRM001", diagnostics.GetDiagnostics(first)[0].Code);
        Assert.Equal("JOB001", diagnostics.GetDiagnostics(second)[0].Code);
        diagnostics.SetDiagnostics(first, [new Diagnostic("PRM002", DiagnosticSeverity.Warning, "replaced")]);
        Assert.Equal("PRM002", Assert.Single(diagnostics.GetDiagnostics(first)).Code);
        Assert.Equal("JOB001", Assert.Single(diagnostics.GetDiagnostics(second)).Code);
        diagnostics.Clear(first);
        Assert.Empty(diagnostics.GetDiagnostics(first));
        Assert.Equal("JOB001", Assert.Single(diagnostics.GetDiagnostics(second)).Code);
        await Task.CompletedTask;
    }
}
