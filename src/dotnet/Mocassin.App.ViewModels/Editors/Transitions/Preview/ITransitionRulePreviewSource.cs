// SPDX-License-Identifier: MIT

using Mocassin.Core.Project;
using Mocassin.Packages.Transitions;

namespace Mocassin.App.ViewModels.Editors.Transitions.Preview;

/// <summary>
/// The app-internal seam around the concrete Packages transition-rule preview service. It exists for the
/// per-document cache/test seam and is not a public library interface.
/// </summary>
internal interface ITransitionRulePreviewSource
{
    /// <summary>
    /// Creates the whole-project compiler preview.
    /// </summary>
    /// <param name="project">The immutable project snapshot.</param>
    /// <param name="cancellationToken">The caller-owned cancellation token.</param>
    /// <returns>The preview.</returns>
    public TransitionRulePreview Create(Project project, CancellationToken cancellationToken);
}
