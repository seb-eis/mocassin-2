// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Diagnostics;
using Mocassin.App.ViewModels.Dialogs;
using Mocassin.App.ViewModels.Editors.Lattice.Preview;
using Mocassin.App.ViewModels.Editors.Navigation;
using Mocassin.App.ViewModels.Notifications;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Settings.Build;
using Mocassin.App.ViewModels.Shell;

namespace Mocassin.App.ViewModels.Editors.Build;

/// <summary>
/// Creates the Build workspace editor from the explicit composition seams.
/// </summary>
internal sealed class BuildWorkspaceEditorViewModelFactory : IModelEditorFactory
{
    private readonly IBuildWorkspaceSource source;
    private readonly IProjectModelHasher modelHasher;
    private readonly IUiDispatcher dispatcher;
    private readonly IStorageService storage;
    private readonly IDialogService dialogs;
    private readonly IShellLauncher launcher;
    private readonly IClipboardService clipboard;
    private readonly IProjectFileProbe probe;
    private readonly IBuildSettingsService buildSettings;
    private readonly IBuildDiagnosticsService buildDiagnostics;
    private readonly INotificationService notifications;
    private readonly ProblemsChannelOpener problemsChannelOpener;
    private readonly TimeProvider timeProvider;
    private readonly int defaultParallelism;

    /// <summary>
    /// Initializes the factory.
    /// </summary>
    public BuildWorkspaceEditorViewModelFactory(
        IBuildWorkspaceSource source,
        IProjectModelHasher modelHasher,
        IUiDispatcher dispatcher,
        IStorageService storage,
        IDialogService dialogs,
        IShellLauncher launcher,
        IClipboardService clipboard,
        IProjectFileProbe probe,
        IBuildSettingsService buildSettings,
        IBuildDiagnosticsService buildDiagnostics,
        INotificationService notifications,
        ProblemsChannelOpener problemsChannelOpener,
        TimeProvider? timeProvider = null,
        int defaultParallelism = 1)
    {
        this.source = source ?? throw new ArgumentNullException(nameof(source));
        this.modelHasher = modelHasher ?? throw new ArgumentNullException(nameof(modelHasher));
        this.dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        this.storage = storage ?? throw new ArgumentNullException(nameof(storage));
        this.dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        this.launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        this.clipboard = clipboard ?? throw new ArgumentNullException(nameof(clipboard));
        this.probe = probe ?? throw new ArgumentNullException(nameof(probe));
        this.buildSettings = buildSettings ?? throw new ArgumentNullException(nameof(buildSettings));
        this.buildDiagnostics = buildDiagnostics ?? throw new ArgumentNullException(nameof(buildDiagnostics));
        this.notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));
        this.problemsChannelOpener = problemsChannelOpener
            ?? throw new ArgumentNullException(nameof(problemsChannelOpener));
        this.timeProvider = timeProvider ?? TimeProvider.System;
        this.defaultParallelism = defaultParallelism;
    }

    /// <inheritdoc />
    public ModelEditorDescriptor Descriptor => ModelEditorDomains.BuildWorkspaceEditor;

    /// <inheritdoc />
    public ModelEditorViewModel Create(ProjectSession session, IEditorPaneLayout layout) =>
        new BuildWorkspaceEditorViewModel(
            session,
            layout,
            source,
            modelHasher,
            dispatcher,
            storage,
            dialogs,
            launcher,
            clipboard,
            probe,
            buildSettings,
            buildDiagnostics,
            notifications,
            timeProvider,
            defaultParallelism,
            problemsChannelOpener.Open);
}
