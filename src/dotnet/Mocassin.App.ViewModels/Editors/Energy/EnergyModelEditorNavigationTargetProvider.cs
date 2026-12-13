// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Documents;
using Mocassin.App.ViewModels.Editors.Navigation;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;

namespace Mocassin.App.ViewModels.Editors.Energy;

/// <summary>
/// The energy navigation provider. The 25A1 domains include <c>interactionFilter</c>, which is not a descriptor
/// domain; the provider maps it to the stable or unstable document by the filter's centre site. The 25A2
/// <c>siteEnergySet</c>/<c>siteEnergyEntry</c> mappings are reserved for that slice.
/// </summary>
internal sealed class EnergyModelEditorNavigationTargetProvider : INavigationTargetProvider
{
    private readonly IProjectWorkspace workspace;
    private readonly DocumentCollectionViewModel documents;
    private readonly IReadOnlyList<IModelEditorFactory> factories;
    private readonly IEditorPaneLayout layout;

    /// <summary>
    /// Initializes the energy navigation provider.
    /// </summary>
    /// <param name="workspace">The project workspace.</param>
    /// <param name="documents">The open documents.</param>
    /// <param name="factories">The registered editor factories.</param>
    /// <param name="layout">The shell-owned editor pane layout.</param>
    public EnergyModelEditorNavigationTargetProvider(
        IProjectWorkspace workspace,
        DocumentCollectionViewModel documents,
        IEnumerable<IModelEditorFactory> factories,
        IEditorPaneLayout layout)
    {
        this.workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
        this.documents = documents ?? throw new ArgumentNullException(nameof(documents));
        this.factories = factories?.ToList() ?? throw new ArgumentNullException(nameof(factories));
        this.layout = layout ?? throw new ArgumentNullException(nameof(layout));
    }

    /// <inheritdoc />
    public Guid? ProjectScopeId => null;

    /// <inheritdoc />
    public IReadOnlyCollection<string> Domains =>
    [
        ModelEditorDomains.StableEnvironment,
        ModelEditorDomains.UnstableEnvironment,
        ModelEditorDomains.InteractionFilter,
        ModelEditorDomains.Cluster,
        ModelEditorDomains.SiteEnergySet,
        ModelEditorDomains.SiteEnergyEntry,
    ];

    /// <inheritdoc />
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

        var descriptor = ResolveDescriptor(project, path);
        if (descriptor is null)
        {
            return Task.FromResult<DocumentViewModel?>(null);
        }

        var factory = factories.FirstOrDefault(candidate =>
            string.Equals(candidate.Descriptor.Domain, descriptor.Domain, StringComparison.Ordinal));
        if (factory is null)
        {
            return Task.FromResult<DocumentViewModel?>(null);
        }

        var key = factory.Descriptor.KeyFor(project.Id);
        var document = documents.Find(key) as ModelEditorDocumentViewModel;
        if (document is null)
        {
            var editor = factory.Create(project.Session, layout);
            document = ModelEditorDocumentViewModelFactory.Create(factory.Descriptor, editor);
        }

        return Task.FromResult<DocumentViewModel?>(
            document.TryNavigate(path, intent) ? document : null);
    }

    /// <summary>
    /// Maps a model-path domain to the descriptor that owns the document.
    /// </summary>
    /// <param name="project">The active project entry.</param>
    /// <param name="path">The navigation path.</param>
    /// <returns>The descriptor, or null when the domain is unknown.</returns>
    internal static ModelEditorDescriptor? ResolveDescriptor(ProjectWorkspaceEntry project, ModelPath path)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(path);
        return path.Domain switch
        {
            ModelEditorDomains.StableEnvironment => ModelEditorDomains.StableEnvironmentEditor,
            ModelEditorDomains.UnstableEnvironment => ModelEditorDomains.UnstableEnvironmentsEditor,
            ModelEditorDomains.InteractionFilter => ResolveFilterDescriptor(project, path),
            ModelEditorDomains.Cluster => ModelEditorDomains.ClustersEditor,
            ModelEditorDomains.SiteEnergySet => ModelEditorDomains.SiteEnergiesEditor,
            ModelEditorDomains.SiteEnergyEntry => ModelEditorDomains.SiteEnergiesEditor,
            _ => null,
        };
    }

    private static ModelEditorDescriptor ResolveFilterDescriptor(ProjectWorkspaceEntry project, ModelPath path)
    {
        var siteId = CellSiteId.Create(path.ObjectId);
        return project.Project.FindEnvironment(siteId) is not null
            ? ModelEditorDomains.UnstableEnvironmentsEditor
            : ModelEditorDomains.StableEnvironmentEditor;
    }
}
