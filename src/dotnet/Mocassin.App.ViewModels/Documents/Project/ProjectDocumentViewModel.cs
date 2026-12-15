// SPDX-License-Identifier: MIT

using System.ComponentModel;
using Mocassin.App.ViewModels.Editing;

namespace Mocassin.App.ViewModels.Documents.Project;

/// <summary>
/// Shared base for project-scoped documents: owns the coordinator subscription that keeps the tab dirty marker
/// synchronized with every project change, including save and document replacement.
/// </summary>
internal abstract class ProjectDocumentViewModel : DocumentViewModel, IDisposable
{
    private bool disposed;

    /// <summary>
    /// Initializes a project document.
    /// </summary>
    /// <param name="key">The stable document key.</param>
    /// <param name="coordinator">The project edit coordinator.</param>
    protected ProjectDocumentViewModel(DocumentKey key, ProjectEditCoordinator coordinator)
        : base(key)
    {
        Coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        Coordinator.ProjectChanged += OnCoordinatorProjectChanged;
        Coordinator.PropertyChanged += OnCoordinatorPropertyChanged;
    }

    /// <summary>
    /// Gets the project edit coordinator.
    /// </summary>
    protected ProjectEditCoordinator Coordinator { get; }

    /// <inheritdoc />
    public override bool IsDirty => Coordinator.IsDirty;

    /// <inheritdoc />
    public override Task OnClosingAsync(CancellationToken cancellationToken = default)
    {
        Dispose();
        return Task.CompletedTask;
    }

    /// <summary>
    /// Releases document resources and subscriptions.
    /// </summary>
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        Coordinator.ProjectChanged -= OnCoordinatorProjectChanged;
        Coordinator.PropertyChanged -= OnCoordinatorPropertyChanged;
        OnDisposed();
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Called once after the shared coordinator subscriptions are removed.
    /// </summary>
    protected virtual void OnDisposed()
    {
    }

    /// <summary>
    /// Handles one coordinator project change; derived documents override to refresh their content.
    /// </summary>
    /// <param name="args">The change event arguments.</param>
    protected virtual void OnProjectChanged(ProjectChangedEventArgs args)
    {
    }

    private void OnCoordinatorProjectChanged(object? sender, ProjectChangedEventArgs args)
    {
        OnProjectChanged(args);
        OnPropertyChanged(nameof(IsDirty));
    }

    private void OnCoordinatorPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ProjectEditCoordinator.IsDirty))
        {
            OnPropertyChanged(nameof(IsDirty));
        }
    }
}
