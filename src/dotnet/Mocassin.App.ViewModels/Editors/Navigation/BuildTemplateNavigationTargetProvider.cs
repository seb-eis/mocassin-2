// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Documents;
using Mocassin.App.ViewModels.Editors.Build;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Diagnostics;

namespace Mocassin.App.ViewModels.Editors.Navigation;

/// <summary>
/// Routes buildTemplate paths to the single Build workspace document, including the activation contract.
/// </summary>
internal sealed class BuildTemplateNavigationTargetProvider : INavigationTargetProvider
{
    private readonly IProjectWorkspace workspace;
    private readonly DocumentCollectionViewModel documents;
    private readonly IReadOnlyList<IModelEditorFactory> factories;
    private readonly IEditorPaneLayout layout;

    public BuildTemplateNavigationTargetProvider(
        IProjectWorkspace workspace,
        DocumentCollectionViewModel documents,
        IEnumerable<IModelEditorFactory> factories,
        IEditorPaneLayout layout)
    {
        this.workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
        this.documents = documents ?? throw new ArgumentNullException(nameof(documents));
        this.factories = (factories ?? throw new ArgumentNullException(nameof(factories))).ToList();
        this.layout = layout ?? throw new ArgumentNullException(nameof(layout));
    }

    public Guid? ProjectScopeId => null;

    public IReadOnlyCollection<string> Domains => [ModelEditorDomains.BuildTemplate];

    public Task<DocumentViewModel?> CreateAsync(
        ModelPath path,
        NavigationIntent intent,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(path);
        var project = workspace.ActiveProject;
        if (project is null)
        {
            return Task.FromResult<DocumentViewModel?>(null);
        }

        var factory = factories.FirstOrDefault(candidate =>
            string.Equals(candidate.Descriptor.Domain, ModelEditorDomains.BuildTemplate, StringComparison.Ordinal));
        if (factory is null)
        {
            return Task.FromResult<DocumentViewModel?>(null);
        }

        var key = factory.Descriptor.KeyFor(project.Id);
        var document = documents.Find(key) as BuildWorkspaceDocumentViewModel;
        if (document is null)
        {
            var editor = factory.Create(project.Session, layout);
            document = ModelEditorDocumentViewModelFactory.Create(factory.Descriptor, editor)
                as BuildWorkspaceDocumentViewModel
                ?? new BuildWorkspaceDocumentViewModel(factory.Descriptor, editor);
        }

        return Task.FromResult<DocumentViewModel?>(
            document.TryNavigate(path, intent) ? document : null);
    }
}
