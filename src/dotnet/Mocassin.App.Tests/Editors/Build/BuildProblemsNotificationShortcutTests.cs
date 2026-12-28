// SPDX-License-Identifier: MIT

using Microsoft.Extensions.DependencyInjection;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Commands;
using Mocassin.App.ViewModels.Diagnostics;
using Mocassin.App.ViewModels.Dialogs;
using Mocassin.App.ViewModels.Documents;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Build;
using Mocassin.App.ViewModels.Editors.JobTemplates;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Project;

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

    [Fact]
    public async Task ProblemsBuildSourceFollowsActiveProjectSwitchWithoutClearingStoredSets()
    {
        using var first = await BuildTestSupport.CreateAsync("tests/contracts/project-parameterization-warning.mocprj");
        using var second = await BuildTestSupport.CreateAsync(
            "samples/jobs/ceria-temperature-sweep.mocprj",
            project => project with { Metadata = project.Metadata with { ProjectId = Guid.NewGuid() } });
        var firstEntry = new ProjectWorkspaceEntry(first.Editor.Session);
        var secondEntry = new ProjectWorkspaceEntry(second.Editor.Session);
        Assert.NotEqual(firstEntry.Id, secondEntry.Id);
        var workspace = new WorkspaceViewModel();
        workspace.Add(firstEntry);
        workspace.Add(secondEntry);
        workspace.Activate(firstEntry);
        var diagnostics = new BuildDiagnosticsService();
        diagnostics.SetDiagnostics(firstEntry.Id, [new Diagnostic("PRM001", DiagnosticSeverity.Error, "first build error")]);
        diagnostics.SetDiagnostics(secondEntry.Id, [new Diagnostic("JOB001", DiagnosticSeverity.Warning, "second build warning")]);
        var channel = new ProblemsChannelViewModel(
            workspace,
            new RecordingBuildNavigationService(),
            new RecordingShellLauncher(),
            diagnostics);
        channel.SourceFilter = "build";

        Assert.Equal("PRM001", Assert.Single(channel.Items).Code);
        Assert.Equal("Build", channel.Items[0].SourceText);

        workspace.Activate(secondEntry);
        var secondItem = Assert.Single(channel.Items);
        Assert.Equal("JOB001", secondItem.Code);
        Assert.Equal("Build", secondItem.SourceText);
        Assert.Equal("PRM001", Assert.Single(diagnostics.GetDiagnostics(firstEntry.Id)).Code);
        Assert.Equal("JOB001", Assert.Single(diagnostics.GetDiagnostics(secondEntry.Id)).Code);

        workspace.Activate(firstEntry);
        Assert.Equal("PRM001", Assert.Single(channel.Items).Code);

        diagnostics.SetDiagnostics(secondEntry.Id, [new Diagnostic("JOB002", DiagnosticSeverity.Warning, "second replaced")]);
        workspace.Activate(secondEntry);
        Assert.Equal("JOB002", Assert.Single(channel.Items).Code);
        Assert.Equal("PRM001", Assert.Single(diagnostics.GetDiagnostics(firstEntry.Id)).Code);
    }

    [Fact]
    public async Task BuildCompletionShowsPassiveNotificationWithProjectAndPackageName()
    {
        using var success = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        success.Editor.OutputPath = success.Temp.Combine("created.msl");
        await success.Editor.BuildAsync();
        var notification = Assert.Single(success.Notifications.Notifications);
        Assert.Equal(Mocassin.App.ViewModels.Notifications.NotificationSeverity.Information, notification.Severity);
        Assert.Contains(success.Editor.Session.Name, notification.Message, StringComparison.Ordinal);
        Assert.Contains("created.msl", notification.Message, StringComparison.Ordinal);

        using var failed = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        failed.Editor.OutputPath = failed.Temp.Combine("failed.msl");
        failed.Editor.JobRange = "99";
        await failed.Editor.BuildAsync();
        var failedNotification = Assert.Single(failed.Notifications.Notifications);
        Assert.Equal(Mocassin.App.ViewModels.Notifications.NotificationSeverity.Error, failedNotification.Severity);
        Assert.Contains(failed.Editor.Session.Name, failedNotification.Message, StringComparison.Ordinal);
        Assert.Contains("failed.msl", failedNotification.Message, StringComparison.Ordinal);

        using var cancelled = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var blocking = new BlockingBuildSource(cancelled.Source);
        using var wrapped = BuildTestSupport.CreateHarness(cancelled, blocking);
        wrapped.Editor.OutputPath = cancelled.Temp.Combine("cancelled.msl");
        var task = wrapped.Editor.BuildAsync();
        await blocking.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        wrapped.Editor.CancelBuild();
        blocking.Release.SetResult();
        await task.WaitAsync(TimeSpan.FromSeconds(10));
        var cancelledNotification = Assert.Single(cancelled.Notifications.Notifications);
        Assert.Equal(Mocassin.App.ViewModels.Notifications.NotificationSeverity.Warning, cancelledNotification.Severity);
        Assert.Contains("cancelled.msl", cancelledNotification.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ClosingBuildWorkspaceClearsOnlyItsProjectBuildDiagnostics()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        harness.Editor.OutputPath = harness.Temp.Combine("out.msl");
        await harness.Editor.BuildAsync();
        var otherProject = Guid.NewGuid();
        harness.Diagnostics.SetDiagnostics(otherProject, [new Diagnostic("JOB001", DiagnosticSeverity.Error, "other")]);
        Assert.NotEmpty(harness.Diagnostics.GetDiagnostics(harness.Editor.Session.Id));
        harness.Editor.Dispose();
        Assert.Empty(harness.Diagnostics.GetDiagnostics(harness.Editor.Session.Id));
        Assert.Equal("JOB001", Assert.Single(harness.Diagnostics.GetDiagnostics(otherProject)).Code);
    }

    [Fact]
    public void ProblemsBuildSourceFiltersAndNavigates()
    {
        var session = ProjectSession.CreateStandalone(
            ProjectJson.Deserialize(File.ReadAllBytes(RepositoryPaths.Combine("tests", "contracts", "project-parameterization-warning.mocprj"))),
            "/tmp/project.mocprj");
        var template = session.Project.BuildTemplates[0];
        var diagnostics = new BuildDiagnosticsService();
        var path = new ModelPath(ModelEditorDomains.BuildTemplate, template.Id.Value, "name");
        diagnostics.SetDiagnostics(
            session.Id,
            [
                new Diagnostic("PROJ010", DiagnosticSeverity.Error, "missing reference", path),
                new Diagnostic("PROJ020", DiagnosticSeverity.Warning, "empty name"),
            ]);
        var workspace = new WorkspaceViewModel();
        workspace.Add(new ProjectWorkspaceEntry(session));
        var navigation = new RecordingBuildNavigationService();
        var channel = new ProblemsChannelViewModel(workspace, navigation, new RecordingShellLauncher(), diagnostics);
        Assert.Contains("build", channel.SourceOptions);
        channel.SourceFilter = "build";
        Assert.Equal(2, channel.Items.Count);
        Assert.All(channel.Items, static item =>
        {
            Assert.Equal("Build", item.SourceText);
            Assert.Equal("build", item.Source);
        });

        channel.CodeFilter = "PROJ010";
        var item = Assert.Single(channel.Items);
        Assert.Equal("PROJ010", item.Code);
        Assert.False(item.Severity == DiagnosticSeverity.Warning);
        channel.CodeFilter = string.Empty;
        channel.TextFilter = "missing";
        item = Assert.Single(channel.Items);
        Assert.True(item.CanNavigate);
        Assert.True(item.NavigateCommand.CanExecute(null));
        item.NavigateCommand.Execute(null);
        Assert.Equal(path, navigation.LastPath);
        Assert.Equal(NavigationIntent.FocusProperty, navigation.LastIntent);

        channel.TextFilter = string.Empty;
        channel.SourceFilter = "validation";
        Assert.Empty(channel.Items);
        channel.SourceFilter = "All";
        channel.TextFilter = string.Empty;
        channel.SeverityOption = channel.SeverityOptions.Single(option => option.Severity == DiagnosticSeverity.Error);
        Assert.Single(channel.Items);
        Assert.Equal("PROJ010", channel.Items[0].Code);
    }

    [Fact]
    public async Task ShiftF5CancelsActiveBuildAndIsNoOpOtherwise()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var blocking = new BlockingBuildSource(harness.Source);
        using var wrapped = BuildTestSupport.CreateHarness(harness, blocking);
        var editor = wrapped.Editor;
        editor.OutputPath = harness.Temp.Combine("cancel.msl");
        var workspace = new WorkspaceViewModel();
        workspace.Add(new ProjectWorkspaceEntry(editor.Session));
        var documents = new DocumentCollectionViewModel();
        var document = new BuildWorkspaceDocumentViewModel(ModelEditorDomains.BuildWorkspaceEditor, editor);
        documents.OpenOrActivate(document);
        var catalog = new CommandCatalog(new GestureFormatter(GesturePlatform.Linux));
        var opener = new ReturningBuildWorkspaceOpener(editor);
        var registrar = new Mocassin.App.ViewModels.Editors.Navigation.BuildCommandRegistrar(
            catalog,
            workspace,
            opener,
            harness.Dialogs,
            documents);
        registrar.Register();
        var run = catalog.Find("build.run")!;
        var cancel = catalog.Find("build.cancel")!;
        Assert.False(cancel.CanExecute);

        var runTask = ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)run.Command).ExecuteAsync(null);
        await blocking.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(editor.IsBuilding);
        Assert.False(run.CanExecute);
        Assert.True(cancel.CanExecute);
        cancel.Command.Execute(null);
        blocking.Release.SetResult();
        await runTask.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("Cancelled", editor.Result.OutcomeText);
        Assert.False(cancel.CanExecute);
        cancel.Command.Execute(null);
        Assert.Equal("Shift+F5", cancel.GestureText);
    }

    [Fact]
    public async Task ControlShiftBPickerListsTemplatesOrDefaultsAndSelectsChoice()
    {
        using var host = new ShellTestHost(registerModelEditorCommands: true);
        using var temp = new TempWorkspace();
        var path = temp.Combine("project.mocprj");
        File.Copy(RepositoryPaths.Combine("tests", "contracts", "project-parameterization-warning.mocprj"), path);
        await host.Shell.OpenProjectPathAsync(path);
        var entry = host.Workspace.ActiveProject!;
        var template = entry.Project.BuildTemplates[0];
        host.Dialogs.ChoiceHandler = request =>
        {
            var choice = request.Choices.Single(candidate => candidate.Id == template.Id.Value.ToString("D"));
            return new DialogResult(DialogResultKind.ChoiceSelected, ChoiceId: choice.Id);
        };
        var pick = host.Shell.Commands.Find("build.pickTemplate")!;
        await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)pick.Command).ExecuteAsync(null);

        var request = Assert.Single(host.Dialogs.ChoiceRequests);
        Assert.Equal("Pick Build Template", request.Title);
        Assert.Contains(request.Choices, choice => choice.Id == template.Id.Value.ToString("D"));
        Assert.Contains(request.Choices, choice => choice.Id == "project-defaults");
        Assert.Contains(template.Name, request.Choices.Single(choice => choice.Id == template.Id.Value.ToString("D")).Label, StringComparison.Ordinal);
        var document = Assert.IsType<BuildWorkspaceDocumentViewModel>(
            host.Get<DocumentCollectionViewModel>().ActiveDocument);
        Assert.Equal(template.Id.Value, document.Build.SelectedTemplateId);
        Assert.Equal(BuildWorkspaceSection.Build, document.Build.SelectedSection);
        Assert.Equal("Ctrl+Shift+B", pick.GestureText);
    }

    [Fact]
    public async Task ControlShiftBPickerWithNoTemplatesOpensWorkspaceListWithAddFocus()
    {
        using var host = new ShellTestHost(registerModelEditorCommands: true);
        using var temp = new TempWorkspace();
        var path = temp.Combine("project.mocprj");
        File.Copy(RepositoryPaths.Combine("samples", "jobs", "ceria-temperature-sweep.mocprj"), path);
        await host.Shell.OpenProjectPathAsync(path);
        Assert.Empty(host.Workspace.ActiveProject!.Project.BuildTemplates);
        var pick = host.Shell.Commands.Find("build.pickTemplate")!;
        await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)pick.Command).ExecuteAsync(null);
        Assert.Empty(host.Dialogs.ChoiceRequests);
        var document = Assert.IsType<BuildWorkspaceDocumentViewModel>(
            host.Get<DocumentCollectionViewModel>().ActiveDocument);
        Assert.Equal(BuildWorkspaceSection.BuildTemplate, document.Build.SelectedSection);
        Assert.Null(document.Build.SelectedTemplateId);
        Assert.Equal("add", document.Build.PendingFocus);
        Assert.Contains("No build templates yet", document.Build.EditorMessage, StringComparison.Ordinal);
    }
}

internal sealed class ReturningBuildWorkspaceOpener : Mocassin.App.ViewModels.Editors.Build.IBuildWorkspaceOpener
{
    private readonly Mocassin.App.ViewModels.Editors.Build.BuildWorkspaceEditorViewModel editor;

    public ReturningBuildWorkspaceOpener(Mocassin.App.ViewModels.Editors.Build.BuildWorkspaceEditorViewModel editor) => this.editor = editor;

    public List<Mocassin.App.ViewModels.Editors.Build.BuildWorkspaceOpenRequest> Requests { get; } = [];

    public Task<Mocassin.App.ViewModels.Editors.Build.BuildWorkspaceEditorViewModel?> OpenAsync(
        Mocassin.App.ViewModels.Editors.Build.BuildWorkspaceOpenRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        if (request is not null)
        {
            Requests.Add(request);
        }

        return Task.FromResult<Mocassin.App.ViewModels.Editors.Build.BuildWorkspaceEditorViewModel?>(editor);
    }
}

internal sealed class RecordingBuildNavigationService : INavigationService
{
    public bool CanGoBack => false;
    public bool CanGoForward => false;
    public ModelPath? LastPath { get; private set; }
    public NavigationIntent LastIntent { get; private set; }
    public event EventHandler? HistoryChanged
    {
        add { }
        remove { }
    }

    public Task OpenDocumentAsync(DocumentViewModel document, CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task<bool> ActivateAsync(DocumentKey key, CancellationToken cancellationToken = default) => Task.FromResult(false);
    public Task<bool> NavigateToAsync(ModelPath path, NavigationIntent intent, CancellationToken cancellationToken = default)
    {
        LastPath = path;
        LastIntent = intent;
        return Task.FromResult(true);
    }
    public Task GoBackAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task GoForwardAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}
