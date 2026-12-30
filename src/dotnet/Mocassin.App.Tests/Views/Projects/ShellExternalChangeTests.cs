// SPDX-License-Identifier: MIT

using CommunityToolkit.Mvvm.Input;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Dialogs;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Settings;
using Mocassin.Core.Project;
using Mocassin.Packages.Projects;
using Mocassin.Packages.Projects.Templates;

namespace Mocassin.App.Tests.Views.Projects;

/// <summary>
/// Verifies external-change checks on activation and before Save, including confirmation settings and deleted files.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ShellExternalChangeTests
{
    [Fact]
    public async Task ActivatingAModifiedProjectPromptsReloadOrKeepAndReloadsOnChoice()
    {
        using var host = new ShellTestHost();
        var first = await CreateProjectAsync(host, "First");
        var second = await CreateProjectAsync(host, "Second");
        await host.Shell.PendingExternalChangeTask;
        await WriteExternalNameAsync(first, "ChangedOnDisk");
        host.Dialogs.ChoiceHandler = _ => new DialogResult(DialogResultKind.ChoiceSelected, ChoiceId: "reload");

        host.Workspace.Activate(host.Workspace.Find(second.Id)!);
        await host.Shell.PendingExternalChangeTask;
        host.Workspace.Activate(host.Workspace.Find(first.Id)!);
        await host.Shell.PendingExternalChangeTask;

        var request = Assert.Single(host.Dialogs.ChoiceRequests);
        Assert.Equal(["reload", "keep"], request.Choices.Select(choice => choice.Id));
        Assert.Equal("ChangedOnDisk", first.Name);
        await host.Shell.RequestCloseAsync();
    }

    [Fact]
    public async Task KeepingAnExternallyModifiedProjectLeavesTheInMemoryViewAndNeverOverwritesOnSave()
    {
        using var host = new ShellTestHost();
        var first = await CreateProjectAsync(host, "KeepMe");
        var second = await CreateProjectAsync(host, "Other");
        await host.Shell.PendingExternalChangeTask;
        Rename(first, "RenamedInMemory");
        await WriteExternalNameAsync(first, "ExternalDisk");
        host.Dialogs.ChoiceHandler = _ => new DialogResult(DialogResultKind.ChoiceSelected, ChoiceId: "keep");

        host.Workspace.Activate(host.Workspace.Find(second.Id)!);
        await host.Shell.PendingExternalChangeTask;
        host.Workspace.Activate(host.Workspace.Find(first.Id)!);
        await host.Shell.PendingExternalChangeTask;
        Assert.Equal("RenamedInMemory", first.Name);
        Assert.True(first.IsDirty);
        var choiceCount = host.Dialogs.ChoiceRequests.Count;
        Assert.Equal(1, choiceCount);

        var save = Assert.IsAssignableFrom<IAsyncRelayCommand>(
            host.Shell.Commands.Find("project.save")!.Command);
        await save.ExecuteAsync(null);

        Assert.Equal(choiceCount + 1, host.Dialogs.ChoiceRequests.Count);
        Assert.All(
            host.Dialogs.ChoiceRequests,
            request => Assert.Equal(["reload", "keep"], request.Choices.Select(choice => choice.Id)));
        Assert.Equal("RenamedInMemory", first.Name);
        Assert.True(first.IsDirty);
        var loaded = await host.ProjectStore.LoadAsync(first.Path);
        Assert.Equal("ExternalDisk", loaded.Project!.Metadata.Name);
        host.Dialogs.ChoiceHandler = _ => new DialogResult(DialogResultKind.ChoiceSelected, ChoiceId: "discard");
        await host.Shell.RequestCloseAsync();
    }

    [Fact]
    public async Task ModifiedProjectBeforeSaveReloadsInsteadOfOverwriting()
    {
        using var host = new ShellTestHost();
        var session = await CreateProjectAsync(host, "ReloadBeforeSave");
        await host.Shell.PendingExternalChangeTask;
        Rename(session, "RenamedInMemory");
        await WriteExternalNameAsync(session, "ExternalDisk");
        host.Dialogs.ChoiceHandler = _ => new DialogResult(DialogResultKind.ChoiceSelected, ChoiceId: "reload");

        var save = Assert.IsAssignableFrom<IAsyncRelayCommand>(
            host.Shell.Commands.Find("project.save")!.Command);
        await save.ExecuteAsync(null);

        var request = Assert.Single(host.Dialogs.ChoiceRequests);
        Assert.Equal(["reload", "keep"], request.Choices.Select(choice => choice.Id));
        Assert.Equal("ExternalDisk", session.Name);
        Assert.False(session.IsDirty);
        var loaded = await host.ProjectStore.LoadAsync(session.Path);
        Assert.Equal("ExternalDisk", loaded.Project!.Metadata.Name);
        await host.Shell.RequestCloseAsync();
    }

    [Fact]
    public async Task DisablingExternalChangeConfirmationReloadsModifiedProjectsWithoutPrompting()
    {
        var settings = new AppSettings
        {
            Ui = new UiSettings { ConfirmOnExternalChange = false },
        };
        using var host = new ShellTestHost(settings);
        var first = await CreateProjectAsync(host, "First");
        var second = await CreateProjectAsync(host, "Second");
        await host.Shell.PendingExternalChangeTask;
        await WriteExternalNameAsync(first, "ExternalDisk");

        host.Workspace.Activate(host.Workspace.Find(second.Id)!);
        await host.Shell.PendingExternalChangeTask;
        host.Workspace.Activate(host.Workspace.Find(first.Id)!);
        await host.Shell.PendingExternalChangeTask;

        Assert.Empty(host.Dialogs.ChoiceRequests);
        Assert.Equal("ExternalDisk", first.Name);
        Assert.False(first.IsDirty);
        await host.Shell.RequestCloseAsync();
    }

    [Fact]
    public async Task SamePathSaveAsPromptsForExternalChangeBeforeDelegatingToNormalSave()
    {
        var storage = new FakeStorageService();
        using var host = new ShellTestHost(storage: storage);
        var session = await CreateProjectAsync(host, "SamePathSaveAs");
        await host.Shell.PendingExternalChangeTask;
        Rename(session, "RenamedInMemory");
        await WriteExternalNameAsync(session, "ExternalDisk");
        storage.SaveProjectPath = session.Path;
        host.Dialogs.ChoiceHandler = _ => new DialogResult(DialogResultKind.ChoiceSelected, ChoiceId: "keep");

        var saveAs = Assert.IsAssignableFrom<IAsyncRelayCommand>(
            host.Shell.Commands.Find("project.saveAs")!.Command);
        await saveAs.ExecuteAsync(null);

        var request = Assert.Single(host.Dialogs.ChoiceRequests);
        Assert.Equal(["reload", "keep"], request.Choices.Select(choice => choice.Id));
        Assert.Equal("RenamedInMemory", session.Name);
        Assert.True(session.IsDirty);
        var loaded = await host.ProjectStore.LoadAsync(session.Path);
        Assert.Equal("ExternalDisk", loaded.Project!.Metadata.Name);
        Assert.Empty(host.Notifications.Notifications);
        host.Dialogs.ChoiceHandler = _ => new DialogResult(DialogResultKind.ChoiceSelected, ChoiceId: "discard");
        await host.Shell.RequestCloseAsync();
    }

    [Fact]
    public async Task OpeningAnAlreadyOpenNonActiveModifiedProjectPromptsOnlyOnce()
    {
        using var host = new ShellTestHost();
        var first = await CreateProjectAsync(host, "First");
        var second = await CreateProjectAsync(host, "Second");
        await host.Shell.PendingExternalChangeTask;
        Rename(first, "RenamedInMemory");
        await WriteExternalNameAsync(first, "ExternalDisk");
        host.Dialogs.ChoiceHandler = _ => new DialogResult(DialogResultKind.ChoiceSelected, ChoiceId: "keep");

        await host.Shell.OpenProjectPathAsync(first.Path);
        await host.Shell.PendingExternalChangeTask;

        var request = Assert.Single(host.Dialogs.ChoiceRequests);
        Assert.Equal(["reload", "keep"], request.Choices.Select(choice => choice.Id));
        Assert.Equal(second.Id, host.Sessions.Sessions.Single(candidate => candidate.Id != first.Id).Id);
        Assert.Equal("RenamedInMemory", first.Name);
        Assert.True(first.IsDirty);
        var loaded = await host.ProjectStore.LoadAsync(first.Path);
        Assert.Equal("ExternalDisk", loaded.Project!.Metadata.Name);
        host.Dialogs.ChoiceHandler = _ => new DialogResult(DialogResultKind.ChoiceSelected, ChoiceId: "discard");
        await host.Shell.RequestCloseAsync();
    }

    [Fact]
    public async Task DeletingAnExternallyModifiedProjectOffersSaveAsOrCloseAndSaveAsMigratesTheLock()
    {
        var storage = new FakeStorageService();
        using var host = new ShellTestHost(storage: storage);
        var session = await CreateProjectAsync(host, "Deleted");
        await host.Shell.PendingExternalChangeTask;
        File.Delete(session.Path);
        storage.SaveProjectPath = Path.Combine(
            host.WorkspaceDirectory,
            "deleted-recovered.mocprj");
        host.Dialogs.ChoiceHandler = _ => new DialogResult(DialogResultKind.ChoiceSelected, ChoiceId: "saveAs");

        var save = Assert.IsAssignableFrom<IAsyncRelayCommand>(
            host.Shell.Commands.Find("project.save")!.Command);
        await save.ExecuteAsync(null);

        var request = Assert.Single(host.Dialogs.ChoiceRequests);
        Assert.Equal(["saveAs", "close"], request.Choices.Select(choice => choice.Id));
        Assert.Equal(storage.SaveProjectPath, session.Path);
        Assert.True(File.Exists(session.Path));
        Assert.NotNull(session.FileLock);
        Assert.False(File.Exists(ProjectStore.GetLockPath(Path.Combine(host.WorkspaceDirectory, "Deleted.mocprj"))));
        await host.Shell.RequestCloseAsync();
    }

    [Fact]
    public async Task DeletingAnExternallyModifiedProjectOffersCloseOnActivation()
    {
        using var host = new ShellTestHost();
        var first = await CreateProjectAsync(host, "DeletedActivation");
        var second = await CreateProjectAsync(host, "StillThere");
        await host.Shell.PendingExternalChangeTask;
        File.Delete(first.Path);
        host.Dialogs.ChoiceHandler = _ => new DialogResult(DialogResultKind.ChoiceSelected, ChoiceId: "close");

        host.Workspace.Activate(host.Workspace.Find(second.Id)!);
        await host.Shell.PendingExternalChangeTask;
        host.Workspace.Activate(host.Workspace.Find(first.Id)!);
        await host.Shell.PendingExternalChangeTask;

        var request = Assert.Single(host.Dialogs.ChoiceRequests);
        Assert.Equal(["saveAs", "close"], request.Choices.Select(choice => choice.Id));
        Assert.DoesNotContain(host.Sessions.Sessions, candidate => candidate.Id == first.Id);
        Assert.Single(host.Sessions.Sessions);
        await host.Shell.RequestCloseAsync();
    }

    private static async Task<ProjectSession> CreateProjectAsync(ShellTestHost host, string name)
    {
        var created = await host.Sessions.CreateAsync(ProjectTemplateKind.Blank, name, host.WorkspaceDirectory);
        Assert.True(created.IsSuccess, created.Message);
        return created.Session!;
    }

    private static void Rename(ProjectSession session, string name) =>
        session.EditCoordinator.Apply(
            "Rename",
            project => project with { Metadata = project.Metadata with { Name = name } });

    private static async Task WriteExternalNameAsync(ProjectSession session, string name)
    {
        var changed = session.Project with { Metadata = session.Project.Metadata with { Name = name } };
        await File.WriteAllBytesAsync(session.Path, ProjectJson.SerializeToUtf8Bytes(changed, indented: true));
    }
}
