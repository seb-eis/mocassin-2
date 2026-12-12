// SPDX-License-Identifier: MIT

using Mocassin.Core.Project;
using Mocassin.Packages.Transitions;

namespace Mocassin.App.ViewModels.Editors.Transitions.Preview;

/// <summary>
/// Owns the per-document compiler-preview cache. One successful preview is cached per immutable project
/// reference; edit/undo/redo/replace invalidates it, while Saved keeps the same reference.
/// </summary>
internal sealed class TransitionCompilePreviewController
{
    private readonly ITransitionRulePreviewSource source;
    private readonly object gate = new();
    private Project? cachedProject;
    private TransitionRulePreview? cachedPreview;
    private bool isStale;

    /// <summary>
    /// Initializes the controller.
    /// </summary>
    /// <param name="source">The app-internal preview source.</param>
    public TransitionCompilePreviewController(ITransitionRulePreviewSource source)
    {
        this.source = source ?? throw new ArgumentNullException(nameof(source));
    }

    /// <summary>Gets a value indicating whether a previous reference was invalidated.</summary>
    public bool IsStale => isStale;

    /// <summary>
    /// Gets a cached preview for the same project reference, or creates and caches one.
    /// </summary>
    /// <param name="project">The immutable project snapshot.</param>
    /// <param name="cancellationToken">The caller-owned cancellation token.</param>
    /// <returns>The preview.</returns>
    public TransitionRulePreview Create(Project project, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        lock (gate)
        {
            if (ReferenceEquals(cachedProject, project) && cachedPreview is not null)
            {
                return cachedPreview;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        var preview = source.Create(project, cancellationToken);
        lock (gate)
        {
            cachedProject = project;
            cachedPreview = preview;
            isStale = false;
        }

        return preview;
    }

    /// <summary>
    /// Tries to get the cached preview for the same project reference.
    /// </summary>
    /// <param name="project">The immutable project snapshot.</param>
    /// <param name="preview">The cached preview when found.</param>
    /// <returns><see langword="true"/> when the snapshot is cached.</returns>
    public bool TryGet(Project project, out TransitionRulePreview? preview)
    {
        lock (gate)
        {
            if (ReferenceEquals(cachedProject, project) && cachedPreview is not null)
            {
                preview = cachedPreview;
                return true;
            }
        }

        preview = null;
        return false;
    }

    /// <summary>
    /// Marks the cache stale when the project reference changed.
    /// </summary>
    /// <param name="project">The current project reference.</param>
    public void MarkStale(Project project)
    {
        lock (gate)
        {
            if (!ReferenceEquals(cachedProject, project))
            {
                isStale = cachedPreview is not null;
                cachedProject = null;
                cachedPreview = null;
            }
        }
    }
}
