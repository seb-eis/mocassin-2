// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors.JobTemplates;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Settings.Build;
using Mocassin.Core.Ids;

namespace Mocassin.App.ViewModels.Editors.Build;

/// <summary>
/// The real 26C build-request shortcut: opens the Build workspace for an existing referencing template or
/// prefills the uncommitted new-template form without mutating the project.
/// </summary>
internal sealed class BuildTemplateShortcut : IBuildTemplateShortcut
{
    private readonly IProjectWorkspace workspace;
    private readonly IBuildWorkspaceOpener opener;
    private readonly IBuildSettingsService buildSettings;

    /// <summary>
    /// Initializes the shortcut.
    /// </summary>
    public BuildTemplateShortcut(
        IProjectWorkspace workspace,
        IBuildWorkspaceOpener opener,
        IBuildSettingsService buildSettings)
    {
        this.workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
        this.opener = opener ?? throw new ArgumentNullException(nameof(opener));
        this.buildSettings = buildSettings ?? throw new ArgumentNullException(nameof(buildSettings));
    }

    /// <inheritdoc />
    public bool IsAvailable => true;

    /// <inheritdoc />
    public async Task<bool> RequestAsync(JobTemplateId templateId)
    {
        var entry = workspace.ActiveProject;
        if (entry is null)
        {
            return false;
        }

        var project = entry.Project;
        var matching = BuildEditBuilder.Templates(project)
            .Where(template => template.JobTemplateId == templateId)
            .OrderBy(static template => template.Id.Value)
            .ToArray();
        if (matching.Length > 0)
        {
            var defaultId = buildSettings.GetProject(entry.Id).DefaultBuildTemplateId;
            var selected = matching.FirstOrDefault(template => template.Id.Value == defaultId) ?? matching[0];
            await opener.OpenAsync(new BuildWorkspaceOpenRequest
            {
                TemplateId = selected.Id.Value,
                Section = BuildWorkspaceSection.Build,
            }).ConfigureAwait(true);
            return true;
        }

        var parameterizations = BuildEditBuilder.Parameterizations(project);
        ParameterizationId? parameterizationId = parameterizations.Length == 1
            ? parameterizations[0].Id
            : null;
        await opener.OpenAsync(new BuildWorkspaceOpenRequest
        {
            OpenNewTemplateForm = true,
            PrefillJobTemplateId = templateId,
            PrefillParameterizationId = parameterizationId,
            Section = BuildWorkspaceSection.BuildTemplate,
        }).ConfigureAwait(true);
        return true;
    }
}
