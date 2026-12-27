// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Documents;
using Mocassin.App.ViewModels.Editors.Simulations;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Diagnostics;

namespace Mocassin.App.ViewModels.Editors.Navigation;

/// <summary>
/// Routes the project-level <c>model/Guid.Empty/simulations</c> diagnostic (<c>SIM039</c>) to the simulation
/// editor document. Other <c>model</c> paths have no target.
/// </summary>
internal sealed class SimulationProjectNavigationTargetProvider : INavigationTargetProvider
{
    private readonly IProjectWorkspace workspace;
    private readonly DocumentCollectionViewModel documents;
    private readonly IReadOnlyList<IModelEditorFactory> factories;
    private readonly IEditorPaneLayout layout;

    /// <summary>
    /// Initializes the provider.
    /// </summary>
    public SimulationProjectNavigationTargetProvider(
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

    /// <inheritdoc />
    public Guid? ProjectScopeId => null;

    /// <inheritdoc />
    public IReadOnlyCollection<string> Domains => [ModelEditorDomains.Model];

    /// <inheritdoc />
    public Task<DocumentViewModel?> CreateAsync(
        ModelPath path,
        NavigationIntent intent,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(path);
        if (!string.Equals(path.Domain, ModelEditorDomains.Model, StringComparison.Ordinal)
            || path.ObjectId != Guid.Empty
            || !string.Equals(path.Property, "simulations", StringComparison.Ordinal))
        {
            return Task.FromResult<DocumentViewModel?>(null);
        }

        var project = workspace.ActiveProject;
        if (project is null)
        {
            return Task.FromResult<DocumentViewModel?>(null);
        }

        var factory = factories.FirstOrDefault(candidate =>
            string.Equals(candidate.Descriptor.Domain, ModelEditorDomains.Simulation, StringComparison.Ordinal));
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

        if (document.Editor is SimulationEditorViewModel simulationEditor)
        {
            simulationEditor.NavigateToProjectSimulationsNote();
        }

        return Task.FromResult<DocumentViewModel?>(document);
    }
}
