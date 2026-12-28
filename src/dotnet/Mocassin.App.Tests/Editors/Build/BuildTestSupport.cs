// SPDX-License-Identifier: MIT

using Mocassin.App.Composition;
using Mocassin.App.Files;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Diagnostics;
using Mocassin.App.ViewModels.Dialogs;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Build;
using Mocassin.App.ViewModels.Editors.Lattice.Preview;
using Mocassin.App.ViewModels.Notifications;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Settings;
using Mocassin.App.ViewModels.Settings.Build;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Project;
using Mocassin.Packages.Build.Deploy;
using Mocassin.Packages.Jobs.Preview;
using Mocassin.Packages.Projects;
using Mocassin.Results.Packages;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.Tests.Editors.Build;

/// <summary>
/// Real-object harness for the Build workspace view-model tests.
/// </summary>
internal sealed class BuildHarness : IDisposable
{
    public BuildHarness(
        TempWorkspace temp,
        string projectPath,
        ProjectModel project,
        SettingsService settingsService,
        InMemorySettingsStore settingsStore,
        BuildDiagnosticsService diagnostics,
        BuildWorkspaceSource source,
        BuildWorkspaceEditorViewModel editor,
        ManualTimeProvider clock,
        FakeStorageService storage,
        RecordingDialogService dialogs,
        RecordingClipboardService clipboard,
        RecordingShellLauncher launcher,
        NotificationService notifications)
    {
        Temp = temp;
        ProjectPath = projectPath;
        Project = project;
        SettingsService = settingsService;
        SettingsStore = settingsStore;
        Diagnostics = diagnostics;
        Source = source;
        Editor = editor;
        Clock = clock;
        Storage = storage;
        Dialogs = dialogs;
        Clipboard = clipboard;
        Launcher = launcher;
        Notifications = notifications;
    }

    public TempWorkspace Temp { get; }
    public string ProjectPath { get; }
    public ProjectModel Project { get; }
    public SettingsService SettingsService { get; }
    public InMemorySettingsStore SettingsStore { get; }
    public BuildDiagnosticsService Diagnostics { get; }
    public BuildWorkspaceSource Source { get; }
    public BuildWorkspaceEditorViewModel Editor { get; }
    public ManualTimeProvider Clock { get; }
    public FakeStorageService Storage { get; }
    public RecordingDialogService Dialogs { get; }
    public RecordingClipboardService Clipboard { get; }
    public RecordingShellLauncher Launcher { get; }
    public NotificationService Notifications { get; }

    public void Dispose()
    {
        Editor.Dispose();
        Temp.Dispose();
    }
}

internal static class BuildTestSupport
{
    public static async Task<BuildHarness> CreateAsync(
        string relativeSample = "samples/jobs/ceria-temperature-sweep.mocprj",
        Func<ProjectModel, ProjectModel>? mutate = null,
        bool isReadOnly = false,
        InMemorySettingsStore? store = null,
        Func<IBuildWorkspaceSource, IBuildWorkspaceSource>? wrapSource = null,
        int defaultParallelism = 4,
        Action<AppSettings>? settings = null,
        bool copyProject = true)
    {
        var temp = new TempWorkspace();
        var sourcePath = RepositoryPaths.Combine(relativeSample.Split('/'));
        var projectPath = copyProject
            ? temp.Combine("project.mocprj")
            : sourcePath;
        if (copyProject)
        {
            File.Copy(sourcePath, projectPath);
        }

        var loaded = ProjectJson.Deserialize(await File.ReadAllBytesAsync(sourcePath));
        var project = mutate is null ? loaded : mutate(loaded);
        var session = ProjectSession.CreateStandalone(
            project,
            projectPath,
            isReadOnly: isReadOnly);
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero));
        var settingsStore = store ?? new InMemorySettingsStore();
        if (settingsStore.LoadResult is not null && settings is not null)
        {
            settingsStore.LoadResult = new AppSettingsLoadResult(Apply(settings), [], false, false, null);
        }

        var settingsService = new SettingsService(settingsStore, settingsStore.LoadResult ?? AppSettingsLoadResult.Missing());
        var buildSettings = new BuildSettingsService(settingsService);
        var diagnostics = new BuildDiagnosticsService();
        var dispatcher = new InlineUiDispatcher();
        var source = new BuildWorkspaceSource(
            new Mocassin.Packages.Build.BuildPipeline(),
            new JobTemplateWorkspaceService(),
            new MslPackageInspector(),
            new PackageVerifier(),
            new MslPackageJobReader(),
            new PackageDeploymentService());
        IBuildWorkspaceSource workspaceSource = wrapSource is null ? source : wrapSource(source);
        var storage = new FakeStorageService();
        var dialogs = new RecordingDialogService();
        var clipboard = new RecordingClipboardService();
        var launcher = new RecordingShellLauncher();
        var notifications = new NotificationService(dispatcher);
        var probe = new ProjectFileProbe();
        var editor = new BuildWorkspaceEditorViewModel(
            session,
            new ShellRegionsViewModel(),
            workspaceSource,
            new ProjectModelHasher(),
            dispatcher,
            storage,
            dialogs,
            launcher,
            clipboard,
            probe,
            buildSettings,
            diagnostics,
            notifications,
            clock,
            defaultParallelism);
        return new BuildHarness(
            temp,
            projectPath,
            project,
            settingsService,
            settingsStore,
            diagnostics,
            source,
            editor,
            clock,
            storage,
            dialogs,
            clipboard,
            launcher,
            notifications);
    }

    private static AppSettings Apply(Action<AppSettings> mutate)
    {
        var settings = AppSettings.Default;
        mutate(settings);
        return settings;
    }

    public static BuildHarness CreateHarness(BuildHarness original, IBuildWorkspaceSource source)
    {
        var editor = new BuildWorkspaceEditorViewModel(
            original.Editor.Session,
            new ShellRegionsViewModel(),
            source,
            new ProjectModelHasher(),
            new InlineUiDispatcher(),
            original.Storage,
            original.Dialogs,
            original.Launcher,
            original.Clipboard,
            new ProjectFileProbe(),
            new BuildSettingsService(original.SettingsService),
            original.Diagnostics,
            original.Notifications,
            original.Clock,
            4);
        return new BuildHarness(
            original.Temp,
            original.ProjectPath,
            original.Project,
            original.SettingsService,
            original.SettingsStore,
            original.Diagnostics,
            original.Source,
            editor,
            original.Clock,
            original.Storage,
            original.Dialogs,
            original.Clipboard,
            original.Launcher,
            original.Notifications);
    }

    public static async Task RefreshPreflightAsync(BuildHarness harness)
    {
        await harness.Editor.Preflight.RefreshAsync();
    }

    public static BuildTemplateDetailViewModel RequireDetail(BuildHarness harness, Guid templateId)
    {
        Assert.True(harness.Editor.RequestSelection(templateId));
        return Assert.IsType<BuildTemplateDetailViewModel>(harness.Editor.Detail);
    }
}
