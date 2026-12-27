// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Dialogs;
using Mocassin.App.ViewModels.Diagnostics;
using Mocassin.App.ViewModels.Editors.Lattice.Preview;
using Mocassin.App.ViewModels.Editors.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;

namespace Mocassin.App.ViewModels.Editors.Parameterization;

/// <summary>
/// Creates the parameterization workspace editor from the shared explicit composition seams.
/// </summary>
internal sealed class ParameterizationWorkspaceEditorViewModelFactory : IModelEditorFactory
{
    private readonly IParameterizationWorkspaceSource source;
    private readonly IClipboardService clipboard;
    private readonly IStorageService storage;
    private readonly IDialogService dialogs;
    private readonly IUiDispatcher dispatcher;
    private readonly IProjectModelHasher hasher;
    private readonly ProblemsChannelOpener problemsChannelOpener;
    private readonly TimeProvider clock;

    /// <summary>
    /// Initializes the factory.
    /// </summary>
    public ParameterizationWorkspaceEditorViewModelFactory(
        IParameterizationWorkspaceSource source,
        IClipboardService clipboard,
        IStorageService storage,
        IDialogService dialogs,
        IUiDispatcher dispatcher,
        IProjectModelHasher hasher,
        ProblemsChannelOpener problemsChannelOpener,
        TimeProvider? clock = null)
    {
        this.source = source ?? throw new ArgumentNullException(nameof(source));
        this.clipboard = clipboard ?? throw new ArgumentNullException(nameof(clipboard));
        this.storage = storage ?? throw new ArgumentNullException(nameof(storage));
        this.dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        this.dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        this.hasher = hasher ?? throw new ArgumentNullException(nameof(hasher));
        this.problemsChannelOpener = problemsChannelOpener
            ?? throw new ArgumentNullException(nameof(problemsChannelOpener));
        this.clock = clock ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public ModelEditorDescriptor Descriptor => ModelEditorDomains.ParameterizationWorkspaceEditor;

    /// <inheritdoc />
    public ModelEditorViewModel Create(ProjectSession session, IEditorPaneLayout layout) =>
        new ParameterizationWorkspaceEditorViewModel(
            session,
            layout,
            source,
            clipboard,
            storage,
            dialogs,
            dispatcher,
            hasher,
            clock,
            problemsChannelOpener.Open);
}
