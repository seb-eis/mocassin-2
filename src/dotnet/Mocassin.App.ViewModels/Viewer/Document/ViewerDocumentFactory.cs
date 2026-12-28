// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Consoles;
using Mocassin.App.ViewModels.Dialogs;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Settings;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.ViewModels.Viewer.Export;
using Mocassin.App.ViewModels.Viewer.Scene;
using Mocassin.App.ViewModels.Viewer.Settings;

namespace Mocassin.App.ViewModels.Viewer.Document;

/// <summary>
/// Creates project-scoped full-viewer documents and their per-instance state.
/// </summary>
internal sealed class ViewerDocumentFactory
{
    private readonly ViewerSceneService sceneService;
    private readonly IProjectObjectSelection selectionBus;
    private readonly IStorageService storage;
    private readonly IClipboardService clipboard;
    private readonly IConsoleService console;
    private readonly ISettingsService? settingsService;
    private readonly IUiDispatcher? dispatcher;
    private readonly TimeProvider? timeProvider;
    private readonly IViewerFrameCapture? frameCapture;

    /// <summary>
    /// Initializes the viewer document factory.
    /// </summary>
    public ViewerDocumentFactory(
        ViewerSceneService sceneService,
        IProjectObjectSelection selectionBus,
        IStorageService storage,
        IClipboardService clipboard,
        IConsoleService console,
        ISettingsService? settingsService = null,
        IUiDispatcher? dispatcher = null,
        TimeProvider? timeProvider = null,
        IViewerFrameCapture? frameCapture = null)
    {
        this.sceneService = sceneService ?? throw new ArgumentNullException(nameof(sceneService));
        this.selectionBus = selectionBus ?? throw new ArgumentNullException(nameof(selectionBus));
        this.storage = storage ?? throw new ArgumentNullException(nameof(storage));
        this.clipboard = clipboard ?? throw new ArgumentNullException(nameof(clipboard));
        this.console = console ?? throw new ArgumentNullException(nameof(console));
        this.settingsService = settingsService;
        this.dispatcher = dispatcher;
        this.timeProvider = timeProvider;
        this.frameCapture = frameCapture;
    }

    /// <summary>
    /// Creates one viewer document for a project workspace entry.
    /// </summary>
    public ViewerDocumentViewModel Create(ProjectWorkspaceEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var viewer = new ViewerInstanceViewModel(
            sceneService,
            new SoftwareViewerRenderSession(),
            selectionBus);
        var writer = new ViewSettingsWriter(
            entry.Session.EditCoordinator,
            timeProvider,
            dispatcher);
        return new ViewerDocumentViewModel(
            entry,
            viewer,
            writer,
            selectionBus,
            storage,
            clipboard,
            console,
            settingsService,
            frameCapture);
    }
}
