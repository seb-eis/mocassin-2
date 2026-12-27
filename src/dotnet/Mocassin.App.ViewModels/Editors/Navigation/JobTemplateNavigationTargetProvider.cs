// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Documents;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Diagnostics;

namespace Mocassin.App.ViewModels.Editors.Navigation;

/// <summary>
/// Routes jobTemplate, jobCollection, and jobConfig paths to the single job-template editor document.
/// </summary>
internal sealed class JobTemplateNavigationTargetProvider : INavigationTargetProvider
{
    private readonly IProjectWorkspace workspace;
    private readonly DocumentCollectionViewModel documents;
    private readonly IReadOnlyList<IModelEditorFactory> factories;
    private readonly IEditorPaneLayout layout;

    public JobTemplateNavigationTargetProvider(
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

    public IReadOnlyCollection<string> Domains =>
    [
        ModelEditorDomains.JobTemplate,
        ModelEditorDomains.JobCollection,
        ModelEditorDomains.JobConfig,
    ];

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
            string.Equals(candidate.Descriptor.Domain, ModelEditorDomains.JobTemplate, StringComparison.Ordinal));
        if (factory is null)
        {
            return Task.FromResult<DocumentViewModel?>(null);
        }

        var key = factory.Descriptor.KeyFor(project.Id);
        var document = documents.Find(key) as JobTemplateEditorDocumentViewModel;
        if (document is null)
        {
            var editor = factory.Create(project.Session, layout);
            document = ModelEditorDocumentViewModelFactory.Create(factory.Descriptor, editor)
                as JobTemplateEditorDocumentViewModel;
        }

        return Task.FromResult<DocumentViewModel?>(
            document?.TryNavigate(path, intent) == true ? document : null);
    }
}
