// SPDX-License-Identifier: MIT

using Mocassin.Core.Project;
using Mocassin.Packages.Transitions.Internal;

namespace Mocassin.Packages.Transitions;

/// <summary>
/// The explicit real-compiler preview used by the transition summary panel.
/// </summary>
public sealed class TransitionRulePreviewService
{
    /// <summary>
    /// Validates and compiles one whole project snapshot.
    /// </summary>
    /// <param name="project">The immutable project snapshot.</param>
    /// <param name="cancellationToken">The caller-owned cancellation token.</param>
    /// <returns>The compiled preview; a validation/compiler failure carries a null signature and diagnostics.</returns>
    /// <exception cref="OperationCanceledException">The caller cancelled the request.</exception>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance",
        "CA1822:Mark members as static",
        Justification = "The approved public seam is an injectable instance service.")]
    public TransitionRulePreview Create(
        Project project,
        CancellationToken cancellationToken = default) =>
        TransitionRulePreviewRunner.Create(project, cancellationToken);
}
