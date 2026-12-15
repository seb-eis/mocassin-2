// SPDX-License-Identifier: MIT

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Settings;
using Mocassin.App.ViewModels.Dialogs;
using Mocassin.App.ViewModels.Notifications;
using Mocassin.App.ViewModels.Settings.Blocks;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Shell;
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
    public async Task SaveFailureWritesConsoleAndErrorToast()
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

        var notification = Assert.Single(host.Notifications.Notifications);
        Assert.Equal(NotificationSeverity.Error, notification.Severity);
        Assert.Contains("changed externally", notification.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(
            host.Shell.Console.ActiveChannel!.VisibleEntries,
            entry => entry.Message == notification.Message);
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

}
