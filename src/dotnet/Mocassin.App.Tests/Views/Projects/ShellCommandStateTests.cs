// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.Packages.Projects.Templates;

namespace Mocassin.App.Tests.Views.Projects;

/// <summary>
/// Verifies the shell project command enablement follows the active session's read-only and lock state.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ShellCommandStateTests
{
    [Fact]
    public async Task TheSaveCommandFollowsReadOnlyTransitions()
    {
        using var host = new ShellTestHost();
        var created = await host.Sessions.CreateAsync(
            ProjectTemplateKind.Blank,
            "CommandState",
            host.WorkspaceDirectory);
        Assert.True(created.IsSuccess, created.Message);
        var session = created.Session!;
        var save = host.Shell.Commands.Find("project.save")!.Command;
        var saveAs = host.Shell.Commands.Find("project.saveAs")!.Command;

        Assert.True(save.CanExecute(null));
        Assert.True(saveAs.CanExecute(null));

        session.IsReadOnly = true;

        Assert.False(save.CanExecute(null));
        Assert.True(saveAs.CanExecute(null));

        session.IsReadOnly = false;

        Assert.True(save.CanExecute(null));
        await host.Shell.RequestCloseAsync();
    }

    [Fact]
    public async Task AReadOnlySessionDisablesSaveAndSaveAsRestoresIt()
    {
        using var owner = new ShellTestHost();
        var created = await owner.Sessions.CreateAsync(
            ProjectTemplateKind.Blank,
            "LockedCommandState",
            owner.WorkspaceDirectory);
        Assert.True(created.IsSuccess, created.Message);
        var path = created.Session!.Path;
        var storage = new FakeStorageService
        {
            SaveProjectPath = Path.Combine(owner.WorkspaceDirectory, "readonly-copy.mocprj"),
        };
        using var viewer = new ShellTestHost(storage: storage);

        await viewer.Shell.OpenProjectPathAsync(path);
        var readOnly = viewer.Sessions.ActiveSession!;
        Assert.True(readOnly.IsReadOnly);
        var save = viewer.Shell.Commands.Find("project.save")!.Command;
        var saveAs = viewer.Shell.Commands.Find("project.saveAs")!.Command;
        Assert.False(save.CanExecute(null));
        Assert.True(saveAs.CanExecute(null));

        await Assert.IsAssignableFrom<CommunityToolkit.Mvvm.Input.IAsyncRelayCommand>(saveAs)
            .ExecuteAsync(null);

        Assert.False(readOnly.IsReadOnly);
        Assert.Equal(storage.SaveProjectPath, readOnly.Path);
        Assert.True(save.CanExecute(null));
        await viewer.Shell.RequestCloseAsync();
        await owner.Shell.RequestCloseAsync();
    }
}
