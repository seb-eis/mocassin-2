// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Diagnostics;
using Mocassin.App.ViewModels.Editors.Lattice.Preview;
using Mocassin.App.ViewModels.Editors.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;

namespace Mocassin.App.ViewModels.Editors.JobTemplates;

internal sealed class JobTemplateEditorViewModelFactory : IModelEditorFactory
{
    private readonly IJobTemplatePreviewSource source;
    private readonly IProjectModelHasher modelHasher;
    private readonly IUiDispatcher dispatcher;
    private readonly IBuildTemplateShortcut buildShortcut;
    private readonly ProblemsChannelOpener problemsChannelOpener;
    private readonly TimeProvider timeProvider;

    public JobTemplateEditorViewModelFactory(
        IJobTemplatePreviewSource source,
        IProjectModelHasher modelHasher,
        IUiDispatcher dispatcher,
        IBuildTemplateShortcut buildShortcut,
        ProblemsChannelOpener problemsChannelOpener,
        TimeProvider? timeProvider = null)
    {
        this.source = source ?? throw new ArgumentNullException(nameof(source));
        this.modelHasher = modelHasher ?? throw new ArgumentNullException(nameof(modelHasher));
        this.dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        this.buildShortcut = buildShortcut ?? throw new ArgumentNullException(nameof(buildShortcut));
        this.problemsChannelOpener = problemsChannelOpener
            ?? throw new ArgumentNullException(nameof(problemsChannelOpener));
        this.timeProvider = timeProvider ?? TimeProvider.System;
    }

    public ModelEditorDescriptor Descriptor => ModelEditorDomains.JobTemplatesEditor;

    public ModelEditorViewModel Create(ProjectSession session, IEditorPaneLayout layout) =>
        new JobTemplateEditorViewModel(
            session,
            layout,
            source,
            modelHasher,
            dispatcher,
            timeProvider,
            buildShortcut,
            problemsChannelOpener.Open);
}
