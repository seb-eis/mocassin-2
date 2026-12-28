// SPDX-License-Identifier: MIT

using Mocassin.App.Composition;
using Mocassin.App.Files;
using Mocassin.App.Settings;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Diagnostics;
using Mocassin.App.ViewModels.Editors.Build;
using Mocassin.App.ViewModels.Notifications;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Settings;
using Mocassin.App.ViewModels.Settings.Build;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Platform;
using Mocassin.Core.Project;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.Tests.Editors.Build;

/// <summary>
/// Real-settings-store regression coverage for default-marker persistence on the Avalonia headless UI thread.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class BuildDefaultMarkerHeadlessTests
{
    [Fact]
    public Task SetAsDefaultPersistsThroughRealStoreOnHeadlessUiThreadWithoutDeadlock() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var harness = await RealStoreHarness.CreateAsync();
                Assert.NotNull(SynchronizationContext.Current);
                Assert.Contains(
                    "AvaloniaSynchronizationContext",
                    SynchronizationContext.Current!.GetType().Name,
                    StringComparison.Ordinal);
                var editor = harness.Editor;
                var template = editor.Session.Project.BuildTemplates.Single();
                Assert.True(editor.RequestSelection(template.Id.Value));
                var detail = Assert.IsType<BuildTemplateDetailViewModel>(editor.Detail);
                Assert.True(detail.SetAsDefaultCommand.CanExecute(null));

                await detail.SetAsDefaultCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(10));

                Assert.Equal(template.Id.Value, editor.DefaultBuildTemplateId);
                var reloaded = harness.Reload();
                Assert.Equal(template.Id.Value, reloaded.Build.Projects.Single().DefaultBuildTemplateId);
                Assert.Contains(
                    "AvaloniaSynchronizationContext",
                    SynchronizationContext.Current!.GetType().Name,
                    StringComparison.Ordinal);
            });

    [Fact]
    public Task FirstTemplateAutoDefaultPersistsThroughRealStoreOnHeadlessUiThreadWithoutDeadlock() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var harness = await RealStoreHarness.CreateAsync(
                    project => project with { BuildTemplates = [] });
                var editor = harness.Editor;
                Assert.Empty(editor.Session.Project.BuildTemplates);
                Assert.Null(editor.DefaultBuildTemplateId);

                editor.NewTemplateCommand.Execute(null);
                var detail = Assert.IsType<BuildTemplateDetailViewModel>(editor.Detail);
                detail.ApplyActionCommand.Execute(null);

                var template = Assert.Single(editor.Session.Project.BuildTemplates);
                await editor.PendingDefaultMarkerPersistence.WaitAsync(TimeSpan.FromSeconds(10));
                Assert.Equal(template.Id.Value, editor.DefaultBuildTemplateId);
                var reloaded = harness.Reload();
                Assert.Equal(template.Id.Value, reloaded.Build.Projects.Single().DefaultBuildTemplateId);
                Assert.Equal(string.Empty, editor.EditorMessage);
                Assert.Contains(
                    "AvaloniaSynchronizationContext",
                    SynchronizationContext.Current!.GetType().Name,
                    StringComparison.Ordinal);
            });

    [Fact]
    public Task StaleDefaultRefreshPersistsThroughRealStoreOnHeadlessUiThreadWithoutDeadlock() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var staleTemplateId = Guid.NewGuid();
                using var harness = await RealStoreHarness.CreateAsync(
                    prepareStore: async (projectId, projectPath, store) =>
                    {
                        var seed = new SettingsService(store, store.Load());
                        var result = await new BuildSettingsService(seed).UpdateDefaultAsync(
                            projectId,
                            projectPath,
                            staleTemplateId,
                            new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero));
                        Assert.True(result.IsSuccess);
                    });

                await harness.Editor.PendingDefaultMarkerPersistence.WaitAsync(TimeSpan.FromSeconds(10));

                Assert.Null(harness.Editor.DefaultBuildTemplateId);
                var projectSettings = harness.Reload().Build.Projects.Single();
                Assert.Equal(harness.Editor.Session.Id, projectSettings.ProjectId);
                Assert.Null(projectSettings.DefaultBuildTemplateId);
                Assert.Contains(
                    "AvaloniaSynchronizationContext",
                    SynchronizationContext.Current!.GetType().Name,
                    StringComparison.Ordinal);
            });

    [Fact]
    public Task PendingDefaultMarkerWritesStayOrderedAndLastSelectionWins() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var harness = await RealStoreHarness.CreateAsync(
                    project =>
                    {
                        var template = project.BuildTemplates.Single();
                        return project with
                        {
                            BuildTemplates =
                            [
                                template,
                                template with
                                {
                                    Id = Mocassin.Core.Ids.BuildTemplateId.New(),
                                    Name = "Second template",
                                    OutputName = "second",
                                },
                            ],
                        };
                    });
                var editor = harness.Editor;
                var first = editor.Session.Project.BuildTemplates[0];
                var second = editor.Session.Project.BuildTemplates[1];

                var firstWrite = editor.SetDefaultTemplateAsync(first.Id.Value);
                var secondWrite = editor.SetDefaultTemplateAsync(second.Id.Value);
                await Task.WhenAll(firstWrite, secondWrite).WaitAsync(TimeSpan.FromSeconds(10));

                Assert.Equal(second.Id.Value, editor.DefaultBuildTemplateId);
                var reloaded = harness.Reload();
                Assert.Equal(second.Id.Value, reloaded.Build.Projects.Single().DefaultBuildTemplateId);
            });

    [Fact]
    public Task DefaultMarkerSaveFailureIsReportedOnTheHeadlessUiThread() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var temp = new TempWorkspace();
                var projectPath = temp.Combine("project.mocprj");
                var sourcePath = RepositoryPaths.Combine("tests", "contracts", "project-parameterization-warning.mocprj");
                File.Copy(sourcePath, projectPath);
                var project = ProjectJson.Deserialize(await File.ReadAllBytesAsync(sourcePath));
                var session = ProjectSession.CreateStandalone(project, projectPath);
                var store = new AsyncFailingSettingsStore();
                var settingsService = new SettingsService(store, AppSettingsLoadResult.Missing());
                var dispatcher = new AvaloniaUiDispatcher();
                using var editor = new BuildWorkspaceEditorViewModel(
                    session,
                    new ShellRegionsViewModel(),
                    new BuildWorkspaceSource(),
                    new ProjectModelHasher(),
                    dispatcher,
                    new FakeStorageService(),
                    new RecordingDialogService(),
                    new RecordingShellLauncher(),
                    new RecordingClipboardService(),
                    new ProjectFileProbe(),
                    new BuildSettingsService(settingsService),
                    new BuildDiagnosticsService(),
                    new NotificationService(dispatcher),
                    new ManualTimeProvider(new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero)),
                    4);
                var template = session.Project.BuildTemplates.Single();
                Assert.True(editor.RequestSelection(template.Id.Value));
                var detail = Assert.IsType<BuildTemplateDetailViewModel>(editor.Detail);

                await detail.SetAsDefaultCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(10));

                Assert.Equal(template.Id.Value, editor.DefaultBuildTemplateId);
                Assert.Contains("could not be saved", editor.EditorMessage, StringComparison.OrdinalIgnoreCase);
                Assert.Contains(
                    "AvaloniaSynchronizationContext",
                    SynchronizationContext.Current!.GetType().Name,
                    StringComparison.Ordinal);
            });
}

internal sealed class RealStoreHarness : IDisposable
{
    private readonly TempWorkspace temp;
    private readonly AppPaths paths;
    private readonly AppSettingsStore store;

    private RealStoreHarness(
        TempWorkspace temp,
        AppPaths paths,
        AppSettingsStore store,
        BuildWorkspaceEditorViewModel editor)
    {
        this.temp = temp;
        this.paths = paths;
        this.store = store;
        Editor = editor;
    }

    public BuildWorkspaceEditorViewModel Editor { get; }

    public static async Task<RealStoreHarness> CreateAsync(
        Func<ProjectModel, ProjectModel>? mutate = null,
        Func<Guid, string, AppSettingsStore, Task>? prepareStore = null)
    {
        var temp = new TempWorkspace();
        try
        {
            var sourcePath = RepositoryPaths.Combine("tests", "contracts", "project-parameterization-warning.mocprj");
            var projectPath = temp.Combine("project.mocprj");
            File.Copy(sourcePath, projectPath);
            var loaded = ProjectJson.Deserialize(await File.ReadAllBytesAsync(sourcePath));
            var project = mutate is null ? loaded : mutate(loaded);
            var session = ProjectSession.CreateStandalone(project, projectPath);
            var paths = new AppPaths(temp.Combine("appdata"));
            paths.EnsureDirectories();
            var store = new AppSettingsStore(paths);
            if (prepareStore is not null)
            {
                await prepareStore(session.Id, projectPath, store);
            }

            var load = store.Load();
            var dispatcher = new AvaloniaUiDispatcher();
            var settingsService = new SettingsService(store, load, uiDispatcher: dispatcher);
            var editor = new BuildWorkspaceEditorViewModel(
                session,
                new ShellRegionsViewModel(),
                new BuildWorkspaceSource(),
                new ProjectModelHasher(),
                dispatcher,
                new FakeStorageService(),
                new RecordingDialogService(),
                new RecordingShellLauncher(),
                new RecordingClipboardService(),
                new ProjectFileProbe(),
                new BuildSettingsService(settingsService),
                new BuildDiagnosticsService(),
                new NotificationService(dispatcher),
                new ManualTimeProvider(new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero)),
                4);
            return new RealStoreHarness(temp, paths, store, editor);
        }
        catch
        {
            temp.Dispose();
            throw;
        }
    }

    public AppSettings Reload()
    {
        var load = new AppSettingsStore(paths).Load();
        Assert.False(load.IsFatal, load.FatalMessage);
        return load.Settings;
    }

    public void Dispose()
    {
        Editor.Dispose();
        temp.Dispose();
    }
}

internal sealed class AsyncFailingSettingsStore : IAppSettingsStore
{
    public AppSettingsLoadResult Load() => AppSettingsLoadResult.Missing();

    public async Task<AppSettingsSaveResult> SaveAsync(
        AppSettings settings,
        CancellationToken cancellationToken = default)
    {
        await Task.Delay(10, cancellationToken).ConfigureAwait(false);
        return new AppSettingsSaveResult(false, "simulated asynchronous write failure");
    }
}
