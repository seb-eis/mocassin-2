// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Documents;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Rendering.Scenes;

namespace Mocassin.App.ViewModels.Viewer.Document;

/// <summary>
/// Opens or activates the full viewer and applies "Show in 3D" selections.
/// </summary>
internal sealed class ViewerNavigationTargetProvider : INavigationTargetProvider
{
    private readonly IProjectWorkspace workspace;
    private readonly DocumentCollectionViewModel documents;
    private readonly ViewerDocumentFactory factory;

    /// <summary>
    /// Initializes the viewer navigation provider.
    /// </summary>
    public ViewerNavigationTargetProvider(
        IProjectWorkspace workspace,
        DocumentCollectionViewModel documents,
        ViewerDocumentFactory factory)
    {
        this.workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
        this.documents = documents ?? throw new ArgumentNullException(nameof(documents));
        this.factory = factory ?? throw new ArgumentNullException(nameof(factory));
    }

    /// <inheritdoc />
    public Guid? ProjectScopeId => null;

    /// <inheritdoc />
    public IReadOnlyCollection<string> Domains => ["viewer"];

    /// <inheritdoc />
    public async Task<DocumentViewModel?> CreateAsync(
        ModelPath path,
        NavigationIntent intent,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(path);
        if (workspace.ActiveProject is not { } entry)
        {
            return null;
        }

        var key = new DocumentKey(DocumentKinds.ModelViewer, entry.Id);
        var document = documents.Find(key) as ViewerDocumentViewModel ?? factory.Create(entry);
        var (tag, stale) = ResolveSelection(entry, path);
        await document.SelectTagAsync(tag, cancellationToken).ConfigureAwait(true);
        if (stale)
        {
            document.ReportStaleSelection(path.Domain, path.ObjectId);
        }

        return document;
    }

    private static (SceneTag? Tag, bool Stale) ResolveSelection(ProjectWorkspaceEntry entry, ModelPath path)
    {
        if (path.ObjectId == Guid.Empty || path.ObjectId == entry.Id ||
            string.IsNullOrWhiteSpace(path.Property) ||
            string.Equals(path.Property, "viewer", StringComparison.Ordinal))
        {
            return (null, false);
        }

        var domain = path.Property;
        var id = path.ObjectId;
        var project = entry.Project;
        var exists = domain switch
        {
            "cellSite" => project.Find(new CellSiteId(id)) is not null,
            "cluster" => project.FindCluster(new ClusterId(id)) is not null,
            "kineticTransition" => project.Find(new KineticTransitionId(id)) is not null,
            "metropolisTransition" => project.Find(new MetropolisTransitionId(id)) is not null,
            "doping" => project.Find(new DopingId(id)) is not null,
            "pair" => project.Find(new CellSiteId(id)) is not null,
            "cellDummyPosition" => true,
            _ => false,
        };
        if (!exists)
        {
            return (null, true);
        }

        return (new SceneTag(domain, id), false);
    }
}
