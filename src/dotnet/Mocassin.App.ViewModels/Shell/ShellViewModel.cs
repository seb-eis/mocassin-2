// SPDX-License-Identifier: MIT

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Commands;
using Mocassin.App.ViewModels.Consoles;
using Mocassin.App.ViewModels.Dialogs;
using Mocassin.App.ViewModels.Dialogs.Requests;
using Mocassin.App.ViewModels.Diagnostics;
using Mocassin.App.ViewModels.Documents;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Notifications;
using Mocassin.App.ViewModels.Projects;
using Mocassin.Packages.Projects.Templates;
using Mocassin.Core.Diagnostics;
using Mocassin.App.ViewModels.Settings;
using Mocassin.App.ViewModels.Settings.Blocks;
using Mocassin.App.ViewModels.Settings.Dialog;
using Mocassin.App.ViewModels.Viewer.Document;

namespace Mocassin.App.ViewModels.Shell;

/// <summary>
/// Root view model of the application shell.
/// </summary>
internal sealed partial class ShellViewModel : ObservableObject
{
    private readonly IShellLifetime lifetime;
    private readonly ISettingsService settings;
    private readonly SessionSettings startupSessionSnapshot;
    private readonly IConsoleService consoleService;
    private ProjectEditCoordinator? subscribedEditor;
    private ProjectSession? subscribedSession;
    private bool startupRestoreStarted;
    private readonly AsyncRelayCommand backCommand;
    private readonly AsyncRelayCommand forwardCommand;
    private readonly AsyncRelayCommand closeActiveCommand;
    private readonly AsyncRelayCommand saveProjectCommand;
    private readonly AsyncRelayCommand saveAsProjectCommand;
    private readonly AsyncRelayCommand closeProjectCommand;
    private readonly AsyncRelayCommand reloadProjectCommand;
    private readonly ShellEditCommands editCommands;
    private readonly ShellLifecycleCoordinator lifecycle;
    private readonly ShellProjectOperations projectOperations;
    private readonly IProjectSessionService sessions;
    private readonly IStorageService storage;
    private readonly IDialogService dialogs;
    private readonly IThemeApplier themeApplier;
    private readonly ShellFailureReporter failures;
    private readonly string? startupProjectPath;

    [ObservableProperty]
    private string windowTitle = "MOCASSIN";

    [ObservableProperty]
    private InspectorPanelViewModel? inspectorPanel;

    [ObservableProperty]
    private bool isPaletteOpen;

    [ObservableProperty]
    private bool isCheatSheetOpen;

    private ModelEditorDocumentViewModel? navigationDocument;
    private ViewerDocumentViewModel? viewerDocument;

    [ObservableProperty]
    private bool hasInspectorContent;

    [ObservableProperty]
    private string? readOnlyBannerText;

    /// <summary>
    /// Initializes a new shell view model.
    /// </summary>
    /// <param name="consoleService">The console service that owns the channels.</param>
    /// <param name="consoleChannels">The registered console channel providers.</param>
    /// <param name="regions">The region visibility state.</param>
    /// <param name="statusBar">The status-bar state.</param>
    /// <param name="progress">The status-bar progress state.</param>
    /// <param name="lifetime">The application lifetime used by the exit command.</param>
    /// <param name="documents">The document collection.</param>
    /// <param name="workspace">The project workspace.</param>
    /// <param name="navigation">The navigation service.</param>
    /// <param name="explorer">The project explorer.</param>
    /// <param name="commands">The command catalog.</param>
    /// <param name="menuProvider">The menu contribution provider.</param>
    /// <param name="platform">The platform used to format gestures.</param>
    /// <param name="settings">The application settings.</param>
    /// <param name="settingsDialog">The settings dialog state.</param>
    /// <param name="sessions">The project session service.</param>
    /// <param name="storage">The picker service.</param>
    /// <param name="dialogs">The dialog service.</param>
    /// <param name="notifications">The transient notification service.</param>
    /// <param name="themeApplier">The theme applier used to resolve the effective light/dark variant.</param>
    /// <param name="problemsChannelOpener">The app-local bridge that activates the Problems console channel.</param>
    /// <param name="startupProjectPath">The optional project path from the startup options.</param>
    /// <param name="probe">The project file probe used by the recent list.</param>
    public ShellViewModel(
        IConsoleService consoleService,
        IEnumerable<IConsoleChannelProvider> consoleChannels,
        ShellRegionsViewModel regions,
        StatusBarViewModel statusBar,
        ProgressService progress,
        IShellLifetime lifetime,
        DocumentCollectionViewModel documents,
        WorkspaceViewModel workspace,
        INavigationService navigation,
        ProjectExplorerViewModel explorer,
        ICommandCatalog commands,
        IMenuItemProvider menuProvider,
        GesturePlatform platform,
        ISettingsService settings,
        SettingsViewModel settingsDialog,
        IProjectSessionService sessions,
        IStorageService storage,
        IDialogService dialogs,
        INotificationService notifications,
        IThemeApplier themeApplier,
        ProblemsChannelOpener problemsChannelOpener,
        string? startupProjectPath,
        IProjectFileProbe probe)
    {
        Regions = regions;
        StatusBar = statusBar;
        Progress = progress;
        this.lifetime = lifetime;
        Documents = documents;
        Workspace = workspace;
        Navigation = navigation;
        Explorer = explorer;
        Commands = commands;
        Platform = platform;
        this.settings = settings;
        startupSessionSnapshot = settings.Current.Session;
        this.consoleService = consoleService;
        this.sessions = sessions;
        this.storage = storage;
        this.dialogs = dialogs;
        this.themeApplier = themeApplier ?? throw new ArgumentNullException(nameof(themeApplier));
        failures = new ShellFailureReporter(consoleService, notifications);
        this.startupProjectPath = startupProjectPath;
        Settings = settingsDialog;
        RecentProjects = new RecentProjectsViewModel(settings, probe, OpenProjectPathAsync);
        Console = new ConsoleViewModel(consoleService, consoleChannels);
        problemsChannelOpener.Attach(
            () =>
            {
                Regions.IsConsoleVisible = true;
                var problems = Console.Channels.FirstOrDefault(channel => channel.Id == "problems");
                if (problems is not null)
                {
                    Console.ActiveChannel = problems;
                }
            });

        editCommands = new ShellEditCommands(sessions);
        lifecycle = new ShellLifecycleCoordinator(sessions, settings, dialogs, failures, probe, lifetime);
        projectOperations = new ShellProjectOperations(
            sessions,
            settings,
            storage,
            probe,
            dialogs,
            failures,
            Navigation,
            Documents,
            lifecycle);
        backCommand = new AsyncRelayCommand(() => Navigation.GoBackAsync(), () => Navigation.CanGoBack);
        forwardCommand = new AsyncRelayCommand(() => Navigation.GoForwardAsync(), () => Navigation.CanGoForward);
        closeActiveCommand = new AsyncRelayCommand(CloseActiveAsync, () => Documents.ActiveDocument is not null);
        saveProjectCommand = new AsyncRelayCommand(
            SaveProjectAsync,
            () => sessions.ActiveSession is { IsReadOnly: false, FileLock: not null });
        saveAsProjectCommand = new AsyncRelayCommand(SaveAsProjectAsync, () => sessions.ActiveSession is not null);
        closeProjectCommand = new AsyncRelayCommand(projectOperations.CloseActiveAsync, () => sessions.ActiveSession is not null);
        reloadProjectCommand = new AsyncRelayCommand(projectOperations.ReloadActiveAsync, () => sessions.ActiveSession is not null);

        RegisterCommands(commands);
        Palette = new CommandPaletteViewModel(commands, () => IsPaletteOpen = false);
        Shortcuts = new ShortcutCheatSheetViewModel(commands, () => IsCheatSheetOpen = false);
        Menus = ShellMenuFactory.Build(menuProvider);

        documents.ActiveDocumentChanged += OnActiveDocumentChanged;
        workspace.ActiveProjectChanged += OnActiveProjectChanged;
        explorer.PropertyChanged += OnExplorerPropertyChanged;
        navigation.HistoryChanged += OnHistoryChanged;
        settings.Changed += OnSettingsChanged;
        Regions.PropertyChanged += OnRegionPropertyChanged;
        Console.PropertyChanged += OnConsolePropertyChanged;
        ApplySettings(settings.Current);

        if (settings.LoadResult.IsFatal)
        {
            consoleService.Write(
                ConsoleSeverity.Warning,
                "settings",
                settings.LoadResult.FatalMessage ?? "The settings file was rejected; defaults are active.");
        }

        foreach (var warning in settings.LoadResult.Warnings)
        {
            consoleService.Write(ConsoleSeverity.Warning, "settings", warning);
        }

        consoleService.Write(ConsoleSeverity.Information, "shell", "MOCASSIN shell started.");
        if (settings.Current.Ui.ShowWelcomeOnStart)
        {
            documents.OpenOrActivate(
                new WelcomeDocumentViewModel(
                    ShowShortcutsCommand,
                    NewProjectCommand,
                    OpenProjectCommand,
                    RecentProjects));
        }

        if (!string.IsNullOrWhiteSpace(startupProjectPath))
        {
            StartupProjectTask = OpenProjectPathAsync(startupProjectPath);
        }

        AttachActiveEditor();
        AttachActiveSession();
        UpdateActiveDocument();
        UpdateActiveProject();
    }

    /// <summary>
    /// Gets the region state.
    /// </summary>
    public ShellRegionsViewModel Regions { get; }

    /// <summary>
    /// Gets the status-bar state.
    /// </summary>
    public StatusBarViewModel StatusBar { get; }

    /// <summary>
    /// Gets the console state.
    /// </summary>
    public ConsoleViewModel Console { get; }

    /// <summary>
    /// Gets the progress state shown by the status bar.
    /// </summary>
    public ProgressService Progress { get; }

    /// <summary>
    /// Gets the document collection.
    /// </summary>
    public DocumentCollectionViewModel Documents { get; }

    /// <summary>
    /// Gets the project workspace.
    /// </summary>
    public WorkspaceViewModel Workspace { get; }

    /// <summary>
    /// Gets the navigation service.
    /// </summary>
    public INavigationService Navigation { get; }

    /// <summary>
    /// Gets the project explorer.
    /// </summary>
    public ProjectExplorerViewModel Explorer { get; }

    /// <summary>
    /// Gets the command catalog.
    /// </summary>
    public ICommandCatalog Commands { get; }

    /// <summary>
    /// Gets the command palette.
    /// </summary>
    public CommandPaletteViewModel Palette { get; }

    /// <summary>
    /// Gets the shortcut cheat sheet.
    /// </summary>
    public ShortcutCheatSheetViewModel Shortcuts { get; }

    /// <summary>
    /// Gets the menu bar model.
    /// </summary>
    public IReadOnlyList<MenuViewModel> Menus { get; }

    /// <summary>
    /// Gets the platform used to format gestures.
    /// </summary>
    public GesturePlatform Platform { get; }

    /// <summary>
    /// Gets the settings dialog state.
    /// </summary>
    public SettingsViewModel Settings { get; }

    /// <summary>
    /// Gets the recent-project list shown by the welcome document.
    /// </summary>
    public RecentProjectsViewModel RecentProjects { get; }

    /// <summary>
    /// Gets the startup project-open task. It is completed when no project was supplied.
    /// </summary>
    internal Task StartupProjectTask { get; private set; } = Task.CompletedTask;

    /// <summary>
    /// Gets the startup session-restore task. It is completed when no restore was offered.
    /// </summary>
    internal Task StartupRestoreTask { get; private set; } = Task.CompletedTask;

    /// <summary>
    /// Gets the text shown when the documents region is empty.
    /// </summary>
    public string EmptyDocumentText { get; } = "No document is open.";

    private Task externalChangeTask = Task.CompletedTask;

    /// <summary>
    /// Gets the latest activation external-change check task, for deterministic tests.
    /// </summary>
    internal Task PendingExternalChangeTask => externalChangeTask;

    /// <summary>
    /// Exits the application.
    /// </summary>
    [RelayCommand]
    private Task ExitAsync() => lifecycle.ExitAsync(StartupProjectTask);

    /// <summary>
    /// Begins the unclean-exit restore offer after the window is shown.
    /// </summary>
    internal void BeginStartupRestore()
    {
        if (startupRestoreStarted)
        {
            return;
        }

        startupRestoreStarted = true;
        StartupRestoreTask = lifecycle.RestoreSessionAsync(StartupProjectTask, startupSessionSnapshot);
    }

    /// <summary>
    /// Prompts for dirty sessions and closes them before the window closes.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><see langword="true"/> when the window may close.</returns>
    internal Task<bool> RequestCloseAsync(CancellationToken cancellationToken = default) =>
        lifecycle.RequestCloseAsync(StartupProjectTask, cancellationToken);

    /// <summary>
    /// Opens the command palette.
    /// </summary>
    [RelayCommand]
    private void ShowPalette()
    {
        Palette.Refresh();
        IsPaletteOpen = true;
        IsCheatSheetOpen = false;
    }

    /// <summary>
    /// Opens the shortcut cheat sheet.
    /// </summary>
    [RelayCommand]
    private void ShowShortcuts()
    {
        IsCheatSheetOpen = true;
        IsPaletteOpen = false;
    }

    /// <summary>
    /// Closes the shortcut cheat sheet.
    /// </summary>
    [RelayCommand]
    private void CloseShortcuts() => IsCheatSheetOpen = false;

    /// <summary>
    /// Closes the command palette.
    /// </summary>
    [RelayCommand]
    private void ClosePalette() => IsPaletteOpen = false;

    private async Task CloseActiveAsync(CancellationToken cancellationToken)
    {
        if (Documents.ActiveDocument is { } document)
        {
            await Documents.CloseAsync(document, cancellationToken);
        }
    }

    private void NextDocument() => MoveActive(1);

    private void PreviousDocument() => MoveActive(-1);

    private void MoveActive(int offset)
    {
        if (Documents.Documents.Count == 0)
        {
            return;
        }

        var current = Documents.ActiveDocument is null ? 0 : Documents.Documents.IndexOf(Documents.ActiveDocument);
        var next = (current + offset + Documents.Documents.Count) % Documents.Documents.Count;
        Documents.ActiveDocument = Documents.Documents[next];
    }

    private void OnActiveDocumentChanged(object? sender, DocumentViewModel? document)
    {
        UpdateActiveDocument();
        closeActiveCommand.NotifyCanExecuteChanged();
    }

    private void OnActiveProjectChanged(object? sender, EventArgs e)
    {
        AttachActiveEditor();
        AttachActiveSession();
        UpdateActiveDocument();
        UpdateActiveProject();
        editCommands.Attach(sessions.ActiveSession);
        NotifyProjectCommandStates();
        QueueActivationExternalChangeCheck(sessions.ActiveSession);
    }

    private void QueueActivationExternalChangeCheck(ProjectSession? session)
    {
        var previous = externalChangeTask;
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        externalChangeTask = completion.Task;
        var operation = ContinueActivationExternalChangeAsync(previous, session);
        _ = operation.ContinueWith(
            completed =>
            {
                if (completed.IsFaulted)
                {
                    completion.SetException(completed.Exception!.InnerExceptions);
                }
                else if (completed.IsCanceled)
                {
                    completion.SetCanceled();
                }
                else
                {
                    completion.SetResult(true);
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private async Task ContinueActivationExternalChangeAsync(Task previous, ProjectSession? session)
    {
        await previous.ConfigureAwait(true);
        await projectOperations.HandleActivationExternalChangeAsync(session).ConfigureAwait(true);
    }

    private void AttachActiveSession()
    {
        var session = sessions.ActiveSession;
        if (ReferenceEquals(subscribedSession, session))
        {
            return;
        }

        if (subscribedSession is not null)
        {
            subscribedSession.StateChanged -= OnActiveSessionStateChanged;
        }

        subscribedSession = session;
        if (subscribedSession is not null)
        {
            subscribedSession.StateChanged += OnActiveSessionStateChanged;
        }
    }

    private void OnActiveSessionStateChanged(object? sender, EventArgs e) => NotifyProjectCommandStates();

    private void NotifyProjectCommandStates()
    {
        saveProjectCommand.NotifyCanExecuteChanged();
        saveAsProjectCommand.NotifyCanExecuteChanged();
        closeProjectCommand.NotifyCanExecuteChanged();
        reloadProjectCommand.NotifyCanExecuteChanged();
    }

    private void AttachActiveEditor()
    {
        var editor = sessions.ActiveSession?.EditCoordinator;
        if (ReferenceEquals(subscribedEditor, editor))
        {
            return;
        }

        if (subscribedEditor is not null)
        {
            subscribedEditor.ProjectChanged -= OnActiveEditorChanged;
        }

        subscribedEditor = editor;
        if (subscribedEditor is not null)
        {
            subscribedEditor.ProjectChanged += OnActiveEditorChanged;
        }
    }

    private void OnActiveEditorChanged(object? sender, ProjectChangedEventArgs args)
    {
        UpdateActiveDocument();
        UpdateActiveProject();
    }

    private void OnExplorerPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ProjectExplorerViewModel.SelectedNode))
        {
            UpdateInspector();
        }
    }

    private void OnSettingsChanged(object? sender, AppSettings updated)
    {
        if (!suppressSettingsApply)
        {
            ApplySettings(updated);
        }

        RecentProjects.Refresh();
    }

    /// <summary>
    /// Creates a project from a template.
    /// </summary>
    [RelayCommand]
    private async Task NewProjectAsync(CancellationToken cancellationToken)
    {
        var directory = await storage.PickFolderAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(directory))
        {
            return;
        }

        var name = await dialogs.PromptAsync(
            new TextPromptRequest("New project", "Enter the project name.", Watermark: "Project name"),
            cancellationToken);
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        var template = await dialogs.ChooseAsync(
            new ChoiceDialogRequest(
                "Project template",
                "Choose the starter for the new project.",
                [
                    new DialogChoice("blank", "Blank", IsDefault: true),
                    new DialogChoice("ceria", "Ceria"),
                ]),
            cancellationToken);
        if (template.Kind != DialogResultKind.ChoiceSelected)
        {
            return;
        }

        var kind = string.Equals(template.ChoiceId, "ceria", StringComparison.Ordinal)
            ? ProjectTemplateKind.Ceria
            : ProjectTemplateKind.Blank;
        var result = await sessions.CreateAsync(kind, name, directory, cancellationToken);
        if (!result.IsSuccess)
        {
            projectOperations.ReportFailure(result);
            await dialogs.ShowErrorAsync(
                new ErrorDialogRequest(
                    "New project",
                    result.Message ?? "The project could not be created."),
                cancellationToken);
            return;
        }

        await projectOperations.ApplyResultAsync(result, cancellationToken);
    }

    /// <summary>
    /// Opens a project with the picker.
    /// </summary>
    [RelayCommand]
    private async Task OpenProjectAsync(CancellationToken cancellationToken)
    {
        var path = await storage.PickOpenProjectAsync(cancellationToken);
        if (!string.IsNullOrWhiteSpace(path))
        {
            await OpenProjectPathAsync(path);
        }
    }

    internal async Task OpenProjectPathAsync(string path)
    {
        var previousSession = sessions.ActiveSession;
        var result = await projectOperations.OpenAsync(path).ConfigureAwait(true);
        UpdateActiveProject();
        if (result.IsSuccess
            && result.Session is { } session
            && ReferenceEquals(previousSession, session))
        {
            QueueActivationExternalChangeCheck(session);
        }
    }

    private async Task SaveProjectAsync()
    {
        if (sessions.ActiveSession is not { } session)
        {
            return;
        }

        if (!await projectOperations.ConfirmBeforeSaveAsync(session).ConfigureAwait(true))
        {
            return;
        }

        await projectOperations.ApplyResultAsync(await sessions.SaveAsync(session), CancellationToken.None)
            .ConfigureAwait(true);
    }

    private async Task SaveAsProjectAsync()
    {
        if (sessions.ActiveSession is not { } session)
        {
            return;
        }

        var path = await storage.PickSaveProjectAsync(session.Name + ".mocprj");
        if (!string.IsNullOrWhiteSpace(path))
        {
            await projectOperations.SaveAsAsync(session, path, CancellationToken.None).ConfigureAwait(true);
        }
    }

    private void OnHistoryChanged(object? sender, EventArgs e)
    {
        backCommand.NotifyCanExecuteChanged();
        forwardCommand.NotifyCanExecuteChanged();
    }

    private async void OnEditorNavigationRequested(object? sender, ModelPath path) =>
        await Navigation.NavigateToAsync(path, NavigationIntent.Activate);

    private async void OnViewerNavigationRequested(object? sender, ModelPath path)
    {
        var intent = string.IsNullOrWhiteSpace(path.Property)
            ? NavigationIntent.SelectObject
            : NavigationIntent.FocusProperty;
        await Navigation.NavigateToAsync(path, intent);
    }

    private void OnViewerSelectionChanged(object? sender, EventArgs args) => UpdateInspector();

    private void UpdateActiveDocument()
    {
        var active = Documents.ActiveDocument;
        if (navigationDocument is not null)
        {
            navigationDocument.NavigationRequested -= OnEditorNavigationRequested;
            navigationDocument = null;
        }

        if (viewerDocument is not null)
        {
            viewerDocument.NavigationRequested -= OnViewerNavigationRequested;
            viewerDocument.SelectionChanged -= OnViewerSelectionChanged;
            viewerDocument = null;
        }

        if (active is ModelEditorDocumentViewModel editorDocument)
        {
            editorDocument.NavigationRequested += OnEditorNavigationRequested;
            navigationDocument = editorDocument;
        }
        else if (active is ViewerDocumentViewModel openViewer)
        {
            openViewer.NavigationRequested += OnViewerNavigationRequested;
            openViewer.SelectionChanged += OnViewerSelectionChanged;
            viewerDocument = openViewer;
        }

        StatusBar.SetActiveDocument(active?.Title);
        var isWelcome = active is not null
            && string.Equals(active.Key.Kind, DocumentKinds.Welcome, StringComparison.Ordinal);
        var dirtyMarker = Workspace.ActiveProject?.IsDirty == true ? "* " : string.Empty;
        WindowTitle = active is null || isWelcome
            ? $"{dirtyMarker}MOCASSIN"
            : $"{dirtyMarker}{active.Title} — MOCASSIN";

        UpdateInspector();

        if (active?.Key.ScopeId is { } projectId)
        {
            var project = Workspace.Find(projectId);
            if (project is not null)
            {
                project.LastDocumentKey = active.Key;
                project.LastDocumentTitle = active.Title;
            }
        }
    }

    private void UpdateInspector()
    {
        var active = Documents.ActiveDocument;
        object? documentContent = null;
        if (active is IInspectorContributor contributor)
        {
            documentContent = contributor.CreateInspector(
                new InspectorSelection(
                    active.Key,
                    active.Key.ScopeId,
                    [],
                    active.Key.Kind.Split('.')[0]));
        }

        InspectorExplorerHelpViewModel? explorerHelp = null;
        if (Explorer.SelectedNode is { } node)
        {
            explorerHelp = new InspectorExplorerHelpViewModel(
                node.Label,
                string.IsNullOrWhiteSpace(node.HelpText)
                    ? "Select this item to inspect or open its document."
                    : node.HelpText!,
                node.Path is null ? null : "Double-click or press Enter to open.");
        }

        InspectorPanel = explorerHelp is null && documentContent is null
            ? null
            : new InspectorPanelViewModel(explorerHelp, documentContent);
        HasInspectorContent = InspectorPanel is not null;
    }

    private void UpdateActiveProject()
    {
        var project = Workspace.ActiveProject;
        var recovery = sessions.ActiveSession?.PendingRecovery is not null
            ? " — Recovery available"
            : string.Empty;
        StatusBar.SetProject(
            project is null
                ? "No project"
                : $"{project.Name} — {project.Path}{(project.IsReadOnly ? " (read-only)" : string.Empty)}"
                + (project.IsDirty ? " — Unsaved changes" : " — Saved")
                + recovery);
        ReadOnlyBannerText = project?.IsReadOnly == true
            ? $"This project is open read-only. Lock: {project.LockPath ?? "held by another session"}."
            : null;
        if (project?.LastDocumentKey is { } key)
        {
            _ = Navigation.ActivateAsync(key);
        }
    }
}
