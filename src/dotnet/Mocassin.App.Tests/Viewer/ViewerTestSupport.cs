// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Consoles;
using Mocassin.App.ViewModels.Viewer.Settings;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Viewer;
using Mocassin.App.ViewModels.Viewer.Document;
using Mocassin.App.ViewModels.Viewer.Scene;
using Mocassin.Packages.Visualization;

namespace Mocassin.App.Tests.Viewer;

/// <summary>
/// Shared real-service helpers for viewer scene, selection, host, and export tests.
/// </summary>
internal static class ViewerTestSupport
{
    public static ViewerSceneService CreateSceneService() =>
        new(new ViewerSceneBuilder(new ViewerModelService()));

    public static ViewerSceneRequest ProjectRequest(
        ProjectWorkspaceEntry entry,
        ViewerScenePresentation? presentation = null,
        Guid? templateId = null,
        ViewerOccupancyRequest? occupancy = null)
    {
        var template = templateId is { } id
            ? entry.Project.Parameterizations.FirstOrDefault(candidate => candidate.Id.Value == id)
            : entry.Project.Parameterizations.FirstOrDefault();
        var overlay = new ViewerEnergyOverlayOptions(
            template is not null,
            template?.Id.Value,
            template?.Name);
        var effective = presentation ?? (ViewerScenePresentation.Embedded with
        {
            ShowTransitions = true,
            ShowPairs = true,
            ShowClusters = true,
            Overlay = overlay,
            RenderBox = entry.Project.ViewSettings.RenderBox,
            StyleOverrides = ViewerStyleResolver.FromProject(entry.Project),
        });
        return new ViewerSceneRequest(
            new ProjectSceneSource(
                entry.Project,
                occupancy ?? new ViewerOccupancyRequest.Default(),
                templateId ?? template?.Id.Value,
                overlay),
            effective);
    }

    public static ViewerInstanceViewModel CreateLoadedInstance(
        ProjectWorkspaceEntry entry,
        ViewerSceneRequest? request = null,
        IProjectObjectSelection? selection = null)
    {
        var instance = new ViewerInstanceViewModel(
            CreateSceneService(),
            new SoftwareViewerRenderSession(),
            selection ?? new ProjectObjectSelection());
        instance.LoadNow(request ?? ProjectRequest(entry));
        return instance;
    }

    public static ViewerDocumentViewModel CreateDocument(
        ProjectWorkspaceEntry entry,
        Mocassin.App.ViewModels.Dialogs.IStorageService? storage = null,
        IViewerRenderSession? renderSession = null,
        Mocassin.App.ViewModels.Viewer.Export.IViewerFrameCapture? capture = null,
        Mocassin.App.ViewModels.Consoles.IConsoleService? console = null)
    {
        var selection = new ProjectObjectSelection();
        var service = CreateSceneService();
        var viewer = new ViewerInstanceViewModel(
            service,
            renderSession ?? new SoftwareViewerRenderSession(),
            selection);
        var writer = new Mocassin.App.ViewModels.Viewer.Settings.ViewSettingsWriter(entry.Session.EditCoordinator);
        return new ViewerDocumentViewModel(
            entry,
            viewer,
            writer,
            selection,
            storage ?? new FakeStorageService { SavePath = "/tmp/summary.json", SaveImagePath = "/tmp/viewer.png" },
            new RecordingClipboardService(),
            console ?? new ConsoleService(new InlineUiDispatcher(), TimeProvider.System),
            settingsService: null,
            frameCapture: capture);
    }
}

internal sealed class RecordingNavigationService : Mocassin.App.ViewModels.Navigation.INavigationService
{
    public bool CanGoBack => false;
    public bool CanGoForward => false;
    public event EventHandler? HistoryChanged { add { } remove { } }
    public Task OpenDocumentAsync(Mocassin.App.ViewModels.Documents.DocumentViewModel document, CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task<bool> ActivateAsync(Mocassin.App.ViewModels.Documents.DocumentKey key, CancellationToken cancellationToken = default) => Task.FromResult(false);
    public Task<bool> NavigateToAsync(Mocassin.Core.Diagnostics.ModelPath path, Mocassin.App.ViewModels.Navigation.NavigationIntent intent, CancellationToken cancellationToken = default) => Task.FromResult(false);
    public Task GoBackAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task GoForwardAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}
