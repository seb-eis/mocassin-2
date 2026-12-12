// SPDX-License-Identifier: MIT

using Mocassin.Core.Project;
using Mocassin.Packages.Transitions;

namespace Mocassin.App.ViewModels.Editors.Transitions.Preview;

/// <summary>
/// The production adapter for the concrete Packages transition-rule preview service.
/// </summary>
internal sealed class TransitionRulePreviewSource : ITransitionRulePreviewSource
{
    private readonly TransitionRulePreviewService service;

    /// <summary>
    /// Initializes the adapter.
    /// </summary>
    /// <param name="service">The concrete Packages service.</param>
    public TransitionRulePreviewSource(TransitionRulePreviewService service)
    {
        this.service = service ?? throw new ArgumentNullException(nameof(service));
    }

    /// <inheritdoc />
    public TransitionRulePreview Create(Project project, CancellationToken cancellationToken) =>
        service.Create(project, cancellationToken);
}
