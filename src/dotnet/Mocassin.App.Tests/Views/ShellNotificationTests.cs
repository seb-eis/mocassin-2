// SPDX-License-Identifier: MIT

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Mocassin.App.Composition;
using Mocassin.App.Files;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Consoles;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Recovery;
using Mocassin.App.ViewModels.Settings;
using Mocassin.App.ViewModels.Dialogs;
using Mocassin.App.ViewModels.Notifications;
using Mocassin.App.ViewModels.Settings.Blocks;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Shell;
using Mocassin.Packages.Projects;
using Mocassin.Packages.Projects.Templates;

namespace Mocassin.App.Tests.Views;

/// <summary>Verifies failure paths write console entries and transient notifications.</summary>
[Trait("Tier", "PR-fast")]
public sealed class ShellNotificationTests
{
    [Fact]
    public Task MissingStartupProjectShowsConsoleAndToastAndHostDismissesIt() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var workspace = new TempWorkspace();
                using var host = AppHost.Build(
                    new AppStartupOptions
                    {
                        DataDirectory = workspace.Path,
                        ProjectPath = workspace.Combine("missing.mocprj"),
                    });
                var window = host.Services.GetRequiredService<ShellWindow>();
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var shell = Assert.IsType<ShellViewModel>(window.DataContext);
                    await shell.StartupProjectTask;
                    HeadlessSession.Pump(window);
                    var notifications = host.Services.GetRequiredService<INotificationService>();
                    var notification = Assert.Single(notifications.Notifications);
                    Assert.Equal(NotificationSeverity.Warning, notification.Severity);
                    Assert.Contains("missing.mocprj", notification.Message, StringComparison.Ordinal);
                    Assert.Contains(
                        shell.Console.ActiveChannel!.VisibleEntries,
                        entry => entry.Message.Contains(notification.Message, StringComparison.Ordinal));
                    Assert.Contains(
                        window.GetVisualDescendants().OfType<TextBlock>(),
                        block => block.Text == notification.Message);
                    var close = window.GetVisualDescendants().OfType<Button>()
                        .Single(button => AutomationProperties.GetName(button) == "Close notification");
                    Assert.True(close.Command!.CanExecute(null));
                    close.Command.Execute(null);
                    HeadlessSession.Pump(window);
                    Assert.Empty(notifications.Notifications);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public async Task NewProjectCreateFailureWritesConsoleAndToastAndKeepsDialog()
    {
        using var directory = new TempWorkspace();
        var storage = new FakeStorageService { FolderPath = directory.Path };
        var existingName = "Existing";
        await File.WriteAllTextAsync(directory.Combine(existingName + ".mocprj"), "{}");
        using var host = new ShellTestHost(storage: storage);
        host.Dialogs.PromptResult = existingName;
        var command = Assert.IsAssignableFrom<IAsyncRelayCommand>(host.Shell.NewProjectCommand);

        await command.ExecuteAsync(null);

        var notification = Assert.Single(host.Notifications.Notifications);
        Assert.Equal(NotificationSeverity.Warning, notification.Severity);
        Assert.Contains(existingName, notification.Message, StringComparison.Ordinal);
        Assert.Contains(
            host.Shell.Console.ActiveChannel!.VisibleEntries,
            entry => entry.Message == notification.Message);
        Assert.Single(host.Dialogs.ErrorRequests);
    }

    [Fact]
    public async Task RestoreFailuresWriteConsoleAndToastForMissingAndInvalidProjects()
    {
        using var directory = new TempWorkspace();
        var missing = directory.Combine("Missing.mocprj");
        var invalid = directory.Combine("Invalid.mocprj");
        await File.WriteAllTextAsync(invalid, "{ not useful }");
        var settings = new AppSettings
        {
            Session = new SessionSettings
            {
                OpenProjects = [missing, invalid],
                ActiveProject = null,
                CleanExit = false,
            },
        };
        using var host = new ShellTestHost(settings);
        host.Shell.BeginStartupRestore();

        await host.Shell.StartupRestoreTask;

        Assert.Equal(2, host.Notifications.Notifications.Count);
        Assert.Contains(
            host.Notifications.Notifications,
            item => item.Message.Contains("Missing.mocprj", StringComparison.Ordinal)
                && item.Severity == NotificationSeverity.Warning);
        Assert.Contains(
            host.Notifications.Notifications,
            item => item.Severity == NotificationSeverity.Error);
        foreach (var notification in host.Notifications.Notifications)
        {
            Assert.Contains(
                host.Shell.Console.ActiveChannel!.VisibleEntries,
                entry => entry.Message == notification.Message);
        }

        var error = Assert.Single(host.Dialogs.ErrorRequests);
        Assert.Equal(2, error.Details!.Count);
    }

    [Fact]
    public async Task RestoreRecoverFailureWritesConsoleAndToast()
    {
        using var fixture = new CoordinatorFixture();
        var path = fixture.Workspace.Combine("recover.mocprj");
        await File.WriteAllTextAsync(path, "{}");
        var project = ProjectTemplateFactory.CreateProject(
            ProjectTemplateKind.Blank,
            "Recoverable",
            DateTimeOffset.UtcNow);
        var session = ProjectSession.CreateStandalone(project, path);
        session.AvailableRecovery = new RecoveryCandidate(
            session.Id,
            path,
            path + ".autosave",
            DateTimeOffset.UtcNow,
            RecoverySource.Crash);
        fixture.Sessions.OpenSession = session;
        fixture.Sessions.RecoverResult = new ProjectSessionResult(
            ProjectSessionOutcome.InvalidContent,
            Message: "The recovery snapshot could not be loaded.");

        await fixture.Coordinator.RestoreSessionAsync(
            Task.CompletedTask,
            new SessionSettings
            {
                OpenProjects = [path],
                ActiveProject = null,
                CleanExit = false,
            });

        Assert.Single(fixture.Sessions.RecoverRequests);
        var notification = Assert.Single(fixture.Notifications.Notifications);
        Assert.Equal(NotificationSeverity.Error, notification.Severity);
        Assert.Equal("The recovery snapshot could not be loaded.", notification.Message);
        Assert.Contains(
            fixture.Console.ApplicationChannel.VisibleEntries,
            entry => entry.Message == notification.Message);
        Assert.Empty(fixture.Dialogs.ErrorRequests);
    }

    [Fact]
    public async Task RestoreActivateFailureWritesConsoleAndToast()
    {
        using var fixture = new CoordinatorFixture();
        var path = fixture.Workspace.Combine("open.mocprj");
        var activePath = fixture.Workspace.Combine("other.mocprj");
        await File.WriteAllTextAsync(path, "{}");
        var project = ProjectTemplateFactory.CreateProject(
            ProjectTemplateKind.Blank,
            "Opened",
            DateTimeOffset.UtcNow);
        fixture.Sessions.OpenSession = ProjectSession.CreateStandalone(project, path);
        fixture.Sessions.ActivateResult = new ProjectSessionResult(
            ProjectSessionOutcome.NotFound,
            Message: "The project is not open.");

        await fixture.Coordinator.RestoreSessionAsync(
            Task.CompletedTask,
            new SessionSettings
            {
                OpenProjects = [path],
                ActiveProject = activePath,
                CleanExit = false,
            });

        Assert.Equal(activePath, Assert.Single(fixture.Sessions.ActivateRequests));
        var notification = Assert.Single(fixture.Notifications.Notifications);
        Assert.Equal(NotificationSeverity.Warning, notification.Severity);
        Assert.Equal("The project is not open.", notification.Message);
        Assert.Contains(
            fixture.Console.ApplicationChannel.VisibleEntries,
            entry => entry.Message == notification.Message);
        Assert.Empty(fixture.Dialogs.ErrorRequests);
    }

    [Fact]
    public async Task SuccessfulRestoreAndSaveDoNotToast()
    {
        using var directory = new TempWorkspace();
        var time = new ManualTimeProvider();
        var store = new ProjectStore(time, new ProjectStoreOptions { ValidateOnLoad = false });
        var path = directory.Combine("Clean.mocprj");
        var save = await store.SaveAsync(
            ProjectTemplateFactory.CreateProject(ProjectTemplateKind.Blank, "Clean", time.GetUtcNow()),
            path);
        Assert.True(save.IsSuccess);
        var settings = new AppSettings
        {
            Session = new SessionSettings
            {
                OpenProjects = [path],
                ActiveProject = path,
                CleanExit = false,
            },
        };
        using var host = new ShellTestHost(settings);

        host.Shell.BeginStartupRestore();
        await host.Shell.StartupRestoreTask;

        var session = Assert.Single(host.Sessions.Sessions);
        Assert.Empty(host.Notifications.Notifications);
        session.EditCoordinator.Apply(
            "Rename",
            project => project with { Metadata = project.Metadata with { Name = "Renamed" } });
        var command = Assert.IsAssignableFrom<IAsyncRelayCommand>(
            host.Shell.Commands.Find("project.save")!.Command);
        await command.ExecuteAsync(null);

        Assert.False(session.IsDirty);
        Assert.Empty(host.Notifications.Notifications);
        Assert.Empty(host.Dialogs.ErrorRequests);
    }

    [Fact]
    public async Task SaveWithInvalidExternalChangePromptsAndReloadFailureWritesConsoleAndErrorToast()
    {
        using var host = new ShellTestHost();
        var created = await host.Sessions.CreateAsync(
            ProjectTemplateKind.Blank,
            "SaveFail",
            host.WorkspaceDirectory);
        Assert.True(created.IsSuccess, created.Message);
        var session = created.Session!;
        session.EditCoordinator.Apply(
            "Rename",
            project => project with { Metadata = project.Metadata with { Name = "Changed" } });
        await File.WriteAllTextAsync(session.Path, "externally changed");
        var command = Assert.IsAssignableFrom<IAsyncRelayCommand>(
            host.Shell.Commands.Find("project.save")!.Command);

        await command.ExecuteAsync(null);

        var prompt = Assert.Single(host.Dialogs.ChoiceRequests);
        Assert.Equal(["reload", "keep"], prompt.Choices.Select(choice => choice.Id));
        var notification = Assert.Single(host.Notifications.Notifications);
        Assert.Equal(NotificationSeverity.Error, notification.Severity);
        Assert.Contains("Project file", notification.Message, StringComparison.Ordinal);
        Assert.Contains(
            host.Shell.Console.ActiveChannel!.VisibleEntries,
            entry => entry.Message == notification.Message);
        Assert.True(session.IsDirty);
    }

    [Fact]
    public async Task CloseSaveFailureWritesConsoleAndErrorToastAndLeavesSessionOpen()
    {
        using var host = new ShellTestHost();
        var created = await host.Sessions.CreateAsync(
            ProjectTemplateKind.Blank,
            "CloseFail",
            host.WorkspaceDirectory);
        Assert.True(created.IsSuccess, created.Message);
        var session = created.Session!;
        session.EditCoordinator.Apply(
            "Rename",
            project => project with { Metadata = project.Metadata with { Name = "Changed" } });
        await File.WriteAllTextAsync(session.Path, "externally changed");
        host.Dialogs.ChoiceHandler = _ => new DialogResult(
            DialogResultKind.ChoiceSelected,
            ChoiceId: "save");

        var closed = await host.Shell.RequestCloseAsync();

        Assert.False(closed);
        var notification = Assert.Single(host.Notifications.Notifications);
        Assert.Equal(NotificationSeverity.Error, notification.Severity);
        Assert.Contains(
            host.Shell.Console.ActiveChannel!.VisibleEntries,
            entry => entry.Message == notification.Message);
        Assert.Single(host.Sessions.Sessions);
    }

    private sealed class CoordinatorFixture : IDisposable
    {
        public CoordinatorFixture()
        {
            Console = new ConsoleService(Dispatcher, new ManualTimeProvider());
            Notifications = new NotificationService(Dispatcher);
            var store = new InMemorySettingsStore();
            Settings = new SettingsService(store, AppSettingsLoadResult.Missing());
            Coordinator = new ShellLifecycleCoordinator(
                Sessions,
                Settings,
                Dialogs,
                new ShellFailureReporter(Console, Notifications),
                new ProjectFileProbe(),
                new RecordingShellLifetime());
        }

        public TempWorkspace Workspace { get; } = new();

        public InlineUiDispatcher Dispatcher { get; } = new();

        public ConsoleService Console { get; }

        public NotificationService Notifications { get; }

        public RecordingDialogService Dialogs { get; } = new();

        public SettingsService Settings { get; }

        public StubProjectSessionService Sessions { get; } = new();

        public ShellLifecycleCoordinator Coordinator { get; }

        public void Dispose() => Workspace.Dispose();
    }

    private sealed class StubProjectSessionService : IProjectSessionService
    {
        public ProjectSession? OpenSession { get; set; }

        public ProjectSessionResult? RecoverResult { get; set; }

        public ProjectSessionResult? ActivateResult { get; set; }

        public List<string> RecoverRequests { get; } = [];

        public List<string> ActivateRequests { get; } = [];

        public IReadOnlyList<ProjectSession> Sessions =>
            OpenSession is null ? [] : [OpenSession];

        public ProjectSession? ActiveSession => null;

        public Task<ProjectSessionResult> OpenAsync(
            string path,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(
                OpenSession is null
                    ? new ProjectSessionResult(ProjectSessionOutcome.NotFound, Message: "The project is not open.")
                    : new ProjectSessionResult(ProjectSessionOutcome.Opened, OpenSession));

        public Task<ProjectSessionResult> ActivateAsync(
            string path,
            CancellationToken cancellationToken = default)
        {
            ActivateRequests.Add(path);
            return Task.FromResult(
                ActivateResult
                    ?? new ProjectSessionResult(ProjectSessionOutcome.NotFound, Message: "The project is not open."));
        }

        public Task<ProjectSessionResult> RecoverAsync(
            ProjectSession session,
            RecoveryCandidate candidate,
            CancellationToken cancellationToken = default)
        {
            RecoverRequests.Add(candidate.SnapshotPath);
            return Task.FromResult(
                RecoverResult
                    ?? new ProjectSessionResult(ProjectSessionOutcome.InvalidContent, Message: "Recovery failed."));
        }

        public Task<int> SweepRecoveryAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(0);

        public Task MarkCleanExitAsync(CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public ProjectExternalChange CheckExternalChange(ProjectSession session) =>
            ProjectExternalChange.Unchanged;

        public Task<ProjectSessionResult> CreateAsync(
            ProjectTemplateKind kind,
            string name,
            string directory,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ProjectSessionResult> SaveAsync(
            ProjectSession session,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ProjectSessionResult> SaveAsAsync(
            ProjectSession session,
            string path,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ProjectSessionResult> ReloadAsync(
            ProjectSession session,
            bool discardChanges = false,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ProjectSessionResult> CloseAsync(
            ProjectSession session,
            bool discardChanges = false,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ProjectSessionResult> DiscardRecoveryAsync(
            ProjectSession session,
            RecoveryCandidate candidate,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<RecoveryCandidate>> ListRecoveryAsync(
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

}
