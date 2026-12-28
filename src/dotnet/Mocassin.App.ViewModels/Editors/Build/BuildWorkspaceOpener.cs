// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Documents;
using Mocassin.App.ViewModels.Editors.Navigation;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Diagnostics;

namespace Mocassin.App.ViewModels.Editors.Build;

/// <summary>
/// Creates/activates the Build workspace through the registered editor factory and document collection.
/// </summary>
internal sealed class BuildWorkspaceOpener : IBuildWorkspaceOpener
{
    private readonly IProjectWorkspace workspace;
    private readonly DocumentCollectionViewModel documents;
    private readonly BuildWorkspaceEditorViewModelFactory factory;
    private readonly IEditorPaneLayout layout;

    /// <summary>
    /// Initializes the opener with the concrete Build workspace factory (avoiding a factory/shortcut cycle).
    /// </summary>
    public BuildWorkspaceOpener(
        IProjectWorkspace workspace,
        DocumentCollectionViewModel documents,
        BuildWorkspaceEditorViewModelFactory factory,
        IEditorPaneLayout layout)
    {
        this.workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
        this.documents = documents ?? throw new ArgumentNullException(nameof(documents));
        this.factory = factory ?? throw new ArgumentNullException(nameof(factory));
        this.layout = layout ?? throw new ArgumentNullException(nameof(layout));
    }

    /// <inheritdoc />
    public Task<BuildWorkspaceEditorViewModel?> OpenAsync(
        BuildWorkspaceOpenRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var project = workspace.ActiveProject;
        if (project is null)
        {
            return Task.FromResult<BuildWorkspaceEditorViewModel?>(null);
        }

        var key = factory.Descriptor.KeyFor(project.Id);
        var existing = documents.Find(key) as BuildWorkspaceDocumentViewModel;
        var created = existing is null;
        BuildWorkspaceDocumentViewModel document;
        if (existing is null)
        {
            var editor = factory.Create(project.Session, layout);
            document = ModelEditorDocumentViewModelFactory.Create(factory.Descriptor, editor)
                as BuildWorkspaceDocumentViewModel
                ?? new BuildWorkspaceDocumentViewModel(factory.Descriptor, editor);
        }
        else
        {
            document = existing;
        }

        documents.OpenOrActivate(document);
        var workspaceEditor = document.Build;
        if (request is not null)
        {
            if (request.SelectProjectDefaults)
            {
                workspaceEditor.SelectProjectDefaults();
            }
            else if (request.TemplateId is { } templateId)
            {
                workspaceEditor.SelectTemplate(templateId);
            }

            if (request.OpenNewTemplateForm)
            {
                workspaceEditor.OpenNewTemplateForm(
                    request.PrefillJobTemplateId,
                    request.PrefillParameterizationId);
            }

            if (request.Section is { } section)
            {
                workspaceEditor.SelectSection(section);
            }
            else if (request.OpenBuildSection)
            {
                workspaceEditor.SelectSection(BuildWorkspaceSection.Build);
            }

            if (!string.IsNullOrWhiteSpace(request.FocusProperty))
            {
                workspaceEditor.TryNavigate(
                    new ModelPath(
                        ModelEditorDomains.BuildTemplate,
                        request.TemplateId ?? Guid.Empty,
                        request.FocusProperty),
                    NavigationIntent.FocusProperty);
            }
        }

        return Task.FromResult<BuildWorkspaceEditorViewModel?>(workspaceEditor);
    }
}
