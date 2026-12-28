// SPDX-License-Identifier: MIT

using Mocassin.Core.Ids;

namespace Mocassin.App.ViewModels.Editors.Build;

/// <summary>
/// Describes how to open/activate the Build workspace and the initial selection/section/form state.
/// </summary>
internal sealed record BuildWorkspaceOpenRequest
{
    /// <summary>Gets the build-template id to select, or null.</summary>
    public Guid? TemplateId { get; init; }

    /// <summary>Gets a value indicating whether the explicit project-defaults state is selected.</summary>
    public bool SelectProjectDefaults { get; init; }

    /// <summary>Gets a value indicating whether the Build section is selected.</summary>
    public bool OpenBuildSection { get; init; }

    /// <summary>Gets a value indicating whether the uncommitted new-template form is opened.</summary>
    public bool OpenNewTemplateForm { get; init; }

    /// <summary>Gets the job-template id prefilled in the new-template form.</summary>
    public JobTemplateId? PrefillJobTemplateId { get; init; }

    /// <summary>Gets the parameterization id prefilled in the new-template form.</summary>
    public ParameterizationId? PrefillParameterizationId { get; init; }

    /// <summary>Gets an explicit section to select, or null.</summary>
    public BuildWorkspaceSection? Section { get; init; }

    /// <summary>Gets a property/focus name to focus, or null.</summary>
    public string? FocusProperty { get; init; }
}

/// <summary>
/// Opens or activates the single Build workspace document for the active project.
/// </summary>
internal interface IBuildWorkspaceOpener
{
    /// <summary>Opens/activates the Build workspace and applies the request state.</summary>
    public Task<BuildWorkspaceEditorViewModel?> OpenAsync(
        BuildWorkspaceOpenRequest? request = null,
        CancellationToken cancellationToken = default);
}
