// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editing;
using Mocassin.Core.Model;

namespace Mocassin.App.ViewModels.Editors.Parameterization;

/// <summary>
/// The narrow mutation/preflight seam the hosted site-energy section uses to reach the workspace editor without
/// depending on its presentation state.
/// </summary>
internal interface IParameterizationMutationHost
{
    /// <summary>Gets a value indicating whether the workspace session may edit.</summary>
    bool CanEditWorkspace { get; }

    /// <summary>Gets a value indicating whether the project has structural validation errors.</summary>
    bool HasStructuralProjectErrors { get; }

    /// <summary>Gets the explanation when a mutation is gated.</summary>
    string WorkspaceGateMessage { get; }

    /// <summary>Determines whether one template is Incompatible.</summary>
    /// <param name="template">The template.</param>
    /// <returns><see langword="true"/> when editing is refused as Incompatible.</returns>
    bool IsIncompatible(ParameterizationTemplate template);

    /// <summary>Determines whether one template may be edited in the workspace.</summary>
    /// <param name="template">The template, or null.</param>
    /// <returns><see langword="true"/> when value editing is allowed.</returns>
    bool CanEditTemplate(ParameterizationTemplate? template);

    /// <summary>Determines whether invalid site-energy entries may be repaired for one template.</summary>
    /// <param name="template">The template, or null.</param>
    /// <returns><see langword="true"/> when repair may be attempted.</returns>
    bool CanRepairTemplate(ParameterizationTemplate? template);

    /// <summary>Determines whether one template may be exported to CSV.</summary>
    /// <param name="template">The template, or null.</param>
    /// <returns><see langword="true"/> when CSV export is allowed.</returns>
    bool CanExportTemplate(ParameterizationTemplate? template);

    /// <summary>Commits a candidate template with the cached-bound/near-cap size preflight.</summary>
    /// <param name="template">The candidate template.</param>
    /// <param name="description">The user-visible change description.</param>
    /// <param name="upperBoundDelta">A conservative upper bound of serialized byte growth.</param>
    /// <returns>The app-level result.</returns>
    EditApplyResult CommitTemplate(
        ParameterizationTemplate template,
        string description,
        long upperBoundDelta);

    /// <summary>Commits a repaired candidate template without the ordinary structural-error UI gate.</summary>
    /// <param name="template">The candidate template.</param>
    /// <param name="description">The user-visible change description.</param>
    /// <returns>The app-level result; Core whole-project validation still decides acceptance.</returns>
    EditApplyResult CommitRepair(ParameterizationTemplate template, string description);

    /// <summary>Commits a candidate template after an exact synchronous size preflight.</summary>
    /// <param name="template">The candidate template.</param>
    /// <param name="description">The user-visible change description.</param>
    /// <returns>The app-level result.</returns>
    EditApplyResult CommitTemplateExact(ParameterizationTemplate template, string description);

    /// <summary>Commits a candidate template after an off-thread exact size preflight.</summary>
    /// <param name="template">The candidate template.</param>
    /// <param name="description">The user-visible change description.</param>
    /// <param name="exactPreflight">Whether to always run the exact preflight.</param>
    /// <param name="cancellationToken">Cancels the preflight.</param>
    /// <returns>The app-level result.</returns>
    Task<EditApplyResult> CommitTemplateAsync(
        ParameterizationTemplate template,
        string description,
        bool exactPreflight,
        CancellationToken cancellationToken = default);
}
